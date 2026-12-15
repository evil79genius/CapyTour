using System.Collections.Generic;

namespace CapyData.Models;

/// <summary>
/// Etichetta associabile ai supporter, appartenente a una tipologia (<see cref="TagKind"/>).
/// Il nome è unico all'interno della tipologia.
/// </summary>
public class Tag
{
    /// <summary>Id del tag "vitto", assegnato dal modulo pubblico a chi offre vitto.</summary>
    public const int FoodId = 1;

    /// <summary>Id del tag "alloggio", assegnato dal modulo pubblico a chi offre alloggio.</summary>
    public const int LodgingId = 2;

    /// <summary>Indica se il tag è usato dal modulo pubblico (vitto, alloggio) e quindi non può essere eliminato.</summary>
    public static bool IsProtected(int id) => id is FoodId or LodgingId;

    public int Id { get; set; }

    /// <summary>Nome mostrato all'utente.</summary>
    public required string Name { get; set; }

    /// <summary>Tipologia del tag.</summary>
    public int TagKindId { get; set; }
    public TagKind TagKind { get; set; } = null!;

    public ICollection<Supporter> Supporters { get; set; } = [];
}
