using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace CapyData.Models;

/// <summary>
/// Tag predefiniti, identificati da un codice stabile.
/// </summary>
public static class TagCodes
{
    public const string Food = "food";
    public const string Lodging = "lodging";
    public const string CriticalMass = "critical_mass";
    public const string Bookstore = "bookstore";
    public const string SocialCenter = "social_center";
    public const string Ecovillage = "ecovillage";
    public const string Association = "association";
    public const string Shelter = "shelter";

    public record Definition(string Code, string Name, TagKind Kind);

    public static readonly IReadOnlyList<Definition> Offers =
    [
        new(Food, "Vitto", TagKind.Offer),
        new(Lodging, "Alloggio", TagKind.Offer),
        new(CriticalMass, "Critical Mass", TagKind.Offer),
        new(Bookstore, "Libreria", TagKind.Offer),
        new(SocialCenter, "Centro Sociale", TagKind.Offer),
        new(Ecovillage, "Ecovillaggio", TagKind.Offer),
        new(Association, "Associazione", TagKind.Offer),
        new(Shelter, "Rifugio", TagKind.Offer),
    ];

    /// <summary>Regioni italiane; il codice è quello ISO 3166-2:IT, restituito anche da OpenStreetMap.</summary>
    public static readonly IReadOnlyList<Definition> Regions =
    [
        new("IT-65", "Abruzzo", TagKind.Region),
        new("IT-77", "Basilicata", TagKind.Region),
        new("IT-78", "Calabria", TagKind.Region),
        new("IT-72", "Campania", TagKind.Region),
        new("IT-45", "Emilia-Romagna", TagKind.Region),
        new("IT-36", "Friuli-Venezia Giulia", TagKind.Region),
        new("IT-62", "Lazio", TagKind.Region),
        new("IT-42", "Liguria", TagKind.Region),
        new("IT-25", "Lombardia", TagKind.Region),
        new("IT-57", "Marche", TagKind.Region),
        new("IT-67", "Molise", TagKind.Region),
        new("IT-21", "Piemonte", TagKind.Region),
        new("IT-75", "Puglia", TagKind.Region),
        new("IT-88", "Sardegna", TagKind.Region),
        new("IT-82", "Sicilia", TagKind.Region),
        new("IT-52", "Toscana", TagKind.Region),
        new("IT-32", "Trentino-Alto Adige", TagKind.Region),
        new("IT-55", "Umbria", TagKind.Region),
        new("IT-23", "Valle d'Aosta", TagKind.Region),
        new("IT-34", "Veneto", TagKind.Region),
    ];

    public static IEnumerable<Definition> All => Offers.Concat(Regions);

    /// <summary>
    /// Individua la regione italiana a partire dal codice ISO 3166-2 (es. "IT-25") o, in mancanza,
    /// dal nome dello stato/regione restituito dal geocoder (es. "Trentino-Alto Adige/Südtirol").
    /// </summary>
    public static Definition? FindRegion(string? isoCode, string? stateName)
    {
        if (!string.IsNullOrWhiteSpace(isoCode))
        {
            var byCode = Regions.FirstOrDefault(r => string.Equals(r.Code, isoCode.Trim(), StringComparison.OrdinalIgnoreCase));
            if (byCode is not null)
                return byCode;
        }

        if (string.IsNullOrWhiteSpace(stateName))
            return null;

        // Confronto tollerante: senza accenti, spazi, trattini e apostrofi. I nomi bilingui sono separati da "/"
        // e quello italiano non è sempre il primo (es. "Sardigna/Sardegna").
        var parts = stateName.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Simplify).ToList();
        return Regions.FirstOrDefault(r =>
        {
            var name = Simplify(r.Name);
            return parts.Any(p => p.StartsWith(name, StringComparison.Ordinal));
        });
    }

    private static string Simplify(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var c in value.Normalize(NormalizationForm.FormD))
        {
            if (char.IsLetter(c) && CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                builder.Append(char.ToLowerInvariant(c));
        }
        return builder.ToString();
    }
}
