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
    private const string MessageKey = "ManageSupportersMessage";

    [HttpGet]
    public async Task<IActionResult> Index(SupporterSearchViewModel model, CancellationToken cancellationToken)
    {
        var query = dbContext.Supporters.AsNoTracking();

        var term = model.Q?.Trim().ToLower();
        if (!string.IsNullOrEmpty(term))
        {
            // ToLower su entrambi i lati: ricerca senza distinzione tra maiuscole e minuscole anche su PostgreSQL.
            query = query.Where(s =>
                s.Name.ToLower().Contains(term)
                || (s.Email != null && s.Email.ToLower().Contains(term))
                || (s.Phone != null && s.Phone.ToLower().Contains(term))
                || (s.DeltaChat != null && s.DeltaChat.ToLower().Contains(term))
                || (s.OtherOffer != null && s.OtherOffer.ToLower().Contains(term))
                || (s.Address != null && s.Address.ToLower().Contains(term))
                || (s.ResolvedAddress != null && s.ResolvedAddress.ToLower().Contains(term)));
        }

        foreach (var tagId in model.TagIds.Distinct())
            query = query.Where(s => s.Tags.Any(t => t.Id == tagId));

        if (model.NoVisit)
        {
            query = query.Where(s => s.PlannedVisitOn == null);
        }
        else
        {
            if (model.VisitFrom is { } from)
                query = query.Where(s => s.PlannedVisitOn >= from);
            if (model.VisitTo is { } to)
                query = query.Where(s => s.PlannedVisitOn <= to);
        }

        query = model.Sort switch
        {
            SupporterSort.PlannedVisit => query
                .OrderBy(s => s.PlannedVisitOn == null)
                .ThenBy(s => s.PlannedVisitOn)
                .ThenBy(s => s.Name),
            SupporterSort.Newest => query.OrderByDescending(s => s.CreatedAt),
            _ => query.OrderBy(s => s.Name).ThenBy(s => s.Id),
        };

        model.Results = await query
            .Select(s => new ManagedSupporterRow(
                s.Id,
                s.Name,
                s.Email,
                s.Phone,
                s.DeltaChat,
                s.OtherOffer,
                s.ResolvedAddress ?? s.Address,
                s.Latitude != null && s.Longitude != null,
                s.PlannedVisitOn,
                s.CreatedAt,
                s.Tags.OrderBy(t => t.Kind).ThenBy(t => t.Name).Select(t => t.Name).ToList()))
            .ToListAsync(cancellationToken);
        model.AllTags = await LoadTagsAsync(cancellationToken);

        ViewData["Message"] = TempData[MessageKey];
        return View(model);
    }

    [HttpGet]
    public async Task<IActionResult> Create(CancellationToken cancellationToken)
    {
        return await EditView(new SupporterEditViewModel(), cancellationToken);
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
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken cancellationToken)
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
        return RedirectToAction(nameof(Index));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var supporter = await dbContext.Supporters.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
        if (supporter is null)
            return NotFound();

        dbContext.Supporters.Remove(supporter);
        await dbContext.SaveChangesAsync(cancellationToken);

        TempData[MessageKey] = $"Supporter «{supporter.Name}» eliminato.";
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> EditView(SupporterEditViewModel model, CancellationToken cancellationToken)
    {
        model.AllTags = await LoadTagsAsync(cancellationToken);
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
