using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Services;

/// <param name="RegionCode">Codice ISO 3166-2 della regione (es. "IT-25"), se noto.</param>
/// <param name="State">Nome della regione/stato restituito da OpenStreetMap, se noto.</param>
public record GeocodingResult(
    string DisplayName, double Latitude, double Longitude, string OsmType, long OsmId,
    string? RegionCode = null, string? State = null);

public record AddressSuggestion(string Label, double Latitude, double Longitude, string OsmType, long OsmId);

public interface IGeocodingService
{
    /// <summary>
    /// Risolve un indirizzo testuale su OpenStreetMap. Restituisce null se l'indirizzo non viene trovato.
    /// Lancia <see cref="GeocodingUnavailableException"/> se il servizio non è raggiungibile.
    /// </summary>
    Task<GeocodingResult?> GeocodeAsync(string address, CancellationToken cancellationToken);

    /// <summary>
    /// Verifica un oggetto OpenStreetMap a partire dal suo identificativo (es. un suggerimento scelto dall'utente).
    /// </summary>
    Task<GeocodingResult?> LookupAsync(string osmType, long osmId, CancellationToken cancellationToken);

    /// <summary>Descrive il luogo che si trova nelle coordinate indicate (reverse-geocoding).</summary>
    Task<GeocodingResult?> ReverseAsync(double latitude, double longitude, CancellationToken cancellationToken);
}

public interface IAddressSuggestionService
{
    /// <summary>Suggerimenti di indirizzi mentre l'utente digita (search-as-you-type).</summary>
    Task<IReadOnlyList<AddressSuggestion>> SuggestAsync(string query, CancellationToken cancellationToken);
}

public static class GeoDistance
{
    /// <summary>Distanza in metri tra due punti (formula dell'emisenoverso).</summary>
    public static double Meters(double lat1, double lon1, double lat2, double lon2)
    {
        const double earthRadius = 6_371_000;
        static double Rad(double deg) => deg * Math.PI / 180;
        var dLat = Rad(lat2 - lat1);
        var dLon = Rad(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
              + Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * earthRadius * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }
}

public static class OsmTypes
{
    /// <summary>
    /// Normalizza il tipo di oggetto OSM ("N"/"node", "W"/"way", "R"/"relation") alla forma estesa.
    /// Restituisce null se il valore non è riconosciuto.
    /// </summary>
    public static string? Normalize(string? value) => value?.Trim().ToLowerInvariant() switch
    {
        "n" or "node" => "node",
        "w" or "way" => "way",
        "r" or "relation" => "relation",
        _ => null,
    };
}

public class GeocodingUnavailableException(string message, Exception? inner = null) : Exception(message, inner);

public class NominatimOptions
{
    [Required, Url]
    public string BaseUrl { get; set; } = "https://nominatim.openstreetmap.org/";

    /// <summary>
    /// La policy di Nominatim richiede uno User-Agent che identifichi l'applicazione.
    /// </summary>
    [Required]
    public string UserAgent { get; set; } = "CapyTour/1.0";

    /// <summary>Codici paese ISO 3166-1 alpha2 separati da virgola (es. "it"); vuoto = nessun filtro.</summary>
    public string? CountryCodes { get; set; }

    public string AcceptLanguage { get; set; } = "it";

    /// <summary>
    /// Distanza massima (metri) di cui l'utente può spostare il pin rispetto al punto trovato da OpenStreetMap.
    /// </summary>
    [Range(1, 100_000)]
    public int MaxPinOffsetMeters { get; set; } = 1000;
}

public class PhotonOptions
{
    /// <summary>
    /// Photon (komoot) è un geocoder su dati OpenStreetMap pensato per la ricerca durante la digitazione,
    /// uso che la policy del Nominatim pubblico non consente.
    /// </summary>
    [Required, Url]
    public string BaseUrl { get; set; } = "https://photon.komoot.io/";

    /// <summary>Lingua dei risultati: default (nomi locali), en, de, fr.</summary>
    public string Language { get; set; } = "default";

