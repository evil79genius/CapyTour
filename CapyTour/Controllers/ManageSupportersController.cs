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
/// Gestione riservata dei supporter: ricerca, inserimento, modifica di tutti i campi (compresa la data
/// della visita programmata) ed assegnazione dei tag, con la possibilità di crearne di nuovi.
/// </summary>
[Authorize(Roles = HerdRoleNames.Matriarch + "," + HerdRoleNames.HerdLeader)]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public class ManageSupportersController(CapyDbContext dbContext) : Controller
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
                s.DeltaChat,
                s.OtherOffer,
                s.Address,
                s.ResolvedAddress,
                s.Latitude,
                s.Longitude,
                s.PlannedVisitOn,
                s.CreatedAt,
                s.RegionId,
                s.Tags.Select(t => t.Id).ToList()))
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
        Apply(model, supporter);
        await ApplyTagsAsync(model, supporter, cancellationToken);

        dbContext.Supporters.Add(supporter);
        await dbContext.SaveChangesAsync(cancellationToken);

        TempData[MessageKey] = $"Supporter «{supporter.Name}» inserito.";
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
            DeltaChat = supporter.DeltaChat,
            OtherOffer = supporter.OtherOffer,
            PlannedVisitOn = supporter.PlannedVisitOn,
            RegionId = supporter.RegionId,
            Address = supporter.Address,
            ResolvedAddress = supporter.ResolvedAddress,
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

        Apply(model, supporter);
        await ApplyTagsAsync(model, supporter, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);

        TempData[MessageKey] = $"Supporter «{supporter.Name}» aggiornato.";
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

        TempData[MessageKey] = $"Supporter «{supporter.Name}» eliminato.";
        return BackToIndex(returnUrl);
    }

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

    private static void Apply(SupporterEditViewModel model, Supporter supporter)
    {
        supporter.Name = model.Name!.Trim();
        supporter.Email = Clean(model.Email);
        supporter.Phone = Clean(model.Phone);
        supporter.DeltaChat = Clean(model.DeltaChat);
        supporter.OtherOffer = Clean(model.OtherOffer);
        supporter.PlannedVisitOn = model.PlannedVisitOn;
        supporter.RegionId = model.RegionId!.Value;
        supporter.Address = Clean(model.Address);

        var latitude = SupporterEditViewModel.ParseCoordinate(model.Latitude);
        var longitude = SupporterEditViewModel.ParseCoordinate(model.Longitude);
        var hasLocation = latitude is not null && longitude is not null;
        supporter.Latitude = hasLocation ? latitude : null;
        supporter.Longitude = hasLocation ? longitude : null;
        supporter.ResolvedAddress = Clean(model.ResolvedAddress);

        // Il riferimento a OpenStreetMap ha senso solo insieme a una posizione.
        var geocodedLatitude = SupporterEditViewModel.ParseCoordinate(model.GeocodedLatitude);
        var geocodedLongitude = SupporterEditViewModel.ParseCoordinate(model.GeocodedLongitude);
        var hasGeocoded = hasLocation && geocodedLatitude is not null && geocodedLongitude is not null;
        supporter.GeocodedLatitude = hasGeocoded ? geocodedLatitude : null;
        supporter.GeocodedLongitude = hasGeocoded ? geocodedLongitude : null;
        var osmType = hasLocation ? OsmTypes.Normalize(model.OsmType) : null;
        supporter.OsmType = osmType is not null && model.OsmId is > 0 ? osmType : null;
        supporter.OsmId = supporter.OsmType is not null ? model.OsmId : null;
    }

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
