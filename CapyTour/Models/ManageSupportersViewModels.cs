using CapyData.Models;
using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;

namespace CapyTour.Models;

/// <summary>Tipologia di tag: i tag sono presentati raggruppati per tipologia.</summary>
/// <param name="FreeAdd">Se si possono creare nuovi tag della tipologia digitandone il nome.</param>
public record ManagedTagKind(int Id, string Description, bool FreeAdd);

/// <summary>Tag selezionabile nei form di gestione, con il numero di supporter a cui è associato.</summary>
public record ManagedTag(int Id, string Name, ManagedTagKind Kind, int SupporterCount);

/// <summary>Regione selezionabile nei filtri, con il numero di supporter che vi si trovano.</summary>
public record ManagedRegion(int Id, string Name, int SupporterCount);

/// <summary>Modello di email nel menu di invio dell'elenco dei supporter.</summary>
public record ManagedEmailTemplate(int Id, string Description);

/// <summary>Visita programmata, come inviata alle pagine (JSON) per elenchi e filtri.</summary>
public class PlannedVisitItem
{
    public DateOnly Date { get; set; }

    public TimeOnly? Time { get; set; }

    public bool IsPublicEvent { get; set; }
}

/// <summary>
/// Visita nel form del supporter. Titolo, descrizione e link valgono solo per gli eventi pubblici,
/// per i quali il titolo è obbligatorio.
/// </summary>
public class VisitEditItem
{
    public DateOnly Date { get; set; }

    public TimeOnly? Time { get; set; }

    public bool IsPublicEvent { get; set; }

    [StringLength(200, ErrorMessage = "Il titolo non può superare {1} caratteri.")]
    public string? Title { get; set; }

    [StringLength(2000, ErrorMessage = "La descrizione non può superare {1} caratteri.")]
    public string? Description { get; set; }

    [StringLength(500, ErrorMessage = "Il link non può superare {1} caratteri.")]
    public string? Url { get; set; }
}

/// <summary>Supporter inviato alla pagina di gestione (mappa ed elenco), filtrato e ordinato nel browser.</summary>
public record ManagedSupporterItem(
    int Id,
    string Name,
    string? Email,
    string? Phone,
    string? Url,
    string? OtherOffer,
    string? Address,
    double? Latitude,
    double? Longitude,
    IReadOnlyList<PlannedVisitItem> PlannedVisits,
    DateTimeOffset CreatedAt,
    int? RegionId,
    IReadOnlyList<int> TagIds,
    int UnreadEmailCount);

/// <summary>
/// Email scambiata con un supporter, come compare nell'elenco della pagina di modifica:
/// il contenuto viene letto a parte, solo quando si apre il messaggio. <see cref="HasAttachments"/> considera
/// solo gli allegati veri e propri, non le immagini incorporate nel corpo.
/// </summary>
public record SupporterEmailItem(
    int Id,
    EmailDirection Direction,
    DateTimeOffset Date,
    string Subject,
    bool IsRead,
    bool HasAttachments)
{
    public bool IsIncoming => Direction == EmailDirection.Incoming;

    /// <summary>Mittente da mostrare nella riga (nelle conversazioni, dove i messaggi possono avere mittenti diversi).</summary>
    public string? From { get; init; }

    /// <summary>Indica se si può rispondere all'email dalla pagina (che deve avere l'editor delle email).</summary>
    public bool CanReply { get; init; } = true;
}

public enum SupporterSort
{
    Name = 0,
    PlannedVisit = 1,
    Newest = 2,
}

/// <summary>
/// Stato iniziale dei filtri (dalla query string, per ritrovarli tornando dalla modifica).
/// La ricerca vera e propria avviene nel browser, a ogni modifica dei filtri.
/// </summary>
public class SupporterSearchViewModel
{
    /// <summary>Testo cercato in nome, contatti, offerta e indirizzo.</summary>
    public string? Q { get; set; }

    /// <summary>Tag scelti: tra tag dello stesso tipo basta uno, tra tipi diversi devono valere tutti.</summary>
    public List<int> TagIds { get; set; } = [];

    /// <summary>Regioni scelte: basta che il supporter si trovi in una di esse.</summary>
    public List<int> RegionIds { get; set; } = [];

    /// <summary>Almeno una visita programmata a partire da questa data (inclusa) e fino a <see cref="VisitTo"/>.</summary>
    public DateOnly? VisitFrom { get; set; }

    /// <summary>Almeno una visita programmata fino a questa data (inclusa) e da <see cref="VisitFrom"/>.</summary>
    public DateOnly? VisitTo { get; set; }

    /// <summary>Solo supporter con almeno una visita programmata.</summary>
    public bool HasVisit { get; set; }

    /// <summary>Solo supporter con almeno una visita segnata come evento pubblico.</summary>
    public bool HasPublicEvent { get; set; }

    /// <summary>Solo supporter con almeno un'email ricevuta non ancora letta.</summary>
    public bool UnreadEmails { get; set; }

    /// <summary>Elenca solo i supporter senza posizione, che non compaiono sulla mappa (che viene nascosta).</summary>
    public bool Unlocated { get; set; }

