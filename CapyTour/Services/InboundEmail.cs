using CapyData;
using CapyData.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using MimeKit;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Services;

/// <summary>Configurazione della ricezione delle email inoltrate dall'Email Worker di Cloudflare.</summary>
public class InboundEmailOptions
{
    public const string SectionName = "InboundEmail";

    /// <summary>
    /// Segreto condiviso con l'Email Worker, inviato da questo nell'intestazione Authorization (Bearer).
    /// Se vuoto la ricezione è disattivata.
    /// </summary>
    public string? Secret { get; set; }

    public bool IsConfigured => !string.IsNullOrEmpty(Secret);
}

/// <summary>Esito dell'archiviazione di un'email ricevuta.</summary>
public enum InboundEmailResult
{
    Stored,

    /// <summary>Un'email in arrivo con lo stesso Message-ID è già archiviata: non viene registrata di nuovo.</summary>
    Duplicate,
}

/// <summary>
/// Archivia nelle tabelle delle email un messaggio ricevuto in formato MIME (RFC 5322), separandone
/// mittente, destinatari, oggetto, corpo e allegati, e lo associa al supporter con l'indirizzo del mittente.
/// </summary>
public class InboundEmailService(CapyDbContext dbContext, ILogger<InboundEmailService> logger)
{
    // Lunghezze massime delle colonne (vedi CapyDbContext).
    private const int MessageIdMaxLength = 500;
    private const int AddressMaxLength = 320;
    private const int NameMaxLength = 256;
    private const int SubjectMaxLength = 998;
    private const int FileNameMaxLength = 255;
    private const int ContentTypeMaxLength = 255;
    private const int ContentIdMaxLength = 500;

    /// <param name="mime">Messaggio originale, così come ricevuto.</param>
    /// <param name="envelopeFrom">Mittente della busta SMTP, usato se il messaggio non ha l'intestazione From.</param>
    /// <param name="envelopeTo">
    /// Destinatario della busta SMTP: se non compare tra A e Cc (copia nascosta, liste, inoltri)
    /// viene registrato come destinatario in Ccn.
    /// </param>
    public async Task<(InboundEmailResult Result, int EmailId)> StoreAsync(
        Stream mime, string? envelopeFrom, string? envelopeTo, CancellationToken cancellationToken)
    {
        var message = await MimeMessage.LoadAsync(mime, cancellationToken);

        var messageId = Truncate(message.MessageId, MessageIdMaxLength);
        if (messageId is not null)
        {
            var existingId = await dbContext.Emails
                .Where(e => e.Direction == EmailDirection.Incoming && e.MessageId == messageId)
                .Select(e => (int?)e.Id)
                .FirstOrDefaultAsync(cancellationToken);
            if (existingId is not null)
            {
                logger.LogInformation("Email {MessageId} già archiviata (Id {EmailId}): ignorata.", messageId, existingId);
                return (InboundEmailResult.Duplicate, existingId.Value);
            }
        }

        var sender = message.From.Mailboxes.FirstOrDefault();
        var fromAddress = Clean(sender?.Address) ?? Clean(envelopeFrom) ?? "";
        var now = DateTimeOffset.UtcNow;

        var email = new Email
        {
            Direction = EmailDirection.Incoming,
            MessageId = messageId,
            InReplyTo = Truncate(message.InReplyTo, MessageIdMaxLength),
            FromAddress = Truncate(fromAddress, AddressMaxLength)!,
            FromName = Truncate(Clean(sender?.Name), NameMaxLength),
            Subject = Truncate(message.Subject, SubjectMaxLength) ?? "",
            HtmlBody = message.HtmlBody,
            TextBody = message.TextBody,
            Date = now,
            CreatedAt = now,
            SupporterId = await FindSupporterIdAsync(fromAddress, cancellationToken),
        };

        AddRecipients(email, message.To, EmailRecipientKind.To);
        AddRecipients(email, message.Cc, EmailRecipientKind.Cc);
        var envelopeAddress = Clean(envelopeTo);
        if (envelopeAddress is not null
            && !email.Recipients.Any(r => string.Equals(r.Address, envelopeAddress, StringComparison.OrdinalIgnoreCase)))
        {
            email.Recipients.Add(new EmailRecipient
            {
                Kind = EmailRecipientKind.Bcc,
                Address = Truncate(envelopeAddress, AddressMaxLength)!,
            });
        }

        foreach (var attachment in ReadAttachments(message, cancellationToken))
            email.Attachments.Add(attachment);

        dbContext.Emails.Add(email);
        await dbContext.SaveChangesAsync(cancellationToken);

        logger.LogInformation(
            "Archiviata l'email {EmailId} da {From} ({Attachments} allegati, supporter {SupporterId}).",
            email.Id, email.FromAddress, email.Attachments.Count, email.SupporterId);
        return (InboundEmailResult.Stored, email.Id);
    }

    /// <summary>Il supporter con l'indirizzo del mittente, solo se è uno solo.</summary>
    private async Task<int?> FindSupporterIdAsync(string address, CancellationToken cancellationToken)
    {
        if (address.Length == 0)
            return null;

        var normalized = address.ToLowerInvariant();
        var ids = await dbContext.Supporters
            .Where(s => s.Email != null && s.Email.ToLower() == normalized)
            .Select(s => s.Id)
            .Take(2)
            .ToListAsync(cancellationToken);
        return ids.Count == 1 ? ids[0] : null;
    }

    private static void AddRecipients(Email email, InternetAddressList addresses, EmailRecipientKind kind)
    {
        foreach (var mailbox in addresses.Mailboxes)
        {
            var address = Clean(mailbox.Address);
            if (address is null)
                continue;
            email.Recipients.Add(new EmailRecipient
            {
                Kind = kind,
                Address = Truncate(address, AddressMaxLength)!,
                Name = Truncate(Clean(mailbox.Name), NameMaxLength),
            });
        }
    }

    /// <summary>
    /// Allegati veri e propri, messaggi allegati (.eml) e immagini incorporate nel corpo HTML (con Content-ID).
    /// Le parti di testo che formano il corpo sono escluse.
    /// </summary>
    private static IEnumerable<EmailAttachment> ReadAttachments(MimeMessage message, CancellationToken cancellationToken)
    {
        var index = 0;
        foreach (var entity in message.BodyParts)
        {
            var isInline = !string.IsNullOrEmpty(entity.ContentId) && entity is not TextPart;
            if (!entity.IsAttachment && !isInline)
                continue;

            index++;
            using var content = new MemoryStream();
            string? fileName;
            switch (entity)
            {
                case MessagePart messagePart:
                    messagePart.Message?.WriteTo(content, cancellationToken);
                    var subject = Clean(messagePart.Message?.Subject);
                    fileName = entity.ContentDisposition?.FileName ?? (subject is null ? "messaggio.eml" : subject + ".eml");
                    break;
                case MimePart part:
                    part.Content?.DecodeTo(content, cancellationToken);
                    fileName = part.FileName;
                    break;
                default:
                    continue;
            }

            yield return new EmailAttachment
            {
                FileName = Truncate(Clean(fileName), FileNameMaxLength) ?? $"allegato-{index}",
                ContentType = Truncate(entity.ContentType?.MimeType, ContentTypeMaxLength),
                ContentId = Truncate(Clean(entity.ContentId), ContentIdMaxLength),
                Size = content.Length,
                Content = content.ToArray(),
            };
        }
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string? Truncate(string? value, int maxLength) =>
        value is null || value.Length <= maxLength ? value : value[..maxLength];
}
