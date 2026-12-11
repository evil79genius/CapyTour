using System.Collections.Generic;

namespace CapyData.Models;

/// <summary>
/// Etichetta associabile ai supporter. Alcune sono predefinite (vitto, alloggio, regioni italiane),
/// altre potranno essere definite liberamente.
/// </summary>
public class Tag
{
    public int Id { get; set; }

    /// <summary>Nome mostrato all'utente.</summary>
    public required string Name { get; set; }

    /// <summary>
    /// Codice stabile dei tag predefiniti (es. "food", "IT-25"), usato dall'applicazione per riconoscerli.
    /// Null per i tag definiti liberamente.
    /// </summary>
    public string? Code { get; set; }

    public TagKind Kind { get; set; }

    public ICollection<Supporter> Supporters { get; set; } = [];
}

public enum TagKind
{
    /// <summary>Forma di supporto offerta (vitto, alloggio).</summary>
    Offer = 1,

    /// <summary>Regione italiana, assegnata automaticamente in base all'indirizzo.</summary>
    Region = 2,

    /// <summary>Tag definito liberamente.</summary>
    Custom = 3,
}
