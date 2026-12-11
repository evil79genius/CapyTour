using CapyData.Models;
using System;
using System.Collections.Generic;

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
    string? OtherOffer,
    string? Address,
    string? ResolvedAddress,
    double? Latitude,
    double? Longitude,
    DateTimeOffset CreatedAt,
    IReadOnlyList<int> TagIds);

/// <summary>
/// Tag disponibile come filtro sulla mappa, con il numero di supporter a cui è associato.
/// </summary>
public record SupporterMapTag(int Id, string Name, TagKind Kind, int SupporterCount);

/// <summary>
/// Pagina della mappa: tag per i filtri e supporter senza posizione (elencati sotto la mappa).
/// </summary>
public record SupportersMapViewModel(IReadOnlyList<SupporterMapTag> Tags, IReadOnlyList<SupporterMapItem> Unlocated);
