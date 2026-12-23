using System.Collections.Generic;

namespace CapyData.Models;

/// <summary>
/// Tipologia di tag (es. le forme di supporto offerte). I tag sono presentati raggruppati per tipologia.
/// </summary>
public class TagKind
{
    /// <summary>Id della tipologia "Offre", inserita dalle migrazioni (la descrizione è modificabile).</summary>
    public const int OfferId = 1;

    /// <summary>Id della tipologia "Altri", inserita dalle migrazioni (la descrizione è modificabile).</summary>
    public const int OtherId = 2;

    public int Id { get; set; }

    /// <summary>Nome della tipologia mostrato all'utente.</summary>
    public required string Description { get; set; }

    /// <summary>
    /// Indica se, assegnando i tag a un sostenitore, se ne possono creare di nuovi di questa tipologia digitandone il nome;
    /// altrimenti la scelta è ristretta ai tag già presenti.
    /// </summary>
    public bool FreeAdd { get; set; }

    /// <summary>Posizione della tipologia nell'ordine in cui le tipologie sono presentate (crescente).</summary>
    public int Order { get; set; }

    public ICollection<Tag> Tags { get; set; } = [];
}
