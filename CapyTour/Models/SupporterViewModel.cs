using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;

namespace CapyTour.Models;

public class SupporterViewModel : IValidatableObject
{
    /// <summary>Chiave ModelState per gli errori sul gruppo dei contatti.</summary>
    public const string ContactsKey = "Contacts";

    /// <summary>Chiave ModelState per gli errori sul gruppo delle disponibilità.</summary>
    public const string OffersKey = "Offers";

    [Required(ErrorMessage = "Il nome è obbligatorio.")]
    [StringLength(100, ErrorMessage = "Il nome non può superare {1} caratteri.")]
    [Display(Name = "Nome")]
    public string? Name { get; set; }

    [EmailAddress(ErrorMessage = "Indirizzo email non valido.")]
    [StringLength(256)]
    [Display(Name = "Email")]
    public string? Email { get; set; }

    [Phone(ErrorMessage = "Numero di telefono non valido.")]
    [StringLength(50)]
    [Display(Name = "Telefono")]
    public string? Phone { get; set; }

    [StringLength(500)]
    [Display(Name = "Delta Chat", Prompt = "indirizzo o link di invito")]
    public string? DeltaChat { get; set; }

    [Display(Name = "Offro vitto")]
    public bool OffersFood { get; set; }

    [Display(Name = "Offro alloggio")]
    public bool OffersLodging { get; set; }

    [StringLength(2000, ErrorMessage = "Il testo non può superare {1} caratteri.")]
    [Display(Name = "Altro")]
    public string? OtherOffer { get; set; }

    /// <summary>Regione (obbligatoria); se si verifica un indirizzo viene proposta quella trovata da OpenStreetMap.</summary>
    [Required(ErrorMessage = "Scegli la regione.")]
    [Display(Name = "Regione")]
    public int? RegionId { get; set; }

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

    public bool RequiresAddress => OffersFood || OffersLodging;

    public bool TryGetPin(out double latitude, out double longitude)
    {
        longitude = 0;
        return double.TryParse(PinLatitude, NumberStyles.Float, CultureInfo.InvariantCulture, out latitude)
            && double.TryParse(PinLongitude, NumberStyles.Float, CultureInfo.InvariantCulture, out longitude)
            && latitude is >= -90 and <= 90
            && longitude is >= -180 and <= 180;
    }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (string.IsNullOrWhiteSpace(Email) && string.IsNullOrWhiteSpace(Phone) && string.IsNullOrWhiteSpace(DeltaChat))
        {
            yield return new ValidationResult(
                "Indica almeno un contatto tra email, telefono e Delta Chat.",
                [ContactsKey]);
        }

        if (!OffersFood && !OffersLodging && string.IsNullOrWhiteSpace(OtherOffer))
        {
            yield return new ValidationResult(
                "Indica almeno una forma di supporto: vitto, alloggio o altro.",
                [OffersKey]);
        }

        if (RegionId is { } regionId && !CapyData.Models.ItalianRegions.Exists(regionId))
            yield return new ValidationResult("Regione non valida.", [nameof(RegionId)]);

        if (RequiresAddress && string.IsNullOrWhiteSpace(Address))
        {
            yield return new ValidationResult(
                "Se offri vitto o alloggio devi indicare un indirizzo.",
                [nameof(Address)]);
        }
        else if (RequiresAddress && !TryGetPin(out _, out _))
        {
            yield return new ValidationResult(
                "Verifica l'indirizzo sulla mappa prima di inviare il modulo.",
                [nameof(Address)]);
        }
    }
}
