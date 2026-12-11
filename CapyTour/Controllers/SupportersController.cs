using CapyData;
using CapyData.Models;
using CapyTour.Models;
using CapyTour.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Controllers;

/// <summary>
/// Raccolta pubblica (senza autenticazione) delle disponibilità a supportare il progetto.
/// </summary>
[AllowAnonymous]
public class SupportersController(
    CapyDbContext dbContext,
    IGeocodingService geocoder,
    IAddressSuggestionService suggestions,
    IOptions<NominatimOptions> nominatimOptions) : Controller
{
    public const string GeocodeRateLimitPolicy = "geocode";
    public const string SuggestRateLimitPolicy = "suggest";

    /// <summary>Sotto questa distanza il pin è considerato non spostato e non serve il reverse-geocoding.</summary>
    private const double PinMovedThresholdMeters = 1;

    [HttpGet]
    public IActionResult Create()
    {
        return CreateView(new SupporterViewModel());
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(GeocodeRateLimitPolicy)]
    public async Task<IActionResult> Create(SupporterViewModel model, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return CreateView(model);

        GeocodingResult? location = null;
        GeocodingResult? pinPlace = null;
        string? pinDescription = null;
        double pinLatitude = 0, pinLongitude = 0;
        if (model.RequiresAddress)
        {
            // Validazione su OpenStreetMap al momento dell'inserimento: il server verifica di nuovo l'indirizzo
            // (per id OSM se scelto dai suggerimenti o già verificato, altrimenti per testo).
            // La presenza del pin (PinLatitude/PinLongitude) è già garantita dalla validazione del modello.
            try
            {
                location = await ResolveAsync(model.Address, model.OsmType, model.OsmId, cancellationToken);
            }
            catch (GeocodingUnavailableException)
            {
                ModelState.AddModelError(nameof(model.Address),
                    "Non è stato possibile verificare l'indirizzo in questo momento. Riprova tra poco.");
                return CreateView(model);
            }

            if (location is null)
            {
                ModelState.AddModelError(nameof(model.Address),
                    "Indirizzo non trovato su OpenStreetMap. Controlla e riprova.");
                model.OsmType = null;
                model.OsmId = null;
                return CreateView(model);
            }

            // Il pin può essere trascinato, ma solo nei dintorni del punto trovato per l'indirizzo.
            model.TryGetPin(out pinLatitude, out pinLongitude);
            var maxOffset = nominatimOptions.Value.MaxPinOffsetMeters;
            var offset = GeoDistance.Meters(location.Latitude, location.Longitude, pinLatitude, pinLongitude);
            if (offset > maxOffset)
            {
                ModelState.AddModelError(nameof(model.Address),
                    $"Il pin è troppo lontano dall'indirizzo indicato (massimo {maxOffset} m). Verifica di nuovo l'indirizzo.");
                model.PinLatitude = null;
                model.PinLongitude = null;
                return CreateView(model);
            }

            // Se il pin è stato spostato, la descrizione salvata è quella della nuova posizione.
            pinDescription = location.DisplayName;
            if (offset > PinMovedThresholdMeters)
            {
                try
                {
                    pinPlace = await geocoder.ReverseAsync(pinLatitude, pinLongitude, cancellationToken);
                    if (pinPlace is not null)
                        pinDescription = pinPlace.DisplayName;
                }
                catch (GeocodingUnavailableException)
                {
                    // La posizione è comunque valida: si conserva la descrizione dell'indirizzo verificato.
                }
            }
        }

        var supporter = new Supporter
        {
            Name = model.Name!.Trim(),
            Email = Clean(model.Email),
            Phone = Clean(model.Phone),
            DeltaChat = Clean(model.DeltaChat),
            OtherOffer = Clean(model.OtherOffer),
            Address = location is null ? null : Clean(model.Address),
            ResolvedAddress = pinDescription,
            GeocodedLatitude = location?.Latitude,
            GeocodedLongitude = location?.Longitude,
            Latitude = location is null ? null : pinLatitude,
            Longitude = location is null ? null : pinLongitude,
            OsmType = location?.OsmType,
            OsmId = location?.OsmId,
            // Scelta dall'utente: il modulo propone quella dell'indirizzo verificato, ma può essere cambiata.
            RegionId = model.RegionId!.Value,
            CreatedAt = DateTimeOffset.UtcNow,
        };

        // Vitto e alloggio sono memorizzati come tag predefiniti.
        var tagCodes = new List<string>();
        if (model.OffersFood)
            tagCodes.Add(TagCodes.Food);
        if (model.OffersLodging)
            tagCodes.Add(TagCodes.Lodging);

        if (tagCodes.Count > 0)
        {
            var tags = await dbContext.Tags.Where(t => t.Code != null && tagCodes.Contains(t.Code)).ToListAsync(cancellationToken);
            foreach (var tag in tags)
                supporter.Tags.Add(tag);
        }

        dbContext.Supporters.Add(supporter);
        await dbContext.SaveChangesAsync(cancellationToken);

        return RedirectToAction(nameof(Thanks));
    }

    /// <summary>
    /// Suggerimenti di indirizzi durante la digitazione.
    /// </summary>
    [HttpGet]
    [EnableRateLimiting(SuggestRateLimitPolicy)]
    public async Task<IActionResult> Suggest(string? q, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(q) || q.Length > 200)
            return Ok(Array.Empty<object>());

        try
        {
            var items = await suggestions.SuggestAsync(q, cancellationToken);
            return Ok(items.Select(s => new
            {
                label = s.Label,
                lat = s.Latitude,
                lon = s.Longitude,
                osmType = s.OsmType,
                osmId = s.OsmId,
            }));
        }
        catch (GeocodingUnavailableException)
        {
            return StatusCode(503, new { error = "Suggerimenti non disponibili al momento." });
        }
    }

    /// <summary>
    /// Anteprima: verifica l'indirizzo (per testo o per id OSM di un suggerimento) e restituisce
    /// le coordinate per mostrare il pin sulla mappa.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    [EnableRateLimiting(GeocodeRateLimitPolicy)]
    public async Task<IActionResult> Geocode(
        [FromForm] string? address, [FromForm] string? osmType, [FromForm] long? osmId, CancellationToken cancellationToken)
    {
        if ((string.IsNullOrWhiteSpace(address) || address.Length > 500) && (osmType is null || osmId is null))
            return BadRequest(new { error = "Indirizzo non valido." });

        try
        {
            var result = await ResolveAsync(address, osmType, osmId, cancellationToken);
            if (result is null)
                return NotFound(new { error = "Indirizzo non trovato su OpenStreetMap." });

            return Ok(new
            {
                displayName = result.DisplayName,
                lat = result.Latitude,
                lon = result.Longitude,
                osmType = result.OsmType,
                osmId = result.OsmId,
                regionId = ItalianRegions.Find(result.RegionCode, result.State)?.Id,
            });
        }
        catch (GeocodingUnavailableException)
        {
            return StatusCode(503, new { error = "Servizio di geolocalizzazione non disponibile, riprova tra poco." });
        }
    }

    /// <summary>
    /// Reverse-geocoding: descrive la posizione in cui l'utente ha trascinato il pin.
    /// </summary>
    [HttpGet]
    [EnableRateLimiting(GeocodeRateLimitPolicy)]
    public async Task<IActionResult> Reverse(string? lat, string? lon, CancellationToken cancellationToken)
    {
        if (!double.TryParse(lat, NumberStyles.Float, CultureInfo.InvariantCulture, out var latitude)
            || !double.TryParse(lon, NumberStyles.Float, CultureInfo.InvariantCulture, out var longitude)
            || latitude is < -90 or > 90 || longitude is < -180 or > 180)
        {
            return BadRequest(new { error = "Coordinate non valide." });
        }

        try
        {
            var result = await geocoder.ReverseAsync(latitude, longitude, cancellationToken);
            if (result is null)
                return NotFound(new { error = "Nessun luogo trovato in questa posizione." });

            return Ok(new
            {
                displayName = result.DisplayName,
                regionId = ItalianRegions.Find(result.RegionCode, result.State)?.Id,
            });
        }
        catch (GeocodingUnavailableException)
        {
            return StatusCode(503, new { error = "Servizio di geolocalizzazione non disponibile, riprova tra poco." });
        }
    }

    [HttpGet]
    public IActionResult Thanks()
    {
        return View();
    }

    private ViewResult CreateView(SupporterViewModel model)
    {
        ViewData["MaxPinOffsetMeters"] = nominatimOptions.Value.MaxPinOffsetMeters;
        return View(nameof(Create), model);
    }

    private Task<GeocodingResult?> ResolveAsync(string? address, string? osmType, long? osmId, CancellationToken cancellationToken)
    {
        if (OsmTypes.Normalize(osmType) is { } type && osmId is > 0)
            return geocoder.LookupAsync(type, osmId.Value, cancellationToken);

        return string.IsNullOrWhiteSpace(address)
            ? Task.FromResult<GeocodingResult?>(null)
            : geocoder.GeocodeAsync(address, cancellationToken);
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