    public SupporterSort Sort { get; set; }

    [ValidateNever]
    public IReadOnlyList<ManagedTag> AllTags { get; set; } = [];

    [ValidateNever]
    public IReadOnlyList<ManagedRegion> AllRegions { get; set; } = [];

    /// <summary>Modelli di email inviabili ai supporter selezionati nell'elenco.</summary>
    public IReadOnlyList<ManagedEmailTemplate> AllEmailTemplates { get; set; } = [];

    /// <summary>Indica se l'invio tramite Cloudflare Email Sending è configurato.</summary>
    public bool EmailSendingConfigured { get; set; }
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
    [Display(Name = "URL")]
    public string? Url { get; set; }

    [StringLength(2000, ErrorMessage = "Il testo non può superare {1} caratteri.")]
    [Display(Name = "Altro che offre")]
    public string? OtherOffer { get; set; }

    /// <summary>
    /// Visite programmate, al più una per giorno: la data di una visita già inserita non si modifica,
    /// l'ora sì.
    /// </summary>
    public List<VisitEditItem> PlannedVisits { get; set; } = [];

    [StringLength(500)]
    [Display(Name = "Indirizzo")]
    public string? Address { get; set; }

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

    /// <summary>
    /// Nomi di nuovi tag da creare (se non esistono già) e assegnare, separati da virgola, per id della tipologia:
    /// considerati solo per le tipologie che lo consentono (<see cref="ManagedTagKind.FreeAdd"/>).
    /// </summary>
    public Dictionary<int, string?> NewTags { get; set; } = [];

    [ValidateNever]
    public DateTimeOffset? CreatedAt { get; set; }

    /// <summary>
    /// Solo per i nuovi sostenitori creati da una conversazione: un'email della conversazione, le cui email
    /// senza sostenitore vengono associate al nuovo sostenitore.
    /// </summary>
    public int? AssignEmailId { get; set; }

    /// <summary>Pagina di ricerca da cui si è arrivati (con filtri e vista della mappa), a cui tornare dopo il salvataggio.</summary>
    [ValidateNever]
    public string? ReturnUrl { get; set; }

    [ValidateNever]
    public IReadOnlyList<ManagedTag> AllTags { get; set; } = [];

    [ValidateNever]
    public IReadOnlyList<ManagedTagKind> AllTagKinds { get; set; } = [];

    /// <summary>Email scambiate con il supporter, dalla più recente.</summary>
    [ValidateNever]
    public IReadOnlyList<SupporterEmailItem> Emails { get; set; } = [];

    /// <summary>
    /// Indirizzo email salvato del supporter, a cui vanno le nuove email e le risposte
    /// (può differire dal campo del form finché non si salva).
    /// </summary>
    [ValidateNever]
    public string? SavedEmail { get; set; }

    /// <summary>Indica se l'invio tramite Cloudflare Email Sending è configurato.</summary>
    [ValidateNever]
    public bool EmailSendingConfigured { get; set; }

    public bool IsNew => Id is null;

    public static double? ParseCoordinate(string? value) =>
        double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var result) ? result : null;

    public static string? FormatCoordinate(double? value) =>
        value?.ToString("0.#######", CultureInfo.InvariantCulture);

    /// <summary>Nomi dei nuovi tag di una tipologia, ripuliti e senza duplicati (a meno di maiuscole/minuscole).</summary>
    public IReadOnlyList<string> ParseNewTags(int tagKindId) =>
        ParseTagNames(NewTags.GetValueOrDefault(tagKindId));

    /// <summary>Nomi di tag separati da virgola, ripuliti e senza duplicati (a meno di maiuscole/minuscole).</summary>
    public static List<string> ParseTagNames(string? names) =>
        (names ?? "")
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

        if (PlannedVisits.GroupBy(v => v.Date).Any(g => g.Count() > 1))
        {
            yield return new ValidationResult(
                "Non è possibile programmare più visite nella stessa data.",
                [nameof(PlannedVisits)]);
        }

        for (var i = 0; i < PlannedVisits.Count; i++)
        {
            var visit = PlannedVisits[i];
            if (!visit.IsPublicEvent)
                continue;
            if (string.IsNullOrWhiteSpace(visit.Title))
            {
                yield return new ValidationResult(
                    "Il titolo è obbligatorio per un evento pubblico.",
                    [$"{nameof(PlannedVisits)}[{i}].{nameof(VisitEditItem.Title)}"]);
            }
            if (!string.IsNullOrWhiteSpace(visit.Url) && !SupporterViewModel.IsValidUrl(visit.Url))
            {
                yield return new ValidationResult(
                    "Indica un indirizzo http:// o https:// valido.",
                    [$"{nameof(PlannedVisits)}[{i}].{nameof(VisitEditItem.Url)}"]);
            }
        }

        foreach (var (tagKindId, names) in NewTags)
        {
            if (ParseTagNames(names).Any(n => n.Length > MaxTagNameLength))
            {
                yield return new ValidationResult(
                    $"Il nome di un tag non può superare {MaxTagNameLength} caratteri.",
                    [$"{nameof(NewTags)}[{tagKindId}]"]);
            }
        }
    }
}
