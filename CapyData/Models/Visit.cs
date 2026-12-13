using System;

namespace CapyData.Models;

/// <summary>
/// Visita programmata a un supporter: al più una per giorno, con l'ora facoltativa.
/// Gestita solo dal branco (HerdLeader/Matriarch).
/// </summary>
public class Visit
{
    public int Id { get; set; }

    public int SupporterId { get; set; }
    public Supporter? Supporter { get; set; }

    /// <summary>Giorno della visita: una volta inserita non si modifica (si rimuove la visita e se ne aggiunge un'altra).</summary>
    public DateOnly Date { get; set; }

    /// <summary>Ora prevista, se nota.</summary>
    public TimeOnly? Time { get; set; }
}
