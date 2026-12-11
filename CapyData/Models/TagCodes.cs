using System.Collections.Generic;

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

    public static IEnumerable<Definition> All => Offers;
}
