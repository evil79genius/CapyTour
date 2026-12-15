using CapyData;
using CapyData.Models;
using CapyTour.Models;
using CapyTour.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Controllers;

/// <summary>
/// Gestione degli utenti, riservata a <see cref="HerdRoleNames.HerdLeader"/> e <see cref="HerdRoleNames.Matriarch"/>:
/// creazione e rimozione degli utenti, assegnazione e rimozione dei ruoli. L'utente corrente non può togliersi
/// il ruolo di HerdLeader né eliminare se stesso, per non perdere l'accesso a questa pagina.
/// Solo un HerdLeader può assegnare o rimuovere il ruolo di HerdLeader, a sé o a chiunque altro,
/// ed eliminare un utente HerdLeader. Una Matriarch che non è HerdLeader non può togliersi il ruolo di Matriarch.
/// </summary>
/// <remarks>
/// Il login avviene tramite Cloudflare Access: creare un utente significa solo predisporne l'email
/// e i ruoli. Un utente rimosso, o rimasto senza ruoli, se Cloudflare Access lo lascia ancora passare
/// viene registrato di nuovo come <see cref="HerdRoleNames.Rover"/> al primo accesso.
/// Per questo creazione e rimozione aggiornano anche la policy di Cloudflare Access
/// (<see cref="CloudflareAccessPolicySync"/>), le cui regole "Emails" riflettono gli utenti registrati.
/// </remarks>
[Authorize(Roles = HerdRoleNames.Matriarch + "," + HerdRoleNames.HerdLeader)]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public class ManageUsersController(
    CapyDbContext dbContext,
    UserManager<Capybara> userManager,
    CloudflareAccessPolicySync accessPolicy,
    ILogger<ManageUsersController> logger) : Controller
{
    /// <summary>Chiave TempData del messaggio di esito, mostrato dopo il redirect.</summary>
    public const string MessageKey = "ManageUsersMessage";

    /// <summary>Chiave TempData che indica se il messaggio è un errore.</summary>
    public const string MessageIsErrorKey = "ManageUsersMessageIsError";

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var model = await BuildModelAsync(new CreateUserInput(), cancellationToken);
        ViewData["Message"] = TempData[MessageKey];
        ViewData["MessageIsError"] = TempData[MessageIsErrorKey] as bool? ?? false;
        return View(model);
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Create([Bind(Prefix = nameof(ManageUsersViewModel.NewUser))] CreateUserInput input, CancellationToken cancellationToken)
    {
        input.Email = input.Email?.Trim();
        input.Nickname = string.IsNullOrWhiteSpace(input.Nickname) ? null : input.Nickname.Trim();
        var roles = input.Roles.Distinct(StringComparer.Ordinal).ToList();

        var unknown = roles.Where(r => !HerdRoleNames.All.Contains(r, StringComparer.Ordinal)).ToList();
        if (unknown.Count > 0)
            ModelState.AddModelError($"{nameof(ManageUsersViewModel.NewUser)}.{nameof(CreateUserInput.Roles)}", $"Ruoli sconosciuti: {string.Join(", ", unknown)}.");

        if (roles.Contains(HerdRoleNames.HerdLeader, StringComparer.Ordinal) && !CanManageHerdLeader)
            ModelState.AddModelError($"{nameof(ManageUsersViewModel.NewUser)}.{nameof(CreateUserInput.Roles)}", HerdLeaderOnlyMessage);

        if (ModelState.IsValid && await userManager.FindByEmailAsync(input.Email!) is not null)
            ModelState.AddModelError($"{nameof(ManageUsersViewModel.NewUser)}.{nameof(CreateUserInput.Email)}", $"Esiste già un utente con email {input.Email}.");

        if (!ModelState.IsValid)
            return View(nameof(Index), await BuildModelAsync(input, cancellationToken));

        var user = new Capybara
        {
            // Come per la registrazione automatica: lo username è l'email ricevuta da Cloudflare Access.
            UserName = input.Email,
            Email = input.Email,
            Nickname = input.Nickname,
        };

        var created = await userManager.CreateAsync(user);
        if (!created.Succeeded)
        {
            foreach (var error in created.Errors)
                ModelState.AddModelError(string.Empty, error.Description);
            return View(nameof(Index), await BuildModelAsync(input, cancellationToken));
        }

        logger.LogInformation("Utente {UserId} ({Email}) creato da {CurrentUserId} con ruoli {Roles}.",
            user.Id, user.Email, userManager.GetUserId(User), roles);

        var problems = new List<string>();
        if (roles.Count > 0)
        {
            var added = await userManager.AddToRolesAsync(user, roles);
            if (!added.Succeeded)
            {
                logger.LogWarning("Utente {UserId} creato ma ruoli non assegnati: {Errors}", user.Id, Describe(added));
                problems.Add($"assegnazione dei ruoli non riuscita: {Describe(added)}");
            }
        }

        // Prima l'utente nel database, poi l'accesso: se la policy non si aggiorna l'utente esiste ma non entra.
        var (policyNote, policyFailed) = await SyncAccessPolicyAsync(null, cancellationToken);
        if (policyFailed)
            problems.Add(policyNote!);

        return problems.Count > 0
            ? RedirectWithMessage($"Utente {user.Email} creato, ma {string.Join("; ", problems)}", isError: true)
            : RedirectWithMessage($"Utente {user.Email} creato.{policyNote}");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        if (IsCurrentUser(id))
            return RedirectWithMessage("Non puoi eliminare il tuo stesso utente.", isError: true);

        var user = await userManager.FindByIdAsync(id.ToString(CultureInfo.InvariantCulture));
        if (user is null)
            return RedirectWithMessage("Utente non trovato.", isError: true);

        // Eliminare un HerdLeader equivale a togliergli il ruolo: consentito solo a un HerdLeader.
        if (!CanManageHerdLeader && await userManager.IsInRoleAsync(user, HerdRoleNames.HerdLeader))
            return RedirectWithMessage($"Solo un {HerdRoleNames.HerdLeader} può eliminare un utente {HerdRoleNames.HerdLeader}.", isError: true);

        // Prima si toglie l'accesso, poi l'utente: se la policy non si aggiorna l'utente non viene eliminato,
        // altrimenti potrebbe ancora entrare e verrebbe registrato di nuovo come Rover.
        var (policyNote, policyFailed) = await SyncAccessPolicyAsync(user.Email, cancellationToken);
        if (policyFailed)
            return RedirectWithMessage($"Utente {user.Email} non eliminato: {policyNote}", isError: true);

        var deleted = await userManager.DeleteAsync(user);
        if (!deleted.Succeeded)
        {
            // L'utente resta: gli si restituisce l'accesso appena tolto.
            var (restoreNote, restoreFailed) = await SyncAccessPolicyAsync(null, CancellationToken.None);
            return RedirectWithMessage($"Eliminazione di {user.Email} non riuscita: {Describe(deleted)}"
                + (restoreFailed ? $" Inoltre il ripristino dell'accesso non è riuscito: {restoreNote}" : ""), isError: true);
        }

        logger.LogInformation("Utente {UserId} ({Email}) eliminato da {CurrentUserId}.", user.Id, user.Email, userManager.GetUserId(User));
        return RedirectWithMessage($"Utente {user.Email} eliminato.{policyNote}");
    }

    /// <summary>Riallinea la policy di Cloudflare Access agli utenti registrati, ad esempio dopo un errore.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SyncAccessPolicy(CancellationToken cancellationToken)
    {
        if (!accessPolicy.IsConfigured)
            return RedirectWithMessage("Sincronizzazione della policy di Cloudflare Access non configurata.", isError: true);

        try
        {
            var result = await accessPolicy.SyncAsync(null, cancellationToken);
            return RedirectWithMessage(result is { Changed: true }
                ? $"Policy di Cloudflare Access aggiornata. Aggiunte: {ListOrNone(result.Added)}. Rimosse: {ListOrNone(result.Removed)}."
                : "Policy di Cloudflare Access già allineata agli utenti registrati.");
        }
        catch (AccessPolicySyncException ex)
        {
            return RedirectWithMessage($"Aggiornamento della policy di Cloudflare Access non riuscito: {ex.Message}", isError: true);
        }
    }

    /// <summary>Imposta il nickname dell'utente; un valore vuoto lo cancella.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetNickname(int id, string? nickname)
    {
        nickname = string.IsNullOrWhiteSpace(nickname) ? null : nickname.Trim();
        if (nickname?.Length > CreateUserInput.NicknameMaxLength)
            return RedirectWithMessage($"Il nickname non può superare {CreateUserInput.NicknameMaxLength} caratteri.", isError: true);

        var user = await userManager.FindByIdAsync(id.ToString(CultureInfo.InvariantCulture));
        if (user is null)
            return RedirectWithMessage("Utente non trovato.", isError: true);

        if (user.Nickname == nickname)
            return RedirectWithMessage($"Nickname di {user.Email} invariato.");

        var previous = user.Nickname;
        user.Nickname = nickname;
        var updated = await userManager.UpdateAsync(user);
        if (!updated.Succeeded)
            return RedirectWithMessage($"Modifica del nickname di {user.Email} non riuscita: {Describe(updated)}", isError: true);

        logger.LogInformation("Nickname di {UserId} cambiato da {Previous} a {Nickname} da {CurrentUserId}.",
            user.Id, previous, nickname, userManager.GetUserId(User));
        return RedirectWithMessage(nickname is null
            ? $"Nickname di {user.Email} rimosso."
            : $"Nickname di {user.Email} impostato a {nickname}.");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddRole(int id, string role)
    {
        if (!HerdRoleNames.All.Contains(role, StringComparer.Ordinal))
            return RedirectWithMessage("Ruolo sconosciuto.", isError: true);

        if (role == HerdRoleNames.HerdLeader && !CanManageHerdLeader)
            return RedirectWithMessage(HerdLeaderOnlyMessage, isError: true);

        var user = await userManager.FindByIdAsync(id.ToString(CultureInfo.InvariantCulture));
        if (user is null)
            return RedirectWithMessage("Utente non trovato.", isError: true);

        if (await userManager.IsInRoleAsync(user, role))
            return RedirectWithMessage($"{user.Email} ha già il ruolo {role}.");

        var added = await userManager.AddToRoleAsync(user, role);
        if (!added.Succeeded)
            return RedirectWithMessage($"Assegnazione del ruolo {role} a {user.Email} non riuscita: {Describe(added)}", isError: true);

        logger.LogInformation("Ruolo {Role} assegnato a {UserId} da {CurrentUserId}.", role, user.Id, userManager.GetUserId(User));
        return RedirectWithMessage($"Ruolo {role} assegnato a {user.Email}.");
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RemoveRole(int id, string role)
    {
        if (role == HerdRoleNames.HerdLeader && !CanManageHerdLeader)
            return RedirectWithMessage(HerdLeaderOnlyMessage, isError: true);

        if (role == HerdRoleNames.HerdLeader && IsCurrentUser(id))
            return RedirectWithMessage($"Non puoi rimuovere a te stesso il ruolo {HerdRoleNames.HerdLeader}.", isError: true);

        // Una Matriarch che non è HerdLeader perderebbe l'accesso a questa pagina.
        if (role == HerdRoleNames.Matriarch && !CanManageHerdLeader && IsCurrentUser(id))
            return RedirectWithMessage($"Non puoi rimuovere a te stesso il ruolo {HerdRoleNames.Matriarch}.", isError: true);

        var user = await userManager.FindByIdAsync(id.ToString(CultureInfo.InvariantCulture));
        if (user is null)
            return RedirectWithMessage("Utente non trovato.", isError: true);

        if (!await userManager.IsInRoleAsync(user, role))
            return RedirectWithMessage($"{user.Email} non ha il ruolo {role}.");

        var removed = await userManager.RemoveFromRoleAsync(user, role);
        if (!removed.Succeeded)
            return RedirectWithMessage($"Rimozione del ruolo {role} da {user.Email} non riuscita: {Describe(removed)}", isError: true);

        logger.LogInformation("Ruolo {Role} rimosso da {UserId} da {CurrentUserId}.", role, user.Id, userManager.GetUserId(User));
        return RedirectWithMessage($"Ruolo {role} rimosso da {user.Email}.");
    }

    /// <summary>
    /// Aggiorna la policy di Cloudflare Access; restituisce una nota da accodare al messaggio di esito
    /// (o da mostrare come errore) e se l'aggiornamento è fallito.
    /// </summary>
    private async Task<(string? Note, bool Failed)> SyncAccessPolicyAsync(string? excludedEmail, CancellationToken cancellationToken)
    {
        if (!accessPolicy.IsConfigured)
            return (" Policy di Cloudflare Access non aggiornata: sincronizzazione non configurata.", false);

        try
        {
            await accessPolicy.SyncAsync(excludedEmail, cancellationToken);
            return (null, false);
        }
        catch (AccessPolicySyncException ex)
        {
            return ($"aggiornamento della policy di Cloudflare Access non riuscito: {ex.Message}", true);
        }
    }

    private static string ListOrNone(IReadOnlyList<string> emails) => emails.Count == 0 ? "nessuna" : string.Join(", ", emails);

    private async Task<ManageUsersViewModel> BuildModelAsync(CreateUserInput newUser, CancellationToken cancellationToken)
    {
        var users = await dbContext.Users
            .AsNoTracking()
            .OrderBy(u => u.Email)
            .Select(u => new
            {
                u.Id,
                u.Email,
                u.Nickname,
                u.RegisteredAt,
                u.RegisteredFromIp,
                Roles = dbContext.UserRoles
                    .Where(ur => ur.UserId == u.Id)
                    .Join(dbContext.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => r.Name!)
                    .ToList(),
            })
            .ToListAsync(cancellationToken);

        return new ManageUsersViewModel
        {
            Users = users
                .Select(u => new ManagedUser(u.Id, u.Email, u.Nickname, u.RegisteredAt, u.RegisteredFromIp,
                    [.. u.Roles.OrderBy(r => IndexOfRole(r))]))
                .ToList(),
            AllRoles = HerdRoleNames.All,
            CurrentUserId = CurrentUserId() ?? 0,
            CanManageHerdLeader = CanManageHerdLeader,
            AccessPolicySyncConfigured = accessPolicy.IsConfigured,
            NewUser = newUser,
        };
    }

    private static int IndexOfRole(string role)
    {
        var index = HerdRoleNames.All.ToList().IndexOf(role);
        return index < 0 ? int.MaxValue : index;
    }

    private const string HerdLeaderOnlyMessage = $"Solo un {HerdRoleNames.HerdLeader} può assegnare o rimuovere il ruolo {HerdRoleNames.HerdLeader}.";

    /// <summary>Se l'utente corrente può assegnare e rimuovere il ruolo di HerdLeader.</summary>
    private bool CanManageHerdLeader => User.IsInRole(HerdRoleNames.HerdLeader);

    private int? CurrentUserId() =>
        int.TryParse(userManager.GetUserId(User), NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) ? id : null;

    /// <summary>Se l'utente corrente non è identificabile lo si considera coinvolto, per prudenza.</summary>
    private bool IsCurrentUser(int id) => CurrentUserId() is not { } current || current == id;

    private RedirectToActionResult RedirectWithMessage(string message, bool isError = false)
    {
        TempData[MessageKey] = message;
        TempData[MessageIsErrorKey] = isError;
        return RedirectToAction(nameof(Index));
    }

    private static string Describe(IdentityResult result) =>
        string.Join("; ", result.Errors.Select(e => e.Description));
}
