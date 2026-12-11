using CapyData.Models;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;

namespace CapyTour.Models;

/// <summary>Tag selezionabile nei form di gestione, con il numero di supporter a cui è associato.</summary>
public record ManagedTag(int Id, string Name, TagKind Kind, int SupporterCount);

/// <summary>Riga dei risultati della ricerca supporter.</summary>
public record ManagedSupporterRow(
    int Id,
    string Name,
    string? Email,
    string? Phone,
    string? DeltaChat,
    string? OtherOffer,
    string? Address,
    bool HasLocation,
    DateOnly? PlannedVisitOn,
    DateTimeOffset CreatedAt,
    IReadOnlyList<string> TagNames);

public enum SupporterSort
{
    Name = 0,
    PlannedVisit = 1,
    Newest = 2,
}

/// <summary>Criteri di ricerca (dalla query string) e risultati.</summary>
public class SupporterSearchViewModel
{
    /// <summary>Testo cercato in nome, contatti, offerta e indirizzo.</summary>
    public string? Q { get; set; }

    /// <summary>Tag che il supporter deve avere tutti.</summary>
    public List<int> TagIds { get; set; } = [];

    /// <summary>Visita programmata a partire da questa data (inclusa).</summary>
    public DateOnly? VisitFrom { get; set; }

    /// <summary>Visita programmata fino a questa data (inclusa).</summary>
    public DateOnly? VisitTo { get; set; }

    /// <summary>Solo supporter senza visita programmata.</summary>
    public bool NoVisit { get; set; }

    public SupporterSort Sort { get; set; }

    [ValidateNever]
    public IReadOnlyList<ManagedTag> AllTags { get; set; } = [];

    [ValidateNever]
    public IReadOnlyList<ManagedSupporterRow> Results { get; set; } = [];

    public bool HasFilters =>
        !string.IsNullOrWhiteSpace(Q) || TagIds.Count > 0 || VisitFrom is not null || VisitTo is not null || NoVisit;
}

/// <summary>
/// Inserimento e modifica di un supporter da parte del branco: tutti i campi sono liberamente modificabili,
/// l'unico obbligatorio è il nome.
/// </summary>
public class SupporterEditViewModel : IValidatableObject
{
    public const int MaxTagNameLength = 100;

    public int? Id { get; set; }

    [Required(ErrorMessage = "Il nome è obbligatorio.")]
    [StringLength(100, ErrorMessage = "Il nome non può superare {1} caratteri.")]
    [Display(Name = "Nome")]
    public string? Name { get; set; }

    [EmailAddress(ErrorMessage = "Indirizzo email non valido.")]
    [StringLength(256)]
    [Display(Name = "Email")]
    public string? Email { get; set; }

    [StringLength(50)]
    [Display(Name = "Telefono")]
    public string? Phone { get; set; }

    [StringLength(500)]
    [Display(Name = "Delta Chat")]
    public string? DeltaChat { get; set; }

    [StringLength(2000, ErrorMessage = "Il testo non può superare {1} caratteri.")]
    [Display(Name = "Altro che offre")]
    public string? OtherOffer { get; set; }

    [Display(Name = "Visita programmata il")]
    [DataType(DataType.Date)]
    public DateOnly? PlannedVisitOn { get; set; }

    [StringLength(500)]
    [Display(Name = "Indirizzo")]
    public string? Address { get; set; }

    [StringLength(1000)]
    [Display(Name = "Descrizione della posizione")]
    public string? ResolvedAddress { get; set; }

    // Coordinate come stringhe in formato invariante ("41.89"), per non dipendere dalla cultura del server.
    [StringLength(32)]
    [Display(Name = "Latitudine")]
    public string? Latitude { get; set; }

    [StringLength(32)]
    [Display(Name = "Longitudine")]
    public string? Longitude { get; set; }

    /// <summary>Punto trovato da OpenStreetMap per l'indirizzo (valorizzato dalla ricerca sulla mappa).</summary>
    [StringLength(32)]
    public string? GeocodedLatitude { get; set; }

    [StringLength(32)]
    public string? GeocodedLongitude { get; set; }

    [StringLength(10)]
    public string? OsmType { get; set; }

    public long? OsmId { get; set; }

    /// <summary>Tag esistenti assegnati.</summary>
    public List<int> TagIds { get; set; } = [];

    /// <summary>Nomi di nuovi tag da creare (se non esistono già) e assegnare, separati da virgola.</summary>
    [StringLength(1000)]
    [Display(Name = "Nuovi tag")]
    public string? NewTags { get; set; }

    [ValidateNever]
    public DateTimeOffset? CreatedAt { get; set; }

    [ValidateNever]
    public IReadOnlyList<ManagedTag> AllTags { get; set; } = [];

    public bool IsNew => Id is null;

    public static double? ParseCoordinate(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) ? result : null;

    public static string? FormatCoordinate(double? value) =>
        value?.ToString("0.#######", CultureInfo.InvariantCulture);

    /// <summary>Nomi dei nuovi tag, ripuliti e senza duplicati (a meno di maiuscole/minuscole).</summary>
    public IReadOnlyList<string> ParseNewTags() =>
        (NewTags ?? "")
            .Split([',', ';', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(n => string.Join(' ', n.Split(' ', StringSplitOptions.RemoveEmptyEntries)))
            .Where(n => n.Length > 0)
            .DistinctBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var hasLatitude = !string.IsNullOrWhiteSpace(Latitude);
        var hasLongitude = !string.IsNullOrWhiteSpace(Longitude);
        if (hasLatitude != hasLongitude)
        {
            yield return new ValidationResult(
                "Indica sia la latitudine sia la longitudine, oppure nessuna delle due.",
                [nameof(Latitude), nameof(Longitude)]);
        }
        else if (hasLatitude)
        {
            if (ParseCoordinate(Latitude) is not (>= -90 and <= 90))
                yield return new ValidationResult("Latitudine non valida (da -90 a 90).", [nameof(Latitude)]);
            if (ParseCoordinate(Longitude) is not (>= -180 and <= 180))
                yield return new ValidationResult("Longitudine non valida (da -180 a 180).", [nameof(Longitude)]);
        }

        var tooLong = ParseNewTags().FirstOrDefault(n => n.Length > MaxTagNameLength);
        if (tooLong is not null)
        {
            yield return new ValidationResult(
                $"Il nome di un tag non può superare {MaxTagNameLength} caratteri.",
                [nameof(NewTags)]);
        }
    }
}
