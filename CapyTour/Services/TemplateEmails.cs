using CapyData;
using CapyData.Models;
using Microsoft.EntityFrameworkCore;
using System;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Services;

/// <summary>
/// Invio a un supporter dell'email di un modello: nel corpo ogni {{nome}} o {{name}} (senza distinzione di
/// maiuscole) è sostituito con il nome del supporter. Il messaggio inviato può essere archiviato tra le sue email.
/// </summary>
public partial class TemplateEmailService(CapyDbContext dbContext, CloudflareEmailSender emailSender)
{
    /// <summary>Descrizione del modello usato per l'email di benvenuto ai nuovi sostenitori.</summary>
    public const string WelcomeTemplateDescription = "Ringraziamento Sostenitori";

    public bool IsConfigured => emailSender.IsConfigured;

    /// <summary>Modello con la descrizione indicata, senza distinzione di maiuscole; null se non esiste.</summary>
    public Task<EmailTemplate?> FindByDescriptionAsync(string description, CancellationToken cancellationToken)
    {
        var normalized = description.Trim().ToLower();
        return dbContext.EmailTemplates
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Description.Trim().ToLower() == normalized, cancellationToken);
    }

    /// <summary>Vero se il modello ha oggetto e testo, cioè può essere inviato.</summary>
    public static bool IsUsable(EmailTemplate template) =>
        !string.IsNullOrWhiteSpace(template.Subject) && !string.IsNullOrWhiteSpace(template.Body);

    /// <summary>
    /// Invia l'email del modello al supporter senza archiviarla. Se l'invio non riesce solleva
    /// <see cref="EmailSendingException"/>.
    /// </summary>
    public async Task SendAsync(EmailTemplate template, string supporterName, string supporterEmail,
        CancellationToken cancellationToken)
    {
        await emailSender.SendAsync(supporterEmail.Trim(), supporterName, template.Subject,
            ComposeBody(template, supporterName), cancellationToken);
    }

    /// <summary>
    /// Invia l'email del modello al supporter e la archivia. Se l'invio non riesce solleva
    /// <see cref="EmailSendingException"/>; se fallisce solo l'archiviazione, l'invio resta riuscito.
    /// </summary>
    /// <returns>L'email archiviata.</returns>
    public async Task<Email> SendAndArchiveAsync(EmailTemplate template, int supporterId, string supporterName, string supporterEmail,
        CancellationToken cancellationToken)
    {
        var body = ComposeBody(template, supporterName);
        var address = supporterEmail.Trim();

        var messageId = await emailSender.SendAsync(address, supporterName, template.Subject, body, cancellationToken);

        var now = DateTimeOffset.UtcNow;
        var email = new Email
        {
            Direction = EmailDirection.Outgoing,
            SupporterId = supporterId,
            MessageId = messageId is { Length: <= 500 } ? messageId : null,
            FromAddress = emailSender.FromAddress,
            FromName = emailSender.FromName,
            Subject = template.Subject,
            HtmlBody = body,
            TextBody = CloudflareEmailSender.HtmlToText(body),
            Date = now,
            CreatedAt = now,
        };
        email.Recipients.Add(new EmailRecipient { Kind = EmailRecipientKind.To, Address = address, Name = supporterName });
        dbContext.Emails.Add(email);
        // Il messaggio è già partito: l'archiviazione non va interrotta.
        await dbContext.SaveChangesAsync(CancellationToken.None);

        return email;
    }

    /// <summary>Corpo del modello con il nome del supporter al posto dei segnaposto.</summary>
    private static string ComposeBody(EmailTemplate template, string supporterName)
    {
        // Il corpo è HTML: il nome va codificato.
        var encodedName = WebUtility.HtmlEncode(supporterName);
        return NameToken().Replace(template.Body, _ => encodedName);
    }

    /// <summary>Segnaposto del nome nel corpo del modello: {{nome}} o {{name}}, senza distinzione di maiuscole.</summary>
    [GeneratedRegex(@"\{\{(?:nome|name)\}\}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NameToken();
}
