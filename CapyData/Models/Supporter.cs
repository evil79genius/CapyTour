using System;

namespace CapyData.Models;

/// <summary>
/// Visitatore che ha dichiarato la propria disponibilità a supportare il progetto.
/// </summary>
public class Supporter
{
    public int Id { get; set; }

    public required string Name { get; set; }

    // Contatti: almeno uno deve essere valorizzato.
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? DeltaChat { get; set; }

    // Disponibilità: non esclusive, almeno una deve essere valorizzata.
    public bool OffersFood { get; set; }
    public bool OffersLodging { get; set; }
    public string? OtherOffer { get; set; }

    // Indirizzo (obbligatorio se si offre vitto e/o alloggio), geolocalizzato su OpenStreetMap.
    public string? Address { get; set; }
    public string? ResolvedAddress { get; set; }

    // Punto restituito da OpenStreetMap per l'indirizzo.
    public double? GeocodedLatitude { get; set; }
    public double? GeocodedLongitude { get; set; }

    // Posizione finale del pin: coincide con il punto geocodificato o è stata spostata dall'utente.
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? OsmType { get; set; }
    public long? OsmId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
