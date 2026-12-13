using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace CapyData.Models;

/// <summary>
/// Regione italiana, ricavata dalla posizione del supporter (che può non averne una).
/// Le regioni sono dati fissi (<see cref="ItalianRegions.All"/>), inseriti dalle migrazioni.
/// </summary>
public class Region
{
    public int Id { get; set; }

    /// <summary>Codice ISO 3166-2:IT (es. "IT-25"), restituito anche da OpenStreetMap.</summary>
    public required string Code { get; set; }

    public required string Name { get; set; }

    public ICollection<Supporter> Supporters { get; set; } = [];
}

/// <summary>
/// Elenco delle regioni italiane con identificativi stabili, e riconoscimento della regione
/// a partire dai dati del geocoder.
/// </summary>
public static class ItalianRegions
{
    public record Definition(int Id, string Code, string Name);

    // Gli Id sono chiavi del database: non vanno cambiati né riutilizzati.
    public static readonly IReadOnlyList<Definition> All =
    [
        new(1, "IT-65", "Abruzzo"),
        new(2, "IT-77", "Basilicata"),
        new(3, "IT-78", "Calabria"),
        new(4, "IT-72", "Campania"),
        new(5, "IT-45", "Emilia-Romagna"),
        new(6, "IT-36", "Friuli-Venezia Giulia"),
        new(7, "IT-62", "Lazio"),
        new(8, "IT-42", "Liguria"),
        new(9, "IT-25", "Lombardia"),
        new(10, "IT-57", "Marche"),
        new(11, "IT-67", "Molise"),
        new(12, "IT-21", "Piemonte"),
        new(13, "IT-75", "Puglia"),
        new(14, "IT-88", "Sardegna"),
        new(15, "IT-82", "Sicilia"),
        new(16, "IT-52", "Toscana"),
        new(17, "IT-32", "Trentino-Alto Adige"),
        new(18, "IT-55", "Umbria"),
        new(19, "IT-23", "Valle d'Aosta"),
        new(20, "IT-34", "Veneto"),
    ];

    public static bool Exists(int id) => All.Any(r => r.Id == id);
    /// <summary>
    /// Individua la regione a partire dal codice ISO 3166-2 (es. "IT-25") o, in mancanza,
    /// dal nome dello stato/regione restituito dal geocoder (es. "Trentino-Alto Adige/Südtirol").
    /// </summary>
    public static Definition? Find(string? isoCode, string? stateName)
    {
        if (!string.IsNullOrWhiteSpace(isoCode))
        {
            var byCode = All.FirstOrDefault(r => string.Equals(r.Code, isoCode.Trim(), StringComparison.OrdinalIgnoreCase));
            if (byCode is not null)
                return byCode;
        }

        if (string.IsNullOrWhiteSpace(stateName))
            return null;

        // Confronto tollerante: senza accenti, spazi, trattini e apostrofi. I nomi bilingui sono separati da "/"
        // e quello italiano non è sempre il primo (es. "Sardigna/Sardegna").
        var parts = stateName.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(Simplify).ToList();
        return All.FirstOrDefault(r =>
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