    [Range(1, 20)]
    public int Limit { get; set; } = 6;
}

/// <summary>
/// Geocoder basato su Nominatim (OpenStreetMap). Rispetta la policy d'uso pubblica:
/// al massimo una richiesta al secondo e caching dei risultati.
/// </summary>
public class NominatimGeocodingService(
    HttpClient httpClient,
    IMemoryCache cache,
    IOptions<NominatimOptions> options,
    ILogger<NominatimGeocodingService> logger) : IGeocodingService
{
    private static readonly SemaphoreSlim Throttle = new(1, 1);
    private static DateTimeOffset _lastRequest = DateTimeOffset.MinValue;
    private static readonly TimeSpan MinInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan CacheDuration = TimeSpan.FromHours(6);

    public Task<GeocodingResult?> GeocodeAsync(string address, CancellationToken cancellationToken)
    {
        var normalized = address.Trim();
        if (normalized.Length == 0)
            return Task.FromResult<GeocodingResult?>(null);

        var url = $"search?format=jsonv2&addressdetails=1&limit=1&q={Uri.EscapeDataString(normalized)}";
        var countryCodes = options.Value.CountryCodes;
        if (!string.IsNullOrWhiteSpace(countryCodes))
            url += "&countrycodes=" + Uri.EscapeDataString(countryCodes);

        return QueryAsync<NominatimPlace[]>("search:" + normalized.ToLowerInvariant(), url,
            places => places is { Length: > 0 } ? ToResult(places[0]) : null, cancellationToken);
    }

    public Task<GeocodingResult?> LookupAsync(string osmType, long osmId, CancellationToken cancellationToken)
    {
        var type = OsmTypes.Normalize(osmType);
        if (type is null || osmId <= 0)
            return Task.FromResult<GeocodingResult?>(null);

        var url = $"lookup?format=jsonv2&addressdetails=1&osm_ids={char.ToUpperInvariant(type[0])}{osmId}";
        return QueryAsync<NominatimPlace[]>($"lookup:{type}:{osmId}", url,
            places => places is { Length: > 0 } ? ToResult(places[0]) : null, cancellationToken);
    }

    public Task<GeocodingResult?> ReverseAsync(double latitude, double longitude, CancellationToken cancellationToken)
    {
        // Arrotondamento a ~1 m: sufficiente per la descrizione e utile per il caching.
        var lat = Math.Round(latitude, 5).ToString(CultureInfo.InvariantCulture);
        var lon = Math.Round(longitude, 5).ToString(CultureInfo.InvariantCulture);
        var url = $"reverse?format=jsonv2&addressdetails=1&zoom=18&lat={lat}&lon={lon}";
        return QueryAsync<NominatimPlace>($"reverse:{lat}:{lon}", url,
            place => place is { Error: null } ? ToResult(place) : null, cancellationToken);
    }

    private async Task<GeocodingResult?> QueryAsync<T>(
        string cacheKey, string url, Func<T?, GeocodingResult?> map, CancellationToken cancellationToken)
    {
        cacheKey = "nominatim:v2:" + cacheKey;
        if (cache.TryGetValue(cacheKey, out GeocodingResult? cached))
            return cached;

        T? payload;
        await Throttle.WaitAsync(cancellationToken);
        try
        {
            var wait = _lastRequest + MinInterval - DateTimeOffset.UtcNow;
            if (wait > TimeSpan.Zero)
                await Task.Delay(wait, cancellationToken);

            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.TryAddWithoutValidation("Accept-Language", options.Value.AcceptLanguage);
            try
            {
                using var response = await httpClient.SendAsync(request, cancellationToken);
                response.EnsureSuccessStatusCode();
                payload = await response.Content.ReadFromJsonAsync<T>(cancellationToken);
            }
            catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException
                                       && !cancellationToken.IsCancellationRequested)
            {
                logger.LogWarning(ex, "Richiesta a Nominatim fallita: {Url}", url);
                throw new GeocodingUnavailableException("Servizio di geolocalizzazione non disponibile.", ex);
            }
            finally
            {
                _lastRequest = DateTimeOffset.UtcNow;
            }
        }
        finally
        {
            Throttle.Release();
        }

        var result = map(payload);
        cache.Set(cacheKey, result, CacheDuration);
        return result;
    }

    private static GeocodingResult? ToResult(NominatimPlace place)
    {
        if (!double.TryParse(place.Lat, NumberStyles.Float, CultureInfo.InvariantCulture, out var lat)
            || !double.TryParse(place.Lon, NumberStyles.Float, CultureInfo.InvariantCulture, out var lon)
            || string.IsNullOrWhiteSpace(place.DisplayName))
        {
            return null;
        }

        return new GeocodingResult(place.DisplayName, lat, lon, OsmTypes.Normalize(place.OsmType) ?? "", place.OsmId,
            place.Address?.RegionCode, place.Address?.State);
    }

    private sealed class NominatimPlace
    {
        [JsonPropertyName("lat")] public string? Lat { get; set; }
        [JsonPropertyName("lon")] public string? Lon { get; set; }
        [JsonPropertyName("display_name")] public string? DisplayName { get; set; }
        [JsonPropertyName("osm_type")] public string? OsmType { get; set; }
        [JsonPropertyName("osm_id")] public long OsmId { get; set; }
        [JsonPropertyName("error")] public string? Error { get; set; }
        [JsonPropertyName("address")] public NominatimAddress? Address { get; set; }
    }

    private sealed class NominatimAddress
    {
        [JsonPropertyName("state")] public string? State { get; set; }
        // Codice ISO 3166-2 della suddivisione di livello 4 (in Italia la regione).
        [JsonPropertyName("ISO3166-2-lvl4")] public string? RegionCode { get; set; }
    }
}

