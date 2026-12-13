using CapyData;
using CapyData.Models;
using CapyTour.Models;
using CapyTour.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Controllers;

/// <summary>
/// Gestione riservata dei supporter: ricerca, inserimento, modifica di tutti i campi (compresa la data
/// della visita programmata) ed assegnazione dei tag, con la possibilità di crearne di nuovi.
/// </summary>
[Authorize(Roles = HerdRoleNames.Matriarch + "," + HerdRoleNames.HerdLeader)]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public partial class ManageSupportersController(
    CapyDbContext dbContext,
    IGeocodingService geocoder,
    CloudflareEmailSender emailSender) : Controller
{
    /// <summary>Chiave TempData del messaggio di esito, mostrato dalla pagina a cui si torna.</summary>
    public const string MessageKey = "ManageSupportersMessage";

    /// <summary>
    /// Pagina con filtri, mappa ed elenco paginato dei supporter visibili sulla mappa.
    /// I filtri della query string sono solo lo stato iniziale: la ricerca avviene nel browser.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Index(SupporterSearchViewModel model, CancellationToken cancellationToken)
    {
        ModelState.Clear();
        model.AllTags = await LoadTagsAsync(cancellationToken);
        model.AllRegions = await dbContext.Regions
            .AsNoTracking()
            .OrderBy(r => r.Name)
            .Select(r => new ManagedRegion(r.Id, r.Name, r.Supporters.Count))
            .ToListAsync(cancellationToken);
        model.AllEmailTemplates = await dbContext.EmailTemplates
            .AsNoTracking()
            .OrderBy(t => t.Description)
            .Select(t => new ManagedEmailTemplate(t.Id, t.Description))
            .ToListAsync(cancellationToken);
        model.EmailSendingConfigured = emailSender.IsConfigured;
        ViewData["Message"] = TempData[MessageKey];
        return View(model);
    }

    /// <summary>Tutti i supporter con i rispettivi tag, in JSON, per la mappa e l'elenco.</summary>
    [HttpGet]
    public async Task<IActionResult> Data(CancellationToken cancellationToken)
    {
        var tags = await LoadTagsAsync(cancellationToken);
        var supporters = await dbContext.Supporters
            .AsNoTracking()
            .OrderBy(s => s.Name)
            .Select(s => new ManagedSupporterItem(
                s.Id,
                s.Name,
                s.Email,
                s.Phone,
                s.Url,
                s.OtherOffer,
                s.Address,
                s.Latitude,
                s.Longitude,
                s.PlannedVisitOn,
                s.CreatedAt,
                s.RegionId,
                s.Tags.Select(t => t.Id).ToList(),
                s.Emails.Count(e => e.Direction == EmailDirection.Incoming && e.ReadAt == null)))
            .ToListAsync(cancellationToken);

        return Ok(new
        {
            tags = tags.Select(t => new { t.Id, t.Name, Kind = t.Kind.ToString().ToLowerInvariant() }),
            regions = ItalianRegions.All.Select(r => new { r.Id, r.Name }),
            supporters,
        });
    }

    [HttpGet]
    public async Task<IActionResult> Create(string? returnUrl, CancellationToken cancellationToken)
    {
        return await EditView(new SupporterEditViewModel { ReturnUrl = returnUrl }, cancellationToken);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(SupporterEditViewModel model, CancellationToken cancellationToken)
    {
        model.Id = null;
        if (!ModelState.IsValid)
            return await EditView(model, cancellationToken);

        var supporter = new Supporter { Name = "", CreatedAt = DateTimeOffset.UtcNow };
        if (!await ApplyAsync(model, supporter, cancellationToken))
            return await EditView(model, cancellationToken);
        await ApplyTagsAsync(model, supporter, cancellationToken);

        dbContext.Supporters.Add(supporter);
        await dbContext.SaveChangesAsync(cancellationToken);

        TempData[MessageKey] = $"Sostenitore «{supporter.Name}» inserito.";
        return BackToIndex(model.ReturnUrl);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, string? returnUrl, CancellationToken cancellationToken)
    {
        var supporter = await dbContext.Supporters
            .AsNoTracking()
            .Include(s => s.Tags)
            .FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (supporter is null)
            return NotFound();

        var model = new SupporterEditViewModel
        {
            Id = supporter.Id,
            Name = supporter.Name,
            Email = supporter.Email,
            Phone = supporter.Phone,
            Url = supporter.Url,
            OtherOffer = supporter.OtherOffer,
            PlannedVisitOn = supporter.PlannedVisitOn,
            Address = supporter.Address,
            Latitude = SupporterEditViewModel.FormatCoordinate(supporter.Latitude),
            Longitude = SupporterEditViewModel.FormatCoordinate(supporter.Longitude),
            GeocodedLatitude = SupporterEditViewModel.FormatCoordinate(supporter.GeocodedLatitude),
            GeocodedLongitude = SupporterEditViewModel.FormatCoordinate(supporter.GeocodedLongitude),
            OsmType = supporter.OsmType,
            OsmId = supporter.OsmId,
            TagIds = supporter.Tags.Select(t => t.Id).ToList(),
            CreatedAt = supporter.CreatedAt,
            ReturnUrl = returnUrl,
        };
        return await EditView(model, cancellationToken);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, SupporterEditViewModel model, CancellationToken cancellationToken)
    {
        var supporter = await dbContext.Supporters
            .Include(s => s.Tags)
            .FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (supporter is null)
            return NotFound();

        model.Id = id;
        model.CreatedAt = supporter.CreatedAt;
        if (!ModelState.IsValid)
            return await EditView(model, cancellationToken);

        if (!await ApplyAsync(model, supporter, cancellationToken))
            return await EditView(model, cancellationToken);
        await ApplyTagsAsync(model, supporter, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);

        TempData[MessageKey] = $"Sostenitore «{supporter.Name}» aggiornato.";
        return BackToIndex(model.ReturnUrl);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, string? returnUrl, CancellationToken cancellationToken)
    {
        var supporter = await dbContext.Supporters.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (supporter is null)
            return NotFound();

        dbContext.Supporters.Remove(supporter);
        await dbContext.SaveChangesAsync(cancellationToken);

        TempData[MessageKey] = $"Sostenitore «{supporter.Name}» eliminato.";
        return BackToIndex(returnUrl);
    }

    /// <summary>
    /// Contenuto di un'email associata a un supporter, letto solo quando la si apre nella pagina di modifica.
    /// Le immagini incorporate (cid:) puntano all'indirizzo del rispettivo allegato e non compaiono tra gli allegati.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Email(int id, CancellationToken cancellationToken)
    {
        var email = await dbContext.Emails
            .AsNoTracking()
            .Where(e => e.Id == id && e.SupporterId != null)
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
        var email = await dbContext.Emails
            .FirstOrDefaultAsync(e => e.Id == id && e.SupporterId != null, cancellationToken);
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
    /// Elimina definitivamente un allegato di un'email di un supporter, per risparmiare spazio nel database.
    /// Restituisce se all'email restano altri allegati (escluse le immagini incorporate), per aggiornare l'elenco.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteEmailAttachment(int id, CancellationToken cancellationToken)
    {
        var emailId = await dbContext.EmailAttachments
            .Where(a => a.Id == id && a.Email.SupporterId != null)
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
            .Where(a => a.Id == id && a.Email.SupporterId != null)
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
    /// Invia a un supporter l'email del modello indicato, sostituendo nel corpo ogni {{nome}} o {{name}}
    /// (senza distinzione di maiuscole) con il nome del supporter, e la archivia tra le sue email.
    /// La pagina chiama questa azione una volta per ciascun destinatario scelto, così ognuno riceve
    /// un messaggio separato e l'avanzamento è visibile.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SendEmail(int supporterId, int templateId, CancellationToken cancellationToken)
    {
        if (!emailSender.IsConfigured)
            return BadRequest(new { Error = "L'invio delle email non è configurato." });

        var template = await dbContext.EmailTemplates
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == templateId, cancellationToken);
        if (template is null)
            return NotFound(new { Error = "Modello di email non trovato." });
        if (string.IsNullOrWhiteSpace(template.Subject) || string.IsNullOrWhiteSpace(template.Body))
            return BadRequest(new { Error = "Il modello non ha oggetto o testo." });

        var supporter = await dbContext.Supporters
            .AsNoTracking()
            .Where(s => s.Id == supporterId)
            .Select(s => new { s.Id, s.Name, s.Email })
            .FirstOrDefaultAsync(cancellationToken);
        if (supporter is null)
            return NotFound(new { Error = "Sostenitore non trovato." });
        if (string.IsNullOrWhiteSpace(supporter.Email))
            return BadRequest(new { Error = "Il sostenitore non ha un indirizzo email." });

        // Il corpo è HTML: il nome va codificato.
        var encodedName = WebUtility.HtmlEncode(supporter.Name);
        var body = NameToken().Replace(template.Body, _ => encodedName);
        var address = supporter.Email.Trim();

        string? messageId;
        try
        {
            messageId = await emailSender.SendAsync(address, supporter.Name, template.Subject, body, cancellationToken);
        }
        catch (EmailSendingException ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { Error = ex.Message });
        }

        var now = DateTimeOffset.UtcNow;
        var email = new Email
        {
            Direction = EmailDirection.Outgoing,
            SupporterId = supporter.Id,
            MessageId = messageId is { Length: <= 500 } ? messageId : null,
            FromAddress = emailSender.FromAddress,
            FromName = emailSender.FromName,
            Subject = template.Subject,
            HtmlBody = body,
            TextBody = CloudflareEmailSender.HtmlToText(body),
            Date = now,
            CreatedAt = now,
        };
        email.Recipients.Add(new EmailRecipient { Kind = EmailRecipientKind.To, Address = address, Name = supporter.Name });
        dbContext.Emails.Add(email);
        // Il messaggio è già partito: se l'archiviazione fallisce l'invio va comunque considerato riuscito.
        await dbContext.SaveChangesAsync(CancellationToken.None);

        return Ok(new { email.Id });
    }

    /// <summary>
    /// Invia al supporter un'email scritta nella pagina di modifica (nuova oppure in risposta a
    /// <paramref name="replyToId"/>, un'email dello stesso supporter) e la archivia tra le sue email.
    /// Il corpo è inviato così com'è: i segnaposto del nome valgono solo per i modelli. Gli allegati, caricati
    /// dal computer, vengono inviati e archiviati con l'email.
    /// Restituisce la riga dell'elenco delle email da aggiungere in cima.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(MaxSendMessageRequestSize)]
    [RequestFormLimits(MultipartBodyLengthLimit = MaxSendMessageRequestSize)]
    public async Task<IActionResult> SendMessage(int supporterId, string? subject, string? body, int? replyToId,
        List<IFormFile>? attachments, CancellationToken cancellationToken)
    {
        if (!emailSender.IsConfigured)
            return BadRequest(new { Error = "L'invio delle email non è configurato." });

        subject = subject?.Trim() ?? "";
        if (subject.Length == 0)
            return BadRequest(new { Error = "L'oggetto è obbligatorio." });
        if (subject.Length > MessageSubjectMaxLength)
            return BadRequest(new { Error = $"L'oggetto non può superare {MessageSubjectMaxLength} caratteri." });
        if (string.IsNullOrWhiteSpace(body) || string.IsNullOrWhiteSpace(CloudflareEmailSender.HtmlToText(body)))
            return BadRequest(new { Error = "Il testo è obbligatorio." });

        attachments ??= [];
        if (attachments.Sum(a => a.Length) > MaxMessageAttachmentsSize)
            return BadRequest(new { Error = $"Gli allegati non possono superare in tutto {MaxMessageAttachmentsSize / 1024 / 1024} MB." });
        if (attachments.Any(a => a.Length == 0))
            return BadRequest(new { Error = "Un allegato è vuoto." });

        var supporter = await dbContext.Supporters
            .AsNoTracking()
            .Where(s => s.Id == supporterId)
            .Select(s => new { s.Id, s.Name, s.Email })
            .FirstOrDefaultAsync(cancellationToken);
        if (supporter is null)
            return NotFound(new { Error = "Sostenitore non trovato." });
        if (string.IsNullOrWhiteSpace(supporter.Email))
            return BadRequest(new { Error = "Il sostenitore non ha un indirizzo email." });

        string? inReplyTo = null;
        if (replyToId is not null)
        {
            var original = await dbContext.Emails
                .AsNoTracking()
                .Where(e => e.Id == replyToId && e.SupporterId == supporter.Id)
                .Select(e => new { e.MessageId })
                .FirstOrDefaultAsync(cancellationToken);
            if (original is null)
                return NotFound(new { Error = "Email a cui rispondere non trovata." });
            inReplyTo = original.MessageId;
        }

        var files = new List<OutgoingAttachment>(attachments.Count);
        foreach (var attachment in attachments)
        {
            using var stream = new MemoryStream((int)attachment.Length);
            await attachment.CopyToAsync(stream, cancellationToken);
            files.Add(new OutgoingAttachment(
                AttachmentFileName(attachment.FileName),
                string.IsNullOrWhiteSpace(attachment.ContentType) || attachment.ContentType.Length > 255
                    ? "application/octet-stream"
                    : attachment.ContentType,
                stream.ToArray()));
        }

        var address = supporter.Email.Trim();
        string? messageId;
        try
        {
            messageId = await emailSender.SendAsync(address, supporter.Name, subject, body, cancellationToken, files, inReplyTo);
        }
        catch (EmailSendingException ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { Error = ex.Message });
        }

        var now = DateTimeOffset.UtcNow;
        var email = new Email
        {
            Direction = EmailDirection.Outgoing,
            SupporterId = supporter.Id,
            MessageId = messageId is { Length: <= 500 } ? messageId : null,
            InReplyTo = inReplyTo,
            FromAddress = emailSender.FromAddress,
            FromName = emailSender.FromName,
            Subject = subject,
            HtmlBody = body,
            TextBody = CloudflareEmailSender.HtmlToText(body),
            Date = now,
            CreatedAt = now,
        };
        email.Recipients.Add(new EmailRecipient { Kind = EmailRecipientKind.To, Address = address, Name = supporter.Name });
        foreach (var file in files)
        {
            email.Attachments.Add(new EmailAttachment
            {
                FileName = file.FileName,
                ContentType = file.ContentType,
                Size = file.Content.LongLength,
                Content = file.Content,
            });
        }
        dbContext.Emails.Add(email);
        // Il messaggio è già partito: se l'archiviazione fallisce l'invio va comunque considerato riuscito.
        await dbContext.SaveChangesAsync(CancellationToken.None);

        return PartialView("_EmailItem", new SupporterEmailItem(email.Id, email.Direction, now, subject, false, files.Count > 0));
    }

    private const int MessageSubjectMaxLength = 500;

    /// <summary>
    /// Totale degli allegati di un'email scritta a mano: in base64 crescono di circa un terzo e devono stare,
    /// con il testo, nel limite di Cloudflare (<see cref="CloudflareEmailSender.MaxMessageSize"/>).
    /// </summary>
    private const long MaxMessageAttachmentsSize = 15L * 1024 * 1024;

    /// <summary>Richiesta di invio: allegati più testo e margine per la codifica multipart.</summary>
    private const long MaxSendMessageRequestSize = MaxMessageAttachmentsSize + 5L * 1024 * 1024;

    /// <summary>Nome dell'allegato senza percorso, nei limiti della colonna (255 caratteri, estensione salvata).</summary>
    private static string AttachmentFileName(string? fileName)
    {
        var name = Path.GetFileName(fileName?.Replace('\\', '/') ?? "").Trim();
        name = new string(name.Where(c => !char.IsControl(c)).ToArray());
        if (name.Length == 0)
            return "allegato";
        if (name.Length <= 255)
            return name;
        var extension = Path.GetExtension(name);
        return extension.Length < 50 ? name[..(255 - extension.Length)] + extension : name[..255];
    }

    /// <summary>Segnaposto del nome nel corpo del modello: {{nome}} o {{name}}, senza distinzione di maiuscole.</summary>
    [GeneratedRegex(@"\{\{(?:nome|name)\}\}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NameToken();

    /// <summary>
    /// Torna alla pagina di partenza (ricerca con i filtri e la vista della mappa di prima, oppure calendario
    /// delle visite), se l'indirizzo di ritorno è valido; altrimenti alla ricerca iniziale.
    /// </summary>
    private IActionResult BackToIndex(string? returnUrl) =>
        IsReturnUrl(returnUrl) ? LocalRedirect(returnUrl!) : RedirectToAction(nameof(Index));

    /// <summary>Si torna solo alla ricerca dei supporter o al calendario delle visite.</summary>
    private bool IsReturnUrl(string? url)
    {
        if (!Url.IsLocalUrl(url))
            return false;
        return new[] { Url.Action(nameof(Index)), Url.Action(nameof(VisitsCalendarController.Index), "VisitsCalendar") }
            .OfType<string>()
            .Any(page => url!.StartsWith(page, StringComparison.OrdinalIgnoreCase)
                         && (url.Length == page.Length || url[page.Length] is '?' or '/' or '#'));
    }

    private async Task<IActionResult> EditView(SupporterEditViewModel model, CancellationToken cancellationToken)
    {
        model.AllTags = await LoadTagsAsync(cancellationToken);
        if (model.Id is { } supporterId)
        {
            model.Emails = await dbContext.Emails
                .AsNoTracking()
                .Where(e => e.SupporterId == supporterId)
                .OrderByDescending(e => e.Date ?? e.CreatedAt)
                .ThenByDescending(e => e.Id)
                .Select(e => new SupporterEmailItem(
                    e.Id,
                    e.Direction,
                    e.Date ?? e.CreatedAt,
                    e.Subject,
                    e.ReadAt != null,
                    e.Attachments.Any(a => a.ContentId == null || e.HtmlBody == null || !e.HtmlBody.Contains("cid:" + a.ContentId))))
                .ToListAsync(cancellationToken);
            model.SavedEmail = await dbContext.Supporters
                .Where(s => s.Id == supporterId)
                .Select(s => s.Email)
                .FirstOrDefaultAsync(cancellationToken);
            model.EmailSendingConfigured = emailSender.IsConfigured;
        }
        if (!IsReturnUrl(model.ReturnUrl))
            model.ReturnUrl = null;
        return View("Edit", model);
    }

    private async Task<List<ManagedTag>> LoadTagsAsync(CancellationToken cancellationToken) =>
        await dbContext.Tags
            .AsNoTracking()
            .OrderBy(t => t.Kind)
            .ThenBy(t => t.Name)
            .Select(t => new ManagedTag(t.Id, t.Name, t.Kind, t.Supporters.Count))
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Copia i dati del form nel supporter. La regione non arriva dal form: è ricavata dalla posizione
    /// (nessuna posizione, nessuna regione). Restituisce false, con l'errore nel ModelState, se la regione
    /// non può essere determinata perché il servizio di geolocalizzazione non risponde.
    /// </summary>
    private async Task<bool> ApplyAsync(SupporterEditViewModel model, Supporter supporter, CancellationToken cancellationToken)
    {
        var latitude = SupporterEditViewModel.ParseCoordinate(model.Latitude);
        var longitude = SupporterEditViewModel.ParseCoordinate(model.Longitude);
        var hasLocation = latitude is not null && longitude is not null;

        int? regionId = null;
        if (hasLocation)
        {
            // Posizione invariata: la regione salvata resta valida e non serve interrogare il geocoder.
            var unchanged = supporter.RegionId is not null
                            && SameCoordinate(supporter.Latitude, latitude!.Value)
                            && SameCoordinate(supporter.Longitude, longitude!.Value);
            if (unchanged)
            {
                regionId = supporter.RegionId;
            }
            else
            {
                try
                {
                    var place = await geocoder.ReverseAsync(latitude!.Value, longitude!.Value, cancellationToken);
                    regionId = place is null ? null : ItalianRegions.Find(place.RegionCode, place.State)?.Id;
                }
                catch (GeocodingUnavailableException)
                {
                    ModelState.AddModelError(nameof(model.Address),
                        "Non è stato possibile ricavare la regione dalla posizione: servizio di geolocalizzazione non disponibile, riprova tra poco.");
                    return false;
                }
            }
        }

        supporter.Name = model.Name!.Trim();
        supporter.Email = Clean(model.Email);
        supporter.Phone = Clean(model.Phone);
        supporter.Url = Clean(model.Url);
        supporter.OtherOffer = Clean(model.OtherOffer);
        supporter.PlannedVisitOn = model.PlannedVisitOn;
        supporter.Address = Clean(model.Address);
        supporter.RegionId = regionId;

        supporter.Latitude = hasLocation ? latitude : null;
        supporter.Longitude = hasLocation ? longitude : null;

        // Il riferimento a OpenStreetMap ha senso solo insieme a una posizione.
        var geocodedLatitude = SupporterEditViewModel.ParseCoordinate(model.GeocodedLatitude);
        var geocodedLongitude = SupporterEditViewModel.ParseCoordinate(model.GeocodedLongitude);
        var hasGeocoded = hasLocation && geocodedLatitude is not null && geocodedLongitude is not null;
        supporter.GeocodedLatitude = hasGeocoded ? geocodedLatitude : null;
        supporter.GeocodedLongitude = hasGeocoded ? geocodedLongitude : null;
        var osmType = hasLocation ? OsmTypes.Normalize(model.OsmType) : null;
        supporter.OsmType = osmType is not null && model.OsmId is > 0 ? osmType : null;
        supporter.OsmId = supporter.OsmType is not null ? model.OsmId : null;
        return true;
    }

    // Il form mostra le coordinate arrotondate a 7 decimali (FormatCoordinate).
    private static bool SameCoordinate(double? stored, double value) =>
        stored is { } s && Math.Abs(s - value) < 1e-7;

    /// <summary>
    /// Sostituisce i tag del supporter con quelli selezionati più i nuovi indicati per nome:
    /// un nome che corrisponde (senza distinzione di maiuscole) a un tag esistente riusa quel tag,
    /// altrimenti viene creato un tag libero.
    /// </summary>
    private async Task ApplyTagsAsync(SupporterEditViewModel model, Supporter supporter, CancellationToken cancellationToken)
    {
        var allTags = await dbContext.Tags.ToListAsync(cancellationToken);
        var selectedIds = model.TagIds.ToHashSet();
        var wanted = allTags.Where(t => selectedIds.Contains(t.Id)).ToList();

        foreach (var name in model.ParseNewTags())
        {
            var tag = allTags.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
            if (tag is null)
            {
                tag = new Tag { Name = name, Kind = TagKind.Custom };
                dbContext.Tags.Add(tag);
                allTags.Add(tag);
            }
            if (!wanted.Contains(tag))
                wanted.Add(tag);
        }

        foreach (var tag in supporter.Tags.Where(t => !wanted.Contains(t)).ToList())
            supporter.Tags.Remove(tag);
        foreach (var tag in wanted.Where(t => !supporter.Tags.Contains(t)))
            supporter.Tags.Add(tag);
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
