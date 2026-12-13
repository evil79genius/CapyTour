using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CapyTour.Models;

public partial class SupporterViewModel : IValidatableObject
{
    /// <summary>Chiave ModelState per gli errori sul gruppo dei contatti.</summary>
    public const string ContactsKey = "Contacts";

    /// <summary>Chiave ModelState per gli errori sul gruppo delle disponibilità.</summary>
    public const string OffersKey = "Offers";

    [Required(ErrorMessage = "Il nome è obbligatorio.")]
    [StringLength(100, ErrorMessage = "Il nome non può superare {1} caratteri.")]
    [Display(Name = "Nome")]
    public string? Name { get; set; }

    [StringLength(256, ErrorMessage = "L'email non può superare {1} caratteri.")]
    [Display(Name = "Email")]
    public string? Email { get; set; }

    [StringLength(50, ErrorMessage = "Il telefono non può superare {1} caratteri.")]
    [Display(Name = "Telefono")]
    public string? Phone { get; set; }

    [StringLength(500, ErrorMessage = "L'URL non può superare {1} caratteri.")]
    [Display(Name = "URL", Prompt = "https://…")]
    public string? Url { get; set; }

    [Display(Name = "Offro vitto")]
    public bool OffersFood { get; set; }

    [Display(Name = "Offro alloggio")]
    public bool OffersLodging { get; set; }

    [StringLength(2000, ErrorMessage = "Il testo non può superare {1} caratteri.")]
    [Display(Name = "Altro")]
    public string? OtherOffer { get; set; }

    // La regione non è indicata dall'utente: il server la ricava dalla posizione verificata.

    [Required(ErrorMessage = "La posizione è obbligatoria.")]
    [StringLength(500)]
    [Display(Name = "Indirizzo")]
    public string? Address { get; set; }

    /// <summary>
    /// Posizione del pin scelta sulla mappa (eventualmente trascinato), in formato invariante ("41.89").
    /// Viene valorizzata dal client solo dopo che l'indirizzo è stato verificato su OpenStreetMap.
    /// Stringhe e non double per non dipendere dalla cultura del server nel model binding.
    /// </summary>
    [StringLength(32)]
    public string? PinLatitude { get; set; }

    [StringLength(32)]
    public string? PinLongitude { get; set; }

    /// <summary>
    /// Oggetto OpenStreetMap corrispondente all'indirizzo verificato (scelto dai suggerimenti o trovato per testo).
    /// Il server lo verifica di nuovo all'invio.
    /// </summary>
    [StringLength(10)]
    public string? OsmType { get; set; }

    public long? OsmId { get; set; }

    public bool TryGetPin(out double latitude, out double longitude)
    {
        longitude = 0;
        return double.TryParse(PinLatitude, NumberStyles.Float, CultureInfo.InvariantCulture, out latitude)
            && double.TryParse(PinLongitude, NumberStyles.Float, CultureInfo.InvariantCulture, out longitude)
            && latitude is >= -90 and <= 90
            && longitude is >= -180 and <= 180;
    }

    // Le stesse regole sono replicate in wwwroot/js/supporters.js.

    /// <summary>Email ben formata: parte locale, "@", dominio con almeno un punto; niente spazi.</summary>
    [GeneratedRegex(@"^[^@\s]+@[^@\s.]+(\.[^@\s.]+)+$")]
    private static partial Regex EmailRegex();

    /// <summary>Telefono: solo cifre e spazi, con un "+" facoltativo all'inizio.</summary>
    [GeneratedRegex(@"^\+?[0-9 ]*[0-9][0-9 ]*$")]
    private static partial Regex PhoneRegex();

    public static bool IsValidEmail(string? value) => value is not null && EmailRegex().IsMatch(value.Trim());

    public static bool IsValidPhone(string? value) => value is not null && PhoneRegex().IsMatch(value.Trim());

    /// <summary>URL: "http://" o "https://" seguito da almeno un carattere, senza spazi.</summary>
    [GeneratedRegex(@"^https?://[^\s/?#]+\S*$", RegexOptions.IgnoreCase)]
    private static partial Regex UrlRegex();

    public static bool IsValidUrl(string? value) =>
        value is not null
        && UrlRegex().IsMatch(value.Trim())
        && Uri.TryCreate(value.Trim(), UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps)
        && !string.IsNullOrEmpty(uri.Host)
        && Uri.IsWellFormedUriString(uri.AbsoluteUri, UriKind.Absolute);

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.IsNullOrWhiteSpace(Email) && !IsValidEmail(Email))
            yield return new ValidationResult("Indirizzo email non valido.", [nameof(Email)]);

        if (!string.IsNullOrWhiteSpace(Phone) && !IsValidPhone(Phone))
        {
            yield return new ValidationResult(
                "Il telefono può contenere solo cifre e spazi, con un + facoltativo all'inizio.",
                [nameof(Phone)]);
        }

        if (!string.IsNullOrWhiteSpace(Url) && !IsValidUrl(Url))
            yield return new ValidationResult("Indica un indirizzo http:// o https:// valido.", [nameof(Url)]);

        if (string.IsNullOrWhiteSpace(Email) && string.IsNullOrWhiteSpace(Phone))
        {
            yield return new ValidationResult(
                "Indica almeno un contatto tra email e telefono.",
                [ContactsKey]);
        }

        if (!OffersFood && !OffersLodging && string.IsNullOrWhiteSpace(OtherOffer))
        {
            yield return new ValidationResult(
                "Indica almeno una forma di supporto: vitto, alloggio o altro.",
                [OffersKey]);
        }

        if (!string.IsNullOrWhiteSpace(Address) && !TryGetPin(out _, out _))
        {
            yield return new ValidationResult(
                "Verifica l'indirizzo sulla mappa prima di inviare il modulo.",
                [nameof(Address)]);
        }
    }
}
