using System.Collections.Generic;

namespace CapyData.Models;

/// <summary>
/// Ruoli predefiniti del branco, creati all'avvio dell'applicazione.
/// Usare queste costanti negli attributi, es. <c>[Authorize(Roles = HerdRoleNames.HerdLeader)]</c>.
/// </summary>
public static class HerdRoleNames
{
    public const string HerdLeader = "HerdLeader";
    public const string Matriarch = "Matriarch";
    public const string ChillGrazer = "ChillGrazer";

    /// <summary>Ruolo di base: utenti autenticati non riconosciuti o appena registrati.</summary>
    public const string Rover = "Rover";

    public static IReadOnlyList<string> All { get; } = [HerdLeader, Matriarch, ChillGrazer, Rover];
}
