using System;
using System.Collections.Generic;

namespace CapyData.Models;

/// <summary>
/// Visitatore che ha dichiarato la propria disponibilità a supportare il progetto.
/// </summary>
public class Supporter
{
    public int Id { get; set; }

    public required string Name { get; set; }

    // Contatti: almeno uno tra email e telefono deve essere valorizzato; Url (http/https) è facoltativo.
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? Url { get; set; }

    // Disponibilità: non esclusive, almeno una deve essere valorizzata.
    // Vitto e alloggio sono rappresentati dai tag predefiniti (TagCodes.Food, TagCodes.Lodging).
    public string? OtherOffer { get; set; }

    // Indirizzo geolocalizzato su OpenStreetMap: obbligatorio nel modulo pubblico
    // (i supporter inseriti in precedenza possono non averlo).
    public string? Address { get; set; }

    // Punto restituito da OpenStreetMap per l'indirizzo.
    public double? GeocodedLatitude { get; set; }
    public double? GeocodedLongitude { get; set; }

    // Posizione finale del pin: coincide con il punto geocodificato o è stata spostata dall'utente.
    public double? Latitude { get; set; }
    public double? Longitude { get; set; }
    public string? OsmType { get; set; }
    public long? OsmId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// Visite programmate al luogo (al più una per giorno). Gestite solo dal branco (HerdLeader/Matriarch),
    /// non compilabili dal modulo pubblico.
    /// </summary>
    public ICollection<Visit> PlannedVisits { get; set; } = [];

    /// <summary>
    /// Regione, sempre ricavata dalla posizione e mai indicata dall'utente:
    /// assente se il supporter non ha una posizione o se questa non si trova in Italia.
    /// </summary>
    public int? RegionId { get; set; }
    public Region? Region { get; set; }

    /// <summary>Tag associati: disponibilità (vitto, alloggio, ...) e tag liberi.</summary>
    public ICollection<Tag> Tags { get; set; } = [];

    /// <summary>Email archiviate (inviate o ricevute) associate al supporter.</summary>
    public ICollection<Email> Emails { get; set; } = [];
}
