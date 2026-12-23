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
[Authorize(Roles = HerdRoleNames.ChillGrazer + "," + HerdRoleNames.Matriarch + "," + HerdRoleNames.HerdLeader)]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public partial class ManageSupportersController(
    CapyDbContext dbContext,
    IGeocodingService geocoder,
    CloudflareEmailSender emailSender,
    EmailConversationService conversations,
    TemplateEmailService templateEmails,
    SupporterImportService supporterImport) : Controller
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
        model.AllTags = await dbContext.LoadManagedTagsAsync(cancellationToken);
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
        var tags = await dbContext.LoadManagedTagsAsync(cancellationToken);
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
                s.PlannedVisits
                    .OrderBy(v => v.Date)
                    .Select(v => new PlannedVisitItem { Date = v.Date, Time = v.Time, IsPublicEvent = v.IsPublicEvent })
                    .ToList(),
                s.CreatedAt,
                s.RegionId,
                s.Tags.Select(t => t.Id).ToList(),
                s.Emails.Count(e => e.Direction == EmailDirection.Incoming && e.ReadAt == null)))
            .ToListAsync(cancellationToken);

        return Ok(new
        {
            tags = tags.ToJson(),
            kinds = tags.KindsOf(),
            regions = ItalianRegions.All.Select(r => new { r.Id, r.Name }),
            supporters,
        });
    }

    /// <summary>
    /// Nuovo sostenitore. Con <paramref name="assignEmailId"/> (dalla pagina di una conversazione) nome ed email
    /// arrivano già compilati con il corrispondente e, al salvataggio, il sostenitore viene associato alle email
    /// della conversazione ancora senza sostenitore.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Create(string? returnUrl, int? assignEmailId, string? name, string? email,
        CancellationToken cancellationToken)
    {
        var model = new SupporterEditViewModel { ReturnUrl = returnUrl };
        if (assignEmailId is not null && await dbContext.Emails.AnyAsync(e => e.Id == assignEmailId, cancellationToken))
        {
            model.AssignEmailId = assignEmailId;
            model.Name = Clean(name);
            model.Email = Clean(email);
        }
        return await EditView(model, cancellationToken);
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
        ApplyVisits(model, supporter);

        dbContext.Supporters.Add(supporter);
        await dbContext.SaveChangesAsync(cancellationToken);

        if (model.AssignEmailId is { } emailId)
        {
            var count = await conversations.AssignAsync(emailId, supporter.Id, CancellationToken.None) ?? 0;
            // Si torna alla conversazione, che mostra il messaggio di esito.
            TempData[EmailsController.MessageKey] = count switch
            {
                0 => $"Sostenitore «{supporter.Name}» inserito.",
                1 => $"Sostenitore «{supporter.Name}» inserito e associato a 1 email.",
                _ => $"Sostenitore «{supporter.Name}» inserito e associato a {count} email.",
            };
        }
        else
        {
            TempData[MessageKey] = $"Sostenitore «{supporter.Name}» inserito.";
        }
        return BackToIndex(model.ReturnUrl);
    }

    /// <summary>
    /// Caricamento massivo da un file XLSX conforme al modello scaricabile. Il file viene letto subito, le righe
    /// sono importate in background (la geolocalizzazione richiede circa un secondo per indirizzo):
    /// la pagina segue l'avanzamento con <see cref="ImportStatus"/>.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [RequestSizeLimit(SupporterImportService.MaxFileSize + 64 * 1024)]
    public async Task<IActionResult> Import(IFormFile? file, CancellationToken cancellationToken)
    {
        if (file is null || file.Length == 0)
            return BadRequest(new { Error = "Scegli un file XLSX non vuoto." });
        if (file.Length > SupporterImportService.MaxFileSize)
            return BadRequest(new { Error = $"Il file non può superare {SupporterImportService.MaxFileSize / 1024 / 1024} MB." });

        using var stream = new MemoryStream((int)file.Length);
        await file.CopyToAsync(stream, cancellationToken);
        stream.Position = 0;
        try
        {
            return Ok(supporterImport.Start(stream));
        }
        catch (SupporterImportException ex)
        {
            return BadRequest(new { Error = ex.Message });
        }
    }

    /// <summary>Avanzamento di un caricamento massivo e, al termine, riepilogo con tutti i problemi riscontrati.</summary>
    [HttpGet]
    public IActionResult ImportStatus(Guid id) =>
        supporterImport.GetStatus(id) is { } status ? Ok(status) : NotFound();

    [HttpGet]
    public async Task<IActionResult> Edit(int id, string? returnUrl, CancellationToken cancellationToken)
    {
        var supporter = await dbContext.Supporters
            .AsNoTracking()
            .Include(s => s.Tags)
            .Include(s => s.PlannedVisits)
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
            PlannedVisits = supporter.PlannedVisits
                .OrderBy(v => v.Date)
                .Select(v => new VisitEditItem
                {
                    Date = v.Date,
                    Time = v.Time,
                    IsPublicEvent = v.IsPublicEvent,
                    Title = v.Title,
                    Description = v.Description,
                    Url = v.Url,
                })
                .ToList(),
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
            .Include(s => s.PlannedVisits)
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
        ApplyVisits(model, supporter);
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
        if (!TemplateEmailService.IsUsable(template))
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

        Email email;
        try
        {
            email = await templateEmails.SendAndArchiveAsync(template, supporter.Id, supporter.Name, supporter.Email, cancellationToken);
        }
        catch (EmailSendingException ex)
        {
            return StatusCode(StatusCodes.Status502BadGateway, new { Error = ex.Message });
        }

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

    /// <summary>
    /// Torna alla pagina di partenza (ricerca con i filtri e la vista della mappa di prima, calendario
    /// delle visite oppure email), se l'indirizzo di ritorno è valido; altrimenti alla ricerca iniziale.
    /// </summary>
    private IActionResult BackToIndex(string? returnUrl) =>
        IsReturnUrl(returnUrl) ? LocalRedirect(returnUrl!) : RedirectToAction(nameof(Index));

    /// <summary>Si torna solo alla ricerca dei supporter, al calendario delle visite o alle email.</summary>
    private bool IsReturnUrl(string? url)
    {
        if (!Url.IsLocalUrl(url))
            return false;
        return new[]
            {
                Url.Action(nameof(Index)),
                Url.Action(nameof(VisitsCalendarController.Index), "VisitsCalendar"),
                Url.Action(nameof(EmailsController.Index), "Emails"),
            }
            .OfType<string>()
            .Any(page => url!.StartsWith(page, StringComparison.OrdinalIgnoreCase)
                         && (url.Length == page.Length || url[page.Length] is '?' or '/' or '#'));
    }

    private async Task<IActionResult> EditView(SupporterEditViewModel model, CancellationToken cancellationToken)
    {
        model.AllTags = await dbContext.LoadManagedTagsAsync(cancellationToken);
        model.AllTagKinds = await dbContext.LoadTagKindsAsync(cancellationToken);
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
    /// i nuovi nomi valgono solo per le tipologie che consentono di aggiungere tag (<see cref="TagKind.FreeAdd"/>).
    /// Un nome che corrisponde (senza distinzione di maiuscole) a un tag esistente della stessa tipologia riusa quel tag,
    /// altrimenti viene creato un tag della tipologia in cui è stato digitato.
    /// </summary>
    private async Task ApplyTagsAsync(SupporterEditViewModel model, Supporter supporter, CancellationToken cancellationToken)
    {
        var allTags = await dbContext.Tags.ToListAsync(cancellationToken);
        var selectedIds = model.TagIds.ToHashSet();
        var wanted = allTags.Where(t => selectedIds.Contains(t.Id)).ToList();

        var freeKindIds = await dbContext.TagKinds
            .Where(k => k.FreeAdd)
            .OrderBy(k => k.Id)
            .Select(k => k.Id)
            .ToListAsync(cancellationToken);
        foreach (var tagKindId in freeKindIds)
        {
            foreach (var name in model.ParseNewTags(tagKindId))
            {
                var tag = allTags.FirstOrDefault(t =>
                    t.TagKindId == tagKindId && string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
                if (tag is null)
                {
                    tag = new Tag { Name = name, TagKindId = tagKindId };
                    dbContext.Tags.Add(tag);
                    allTags.Add(tag);
                }
                if (!wanted.Contains(tag))
                    wanted.Add(tag);
            }
        }

        foreach (var tag in supporter.Tags.Where(t => !wanted.Contains(t)).ToList())
            supporter.Tags.Remove(tag);
        foreach (var tag in wanted.Where(t => !supporter.Tags.Contains(t)))
            supporter.Tags.Add(tag);
    }

    /// <summary>
    /// Allinea le visite del supporter a quelle del form, riconoscendole dalla data (che non si modifica):
    /// rimuove quelle tolte, aggiorna ora e dati dell'evento di quelle rimaste e aggiunge le nuove.
    /// Titolo, descrizione e link si conservano solo per gli eventi pubblici.
    /// </summary>
    private static void ApplyVisits(SupporterEditViewModel model, Supporter supporter)
    {
        var wanted = model.PlannedVisits
            .GroupBy(v => v.Date)
            .ToDictionary(g => g.Key, g => g.First());

        foreach (var visit in supporter.PlannedVisits.Where(v => !wanted.ContainsKey(v.Date)).ToList())
            supporter.PlannedVisits.Remove(visit);
        foreach (var (date, item) in wanted)
        {
            var visit = supporter.PlannedVisits.FirstOrDefault(v => v.Date == date);
            if (visit is null)
            {
                visit = new Visit { Date = date };
                supporter.PlannedVisits.Add(visit);
            }
            visit.Time = item.Time;
            visit.IsPublicEvent = item.IsPublicEvent;
            visit.Title = item.IsPublicEvent ? Clean(item.Title) : null;
            visit.Description = item.IsPublicEvent ? Clean(item.Description) : null;
            visit.Url = item.IsPublicEvent ? Clean(item.Url) : null;
        }
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
