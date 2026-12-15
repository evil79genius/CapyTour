using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace CapyTour.Models;

/// <summary>Pagina di gestione degli utenti: elenco, ruoli disponibili e modulo di creazione.</summary>
public class ManageUsersViewModel
{
    public IReadOnlyList<ManagedUser> Users { get; set; } = [];

    public IReadOnlyList<string> AllRoles { get; set; } = [];

    /// <summary>Id dell'utente corrente, per impedire le operazioni su se stesso.</summary>
    public int CurrentUserId { get; set; }

    /// <summary>Se l'utente corrente può assegnare e rimuovere il ruolo di HerdLeader (solo un HerdLeader).</summary>
    public bool CanManageHerdLeader { get; set; }

    /// <summary>Se la policy di Cloudflare Access viene aggiornata con gli utenti registrati.</summary>
    public bool AccessPolicySyncConfigured { get; set; }

    public CreateUserInput NewUser { get; set; } = new();
}

public record ManagedUser(
    int Id,
    string? Email,
    string? Nickname,
    DateTimeOffset? RegisteredAt,
    string? RegisteredFromIp,
    IReadOnlyList<string> Roles);

public class CreateUserInput
{
    public const int NicknameMaxLength = 100;

    [Required(ErrorMessage = "L'email è obbligatoria.")]
    [EmailAddress(ErrorMessage = "Email non valida.")]
    [StringLength(256, ErrorMessage = "L'email non può superare {1} caratteri.")]
    [Display(Name = "Email")]
    public string? Email { get; set; }

    [StringLength(NicknameMaxLength, ErrorMessage = "Il nickname non può superare {1} caratteri.")]
    [Display(Name = "Nickname")]
    public string? Nickname { get; set; }

    /// <summary>Ruoli da assegnare subito; se vuoto l'utente diventa Rover al primo accesso.</summary>
    public List<string> Roles { get; set; } = [];
}