/// <summary>
/// Suggerimenti di indirizzi tramite Photon (dati OpenStreetMap).
/// </summary>
public class PhotonSuggestionService(
    HttpClient httpClient,
    IMemoryCache cache,
    IOptions<PhotonOptions> photonOptions,
    IOptions<NominatimOptions> nominatimOptions,
    ILogger<PhotonSuggestionService> logger) : IAddressSuggestionService
{
    public async Task<IReadOnlyList<AddressSuggestion>> SuggestAsync(string query, CancellationToken cancellationToken)
    {
        var normalized = query.Trim();
        if (normalized.Length < 3)
            return [];

        var cacheKey = "photon:" + normalized.ToLowerInvariant();
        if (cache.TryGetValue(cacheKey, out IReadOnlyList<AddressSuggestion>? cached) && cached is not null)
            return cached;

        var settings = photonOptions.Value;
        // Si chiedono più risultati del necessario perché alcuni vengono scartati dal filtro per paese.
        var url = $"api/?q={Uri.EscapeDataString(normalized)}&limit={settings.Limit * 2}&lang={Uri.EscapeDataString(settings.Language)}";

        PhotonResponse? response;
        try
        {
            response = await httpClient.GetFromJsonAsync<PhotonResponse>(url, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or System.Text.Json.JsonException
                                   && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Richiesta a Photon fallita per {Query}", normalized);
            throw new GeocodingUnavailableException("Servizio di suggerimento indirizzi non disponibile.", ex);
        }

        var countries = (nominatimOptions.Value.CountryCodes ?? "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(c => c.ToUpperInvariant())
            .ToHashSet();

        var suggestions = (response?.Features ?? [])
            .Where(f => f.Properties is not null && f.Geometry?.Coordinates is { Length: 2 })
            .Where(f => countries.Count == 0 || countries.Contains(f.Properties!.CountryCode?.ToUpperInvariant() ?? ""))
            .Select(f => (Feature: f, Type: OsmTypes.Normalize(f.Properties!.OsmType)))
            .Where(x => x.Type is not null && x.Feature.Properties!.OsmId > 0)
            .Select(x => new AddressSuggestion(
                FormatLabel(x.Feature.Properties!),
                x.Feature.Geometry!.Coordinates![1],
                x.Feature.Geometry!.Coordinates![0],
                x.Type!,
                x.Feature.Properties!.OsmId))
            .DistinctBy(s => s.Label)
            .Take(settings.Limit)
            .ToList();

        cache.Set(cacheKey, (IReadOnlyList<AddressSuggestion>)suggestions, TimeSpan.FromHours(1));
        return suggestions;
    }

    private static string FormatLabel(PhotonProperties p)
    {
        var street = string.Join(" ", new[] { p.Street, p.HouseNumber }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var locality = string.Join(" ", new[] { p.Postcode, p.City ?? p.Town ?? p.Village }.Where(s => !string.IsNullOrWhiteSpace(s)));
        var parts = new List<string?> { p.Name, street, p.District, locality, p.State, p.Country };
        return string.Join(", ", parts
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Distinct(StringComparer.OrdinalIgnoreCase));
    }

    private sealed class PhotonResponse
    {
        [JsonPropertyName("features")] public PhotonFeature[]? Features { get; set; }
    }

    private sealed class PhotonFeature
    {
        [JsonPropertyName("properties")] public PhotonProperties? Properties { get; set; }
        [JsonPropertyName("geometry")] public PhotonGeometry? Geometry { get; set; }
    }

    private sealed class PhotonGeometry
    {
        // GeoJSON: [longitudine, latitudine]
        [JsonPropertyName("coordinates")] public double[]? Coordinates { get; set; }
    }

    private sealed class PhotonProperties
    {
        [JsonPropertyName("osm_type")] public string? OsmType { get; set; }
        [JsonPropertyName("osm_id")] public long OsmId { get; set; }
        [JsonPropertyName("name")] public string? Name { get; set; }
        [JsonPropertyName("street")] public string? Street { get; set; }
        [JsonPropertyName("housenumber")] public string? HouseNumber { get; set; }
        [JsonPropertyName("postcode")] public string? Postcode { get; set; }
        [JsonPropertyName("district")] public string? District { get; set; }
        [JsonPropertyName("city")] public string? City { get; set; }
        [JsonPropertyName("town")] public string? Town { get; set; }
        [JsonPropertyName("village")] public string? Village { get; set; }
        [JsonPropertyName("state")] public string? State { get; set; }
        [JsonPropertyName("country")] public string? Country { get; set; }
        [JsonPropertyName("countrycode")] public string? CountryCode { get; set; }
    }
}
