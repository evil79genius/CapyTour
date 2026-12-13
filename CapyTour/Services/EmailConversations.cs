using CapyData;
using CapyData.Models;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Services;

/// <summary>Dati essenziali di un'email (senza corpo né allegati), per raggrupparla in conversazioni ed elencarla.</summary>
public record EmailHeader(
    int Id,
    EmailDirection Direction,
    int? SupporterId,
    string? MessageId,
    string? InReplyTo,
    string FromAddress,
    string? FromName,
    IReadOnlyList<EmailHeaderRecipient> Recipients,
    string Subject,
    DateTimeOffset Date,
    bool IsRead,
    bool HasAttachments)
{
    public bool IsUnread => Direction == EmailDirection.Incoming && !IsRead;
}

/// <summary>Destinatario diretto (A) di un'email.</summary>
public record EmailHeaderRecipient(string Address, string? Name);

/// <summary>Conversazione: email collegate tra loro dalle risposte, dalla più recente.</summary>
public class EmailConversation(IReadOnlyList<EmailHeader> emails)
{
    /// <summary>Email della conversazione, dalla più recente.</summary>
    public IReadOnlyList<EmailHeader> Emails { get; } = emails;

    /// <summary>Messaggio più recente: la sua data è la data di riferimento della conversazione.</summary>
    public EmailHeader Latest => Emails[0];

    /// <summary>Primo messaggio, da cui la conversazione prende l'oggetto.</summary>
    public EmailHeader First => Emails[^1];

    public DateTimeOffset Date => Latest.Date;

    /// <summary>Sostenitori associati ad almeno un messaggio.</summary>
    public IReadOnlyList<int> SupporterIds { get; } = emails
        .Where(e => e.SupporterId is not null)
        .Select(e => e.SupporterId!.Value)
        .Distinct()
        .ToList();

    /// <summary>Messaggi ancora senza sostenitore.</summary>
    public int UnassignedCount { get; } = emails.Count(e => e.SupporterId is null);
}

/// <summary>
/// Raggruppa le email in conversazioni: un'email fa parte della conversazione del messaggio a cui risponde
/// (intestazione In-Reply-To confrontata con il Message-ID delle email archiviate). Le email che non rispondono
/// a nessun messaggio archiviato, e a cui nessuno ha risposto, formano una conversazione a sé.
/// </summary>
public class EmailConversationService(CapyDbContext dbContext)
{
    /// <summary>Tutte le conversazioni, dalla più recente (per data del messaggio più recente).</summary>
    public async Task<List<EmailConversation>> LoadAllAsync(CancellationToken cancellationToken)
    {
        var headers = await dbContext.Emails
            .AsNoTracking()
            .Select(e => new EmailHeader(
                e.Id,
                e.Direction,
                e.SupporterId,
                e.MessageId,
                e.InReplyTo,
                e.FromAddress,
                e.FromName,
                e.Recipients
                    .Where(r => r.Kind == EmailRecipientKind.To)
                    .OrderBy(r => r.Id)
                    .Select(r => new EmailHeaderRecipient(r.Address, r.Name))
                    .ToList(),
                e.Subject,
                e.Date ?? e.CreatedAt,
                e.ReadAt != null,
                // Solo allegati veri e propri, non le immagini incorporate nel corpo.
                e.Attachments.Any(a => a.ContentId == null || e.HtmlBody == null || !e.HtmlBody.Contains("cid:" + a.ContentId))))
            .ToListAsync(cancellationToken);
        return Group(headers);
    }

    /// <summary>La conversazione che contiene l'email indicata, oppure null se l'email non esiste.</summary>
    public async Task<EmailConversation?> FindAsync(int emailId, CancellationToken cancellationToken)
    {
        // Le conversazioni dipendono da catene di risposte di lunghezza qualsiasi: si raggruppa tutto
        // (solo intestazioni, senza corpi) e si cerca quella dell'email.
        var conversations = await LoadAllAsync(cancellationToken);
        return conversations.FirstOrDefault(c => c.Emails.Any(e => e.Id == emailId));
    }

    /// <summary>
    /// Associa al sostenitore i messaggi senza sostenitore della conversazione che contiene l'email indicata.
    /// Restituisce quanti messaggi sono stati associati, oppure null se l'email non esiste.
    /// </summary>
    public async Task<int?> AssignAsync(int emailId, int supporterId, CancellationToken cancellationToken)
    {
        var conversation = await FindAsync(emailId, cancellationToken);
        if (conversation is null)
            return null;

        var ids = conversation.Emails.Where(e => e.SupporterId is null).Select(e => e.Id).ToList();
        if (ids.Count == 0)
            return 0;
        return await dbContext.Emails
            .Where(e => ids.Contains(e.Id) && e.SupporterId == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(e => e.SupporterId, supporterId), cancellationToken);
    }

    /// <summary>Raggruppa le email unendo ciascuna a quella a cui risponde (union-find).</summary>
    public static List<EmailConversation> Group(IReadOnlyList<EmailHeader> headers)
    {
        var parent = new int[headers.Count];
        for (var i = 0; i < parent.Length; i++)
            parent[i] = i;

        int Find(int i)
        {
            while (parent[i] != i)
            {
                parent[i] = parent[parent[i]];
                i = parent[i];
            }
            return i;
        }

        void Union(int a, int b)
        {
            a = Find(a);
            b = Find(b);
            if (a != b)
                parent[Math.Max(a, b)] = Math.Min(a, b);
        }

        // Lo stesso Message-ID può comparire più volte (ad esempio un messaggio inviato a sé stessi):
        // le email con lo stesso identificativo stanno nella stessa conversazione.
        var byMessageId = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < headers.Count; i++)
        {
            if (NormalizeMessageId(headers[i].MessageId) is not { } id)
                continue;
            if (byMessageId.TryGetValue(id, out var other))
                Union(i, other);
            else
                byMessageId[id] = i;
        }

        for (var i = 0; i < headers.Count; i++)
        {
            if (NormalizeMessageId(headers[i].InReplyTo) is { } id && byMessageId.TryGetValue(id, out var original))
                Union(i, original);
        }

        return Enumerable.Range(0, headers.Count)
            .GroupBy(Find)
            .Select(group => new EmailConversation(group
                .Select(i => headers[i])
                .OrderByDescending(e => e.Date)
                .ThenByDescending(e => e.Id)
                .ToList()))
            .OrderByDescending(c => c.Date)
            .ThenByDescending(c => c.Latest.Id)
            .ToList();
    }

    /// <summary>Message-ID senza parentesi angolari né spazi, per confrontare forme diverse dello stesso identificativo.</summary>
    private static string? NormalizeMessageId(string? messageId)
    {
        var id = messageId?.Trim().TrimStart('<').TrimEnd('>').Trim();
        return string.IsNullOrEmpty(id) ? null : id;
    }
}
