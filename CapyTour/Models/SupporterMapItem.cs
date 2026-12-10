using System;

namespace CapyTour.Models;

/// <summary>
/// Dati di un supporter mostrati sulla mappa riservata (pin e scheda informativa).
/// </summary>
public record SupporterMapItem(
    int Id,
    string Name,
    string? Email,
    string? Phone,
    string? DeltaChat,
    bool OffersFood,
    bool OffersLodging,
    string? OtherOffer,
    string? Address,
    string? ResolvedAddress,
    double? Latitude,
    double? Longitude,
    DateTimeOffset CreatedAt);
