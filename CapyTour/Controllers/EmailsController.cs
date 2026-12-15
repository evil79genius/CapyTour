using CapyData;
using CapyData.Models;
using CapyTour.Models;
using CapyTour.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Controllers;

/// <summary>
/// Email archiviate, inviate e ricevute, raggruppate per conversazione: ricerca con i filtri dei sostenitori,
/// lettura dei messaggi e associazione delle email ancora senza sostenitore a uno esistente o nuovo.
/// </summary>
[Authorize(Roles = HerdRoleNames.ChillGrazer + "," + HerdRoleNames.Matriarch + "," + HerdRoleNames.HerdLeader)]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public class EmailsController(
    CapyDbContext dbContext,
    EmailConversationService conversations,
    CloudflareEmailSender emailSender) : Controller
{
    /// <summary>Chiave TempData del messaggio di esito, mostrato dalla pagina a cui si torna.</summary>
    public const string MessageKey = "EmailsMessage";

    /// <summary>
    /// Elenco delle conversazioni con i filtri. I filtri della query string sono solo lo stato iniziale:
    /// la ricerca avviene nel browser.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Index(EmailSearchViewModel model, CancellationToken cancellationToken)
    {
        ModelState.Clear();
        model.AllTags = await LoadTagsAsync(cancellationToken);
        model.AllRegions = await LoadRegionsAsync(cancellationToken);
        ViewData["Message"] = TempData[MessageKey];
        return View(model);
    }

    /// <summary>Conversazioni, in JSON, con i dati dei sostenitori coinvolti necessari ai filtri.</summary>
    [HttpGet]
    public async Task<IActionResult> Data(CancellationToken cancellationToken)
    {
        var all = await conversations.LoadAllAsync(cancellationToken);
        var supporterIds = all.SelectMany(c => c.SupporterIds).Distinct().ToList();
        var supporters = await dbContext.Supporters
            .AsNoTracking()
            .Where(s => supporterIds.Contains(s.Id))
            .Select(s => new
            {
                s.Id,
                s.Name,
                s.Email,
                s.Phone,
                s.Url,
                s.OtherOffer,
                s.Address,
                Located = s.Latitude != null && s.Longitude != null,
                PlannedVisits = s.PlannedVisits
                    .OrderBy(v => v.Date)
                    .Select(v => new PlannedVisitItem { Date = v.Date, Time = v.Time, IsPublicEvent = v.IsPublicEvent })
                    .ToList(),
                s.RegionId,
                TagIds = s.Tags.Select(t => t.Id).ToList(),
            })
            .ToListAsync(cancellationToken);

        var tags = await LoadTagsAsync(cancellationToken);
        return Ok(new
        {
            tags = tags.Select(t => new { t.Id, t.Name, Kind = t.Kind.ToString().ToLowerInvariant() }),
            regions = ItalianRegions.All.Select(r => new { r.Id, r.Name }),
            supporters,
            conversations = all.Select(c => new
            {
                // Si apre dal messaggio più recente.
                c.Latest.Id,
                Subject = c.First.Subject,
                c.Date,
                Count = c.Emails.Count,
                UnreadCount = c.Emails.Count(e => e.IsUnread),
                HasAttachments = c.Emails.Any(e => e.HasAttachments),
                c.UnassignedCount,
                c.SupporterIds,
                LatestIncoming = c.Latest.Direction == EmailDirection.Incoming,
                Correspondents = Correspondents(c)
                    .Select(a => a.Name ?? a.Address)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToList(),
                // Per la ricerca: indirizzi e oggetti di tutti i messaggi.
                Search = string.Join(' ', c.Emails
                    .SelectMany(e => new[] { e.Subject, e.FromAddress, e.FromName }
                        .Concat(e.Recipients.SelectMany(r => new[] { r.Address, r.Name })))
                    .Where(v => !string.IsNullOrWhiteSpace(v))
                    .Distinct(StringComparer.OrdinalIgnoreCase)),
            }),
        });
    }

    /// <summary>Messaggi di una conversazione, individuata da una qualsiasi delle sue email.</summary>
    [HttpGet]
    public async Task<IActionResult> Conversation(int id, string? returnUrl, CancellationToken cancellationToken)
    {
        var conversation = await conversations.FindAsync(id, cancellationToken);
        if (conversation is null)
            return NotFound();

        var supporters = await dbContext.Supporters
            .AsNoTracking()
            .Where(s => conversation.SupporterIds.Contains(s.Id))
            .OrderBy(s => s.Name)
            .Select(s => new ConversationSupporter(s.Id, s.Name, s.Email))
            .ToListAsync(cancellationToken);

        // Si risponde solo da conversazioni con un unico sostenitore, a cui l'email viene inviata.
        var replySupporter = supporters.Count == 1 && !string.IsNullOrWhiteSpace(supporters[0].Email) && emailSender.IsConfigured
            ? supporters[0]
            : null;

        // Corrispondente proposto per un nuovo sostenitore: quello dei messaggi senza sostenitore, a partire dal più recente.
        var suggested = Correspondents(new EmailConversation(conversation.Emails.Where(e => e.SupporterId is null).ToList()))
            .FirstOrDefault();

        var model = new EmailConversationViewModel
        {
            EmailId = id,
            Subject = conversation.First.Subject,
            Emails = conversation.Emails
                .Select(e => new SupporterEmailItem(e.Id, e.Direction, e.Date, e.Subject, e.IsRead, e.HasAttachments)
                {
                    From = e.Direction == EmailDirection.Incoming
                        ? FormatAddress(e.FromAddress, e.FromName)
                        : "A: " + string.Join(", ", e.Recipients.Select(r => FormatAddress(r.Address, r.Name))),
                    CanReply = replySupporter is not null && e.SupporterId == replySupporter.Id,
                })
                .ToList(),
            Supporters = supporters,
            UnassignedCount = conversation.UnassignedCount,
            SuggestedName = suggested?.Name,
            SuggestedEmail = suggested?.Address,
            ReplySupporter = replySupporter,
            EmailSendingConfigured = emailSender.IsConfigured,
            ReturnUrl = IsIndexUrl(returnUrl) ? returnUrl : null,
            AllTags = await LoadTagsAsync(cancellationToken),
            AllRegions = await LoadRegionsAsync(cancellationToken),
        };
        ViewData["Message"] = TempData[MessageKey];
        return View(model);
    }

    /// <summary>Associa a un sostenitore esistente le email senza sostenitore della conversazione.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Assign(int id, int supporterId, string? returnUrl, CancellationToken cancellationToken)
    {
        var supporter = await dbContext.Supporters
            .AsNoTracking()
            .Where(s => s.Id == supporterId)
            .Select(s => new { s.Id, s.Name })
            .FirstOrDefaultAsync(cancellationToken);
        if (supporter is null)
            return NotFound();

        var count = await conversations.AssignAsync(id, supporter.Id, cancellationToken);
        if (count is null)
            return NotFound();

        TempData[MessageKey] = count switch
        {
            0 => "La conversazione non ha email senza sostenitore.",
            1 => $"1 email associata a «{supporter.Name}».",
            _ => $"{count} email associate a «{supporter.Name}».",
        };
        return RedirectToAction(nameof(Conversation), new { id, returnUrl = IsIndexUrl(returnUrl) ? returnUrl : null });
    }

    /// <summary>
    /// Contenuto di un'email, letto solo quando la si apre.
    /// Le immagini incorporate (cid:) puntano all'indirizzo del rispettivo allegato e non compaiono tra gli allegati.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Email(int id, CancellationToken cancellationToken)
    {
        var email = await dbContext.Emails
            .AsNoTracking()
            .Where(e => e.Id == id)
            .Select(e => new
            {
                e.Id,
                e.Direction,
                e.FromAddress,
                e.FromName,
                e.Subject,
                e.HtmlBody,
                e.TextBody,
                Date = e.Date ?? e.CreatedAt,
                e.ReadAt,
                Recipients = e.Recipients
                    .OrderBy(r => r.Kind).ThenBy(r => r.Id)
                    .Select(r => new { r.Kind, r.Address, r.Name })
                    .ToList(),
                Attachments = e.Attachments
                    .OrderBy(a => a.Id)
                    .Select(a => new { a.Id, a.FileName, a.ContentType, a.ContentId, a.Size })
                    .ToList(),
            })
            .FirstOrDefaultAsync(cancellationToken);
        if (email is null)
            return NotFound();

        var html = email.HtmlBody;
        var embeddedIds = new HashSet<int>();
        if (!string.IsNullOrEmpty(html))
        {
            foreach (var attachment in email.Attachments.Where(a => a.ContentId is not null))
            {
                var reference = "cid:" + attachment.ContentId;
                if (html.Contains(reference, StringComparison.OrdinalIgnoreCase))
                {
                    var url = Url.Action(nameof(EmailAttachment), new { id = attachment.Id, inline = true })!;
                    html = html.Replace(reference, url, StringComparison.OrdinalIgnoreCase);
                    embeddedIds.Add(attachment.Id);
                }
            }
        }

        return Ok(new
        {
            email.Id,
            Incoming = email.Direction == EmailDirection.Incoming,
            From = new { Address = email.FromAddress, Name = email.FromName },
            To = email.Recipients.Where(r => r.Kind == EmailRecipientKind.To).Select(r => new { r.Address, r.Name }),
            Cc = email.Recipients.Where(r => r.Kind == EmailRecipientKind.Cc).Select(r => new { r.Address, r.Name }),
            Bcc = email.Recipients.Where(r => r.Kind == EmailRecipientKind.Bcc).Select(r => new { r.Address, r.Name }),
            email.Subject,
            email.Date,
            IsRead = email.ReadAt is not null,
            HtmlBody = html,
            email.TextBody,
            Attachments = email.Attachments
                .Where(a => !embeddedIds.Contains(a.Id))
                .Select(a => new
                {
                    a.Id,
                    a.FileName,
                    a.ContentType,
                    a.Size,
                    Url = Url.Action(nameof(EmailAttachment), new { id = a.Id }),
                }),
        });
    }

    /// <summary>Segna un'email ricevuta come letta o da leggere.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> EmailRead(int id, bool read, CancellationToken cancellationToken)
    {
        var email = await dbContext.Emails.FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (email is null)
            return NotFound();
        if (email.Direction != EmailDirection.Incoming)
            return BadRequest();

        if (read != (email.ReadAt is not null))
        {
            email.ReadAt = read ? DateTimeOffset.UtcNow : null;
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        return Ok(new { IsRead = email.ReadAt is not null });
    }

    /// <summary>
    /// Elimina definitivamente una singola email, con i suoi destinatari e allegati (in cascata).
    /// Le altre email della conversazione restano: quelle che rispondevano a questa, se non collegate
    /// ad altri messaggi, formeranno una conversazione a sé.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteEmail(int id, CancellationToken cancellationToken)
    {
        var deleted = await dbContext.Emails
            .Where(e => e.Id == id)
            .ExecuteDeleteAsync(cancellationToken);
        return deleted == 0 ? NotFound() : Ok();
    }

    /// <summary>
    /// Elimina definitivamente un allegato di un'email, per risparmiare spazio nel database.
    /// Restituisce se all'email restano altri allegati (escluse le immagini incorporate), per aggiornare l'elenco.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteEmailAttachment(int id, CancellationToken cancellationToken)
    {
        var emailId = await dbContext.EmailAttachments
            .Where(a => a.Id == id)
            .Select(a => (int?)a.EmailId)
            .FirstOrDefaultAsync(cancellationToken);
        if (emailId is null)
            return NotFound();

        await dbContext.EmailAttachments
            .Where(a => a.Id == id)
            .ExecuteDeleteAsync(cancellationToken);

        var hasAttachments = await dbContext.EmailAttachments
            .AnyAsync(a => a.EmailId == emailId
                           && (a.ContentId == null || a.Email.HtmlBody == null || !a.Email.HtmlBody.Contains("cid:" + a.ContentId)),
                cancellationToken);
        return Ok(new { HasAttachments = hasAttachments });
    }

    /// <summary>
    /// Scarica un allegato. Con <paramref name="inline"/> le sole immagini (non SVG, che può contenere script)
    /// vengono servite per essere mostrate nel corpo dell'email; tutto il resto è sempre un download.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> EmailAttachment(int id, bool inline, CancellationToken cancellationToken)
    {
        var attachment = await dbContext.EmailAttachments
            .AsNoTracking()
            .Where(a => a.Id == id)
            .Select(a => new { a.FileName, a.ContentType, a.Content })
            .FirstOrDefaultAsync(cancellationToken);
        if (attachment is null)
            return NotFound();

        Response.Headers.XContentTypeOptions = "nosniff";
        var contentType = string.IsNullOrWhiteSpace(attachment.ContentType) ? "application/octet-stream" : attachment.ContentType;
        var isSafeImage = contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
                          && !contentType.Contains("svg", StringComparison.OrdinalIgnoreCase);
        if (inline && isSafeImage)
            return File(attachment.Content, contentType);
        return File(attachment.Content, contentType, attachment.FileName);
    }

    /// <summary>
    /// Corrispondenti della conversazione, dal messaggio più recente: il mittente delle email ricevute
    /// e i destinatari diretti di quelle inviate.
    /// </summary>
    private static IEnumerable<EmailHeaderRecipient> Correspondents(EmailConversation conversation) =>
        conversation.Emails
            .SelectMany(e => e.Direction == EmailDirection.Incoming
                ? [new EmailHeaderRecipient(e.FromAddress, string.IsNullOrWhiteSpace(e.FromName) ? null : e.FromName.Trim())]
                : e.Recipients)
            .Where(a => !string.IsNullOrWhiteSpace(a.Address))
            .DistinctBy(a => a.Address.ToLowerInvariant());

    private static string FormatAddress(string address, string? name) =>
        string.IsNullOrWhiteSpace(name) ? address : $"{name.Trim()} <{address}>";

    /// <summary>Si torna solo all'elenco delle email.</summary>
    private bool IsIndexUrl(string? url)
    {
        if (!Url.IsLocalUrl(url) || Url.Action(nameof(Index)) is not { } page)
            return false;
        return url!.StartsWith(page, StringComparison.OrdinalIgnoreCase)
               && (url.Length == page.Length || url[page.Length] is '?' or '#');
    }

    private async Task<List<ManagedTag>> LoadTagsAsync(CancellationToken cancellationToken) =>
        await dbContext.Tags
            .AsNoTracking()
            .OrderBy(t => t.Kind)
            .ThenBy(t => t.Name)
            .Select(t => new ManagedTag(t.Id, t.Name, t.Kind, t.Supporters.Count))
            .ToListAsync(cancellationToken);

    private async Task<List<ManagedRegion>> LoadRegionsAsync(CancellationToken cancellationToken) =>
        await dbContext.Regions
            .AsNoTracking()
            .OrderBy(r => r.Name)
            .Select(r => new ManagedRegion(r.Id, r.Name, r.Supporters.Count))
            .ToListAsync(cancellationToken);
}
