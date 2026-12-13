using System;

namespace CapyData.Models;

/// <summary>
/// Modello di email (oggetto e testo HTML), identificato da una descrizione.
/// Il salvataggio sovrascrive il modello: non se ne conservano le versioni precedenti.
/// </summary>
public class EmailTemplate
{
    public int Id { get; set; }

    /// <summary>Descrizione con cui il modello viene riconosciuto nell'elenco; unica.</summary>
    public required string Description { get; set; }

    public required string Subject { get; set; }

    /// <summary>Testo HTML prodotto dall'editor.</summary>
    public required string Body { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
