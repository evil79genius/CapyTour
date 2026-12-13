using CapyData;
using CapyData.Models;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security.Claims;
using System.Text.Encodings.Web;
using System.Threading.Tasks;

namespace CapyTour.Authentication;

/// <summary>
/// Autentica la richiesta verificando il token JWT che Cloudflare Access memorizza nel cookie
/// <see cref="CloudflareAccessOptions.JwtCookieName"/>: firma (chiavi pubbliche del team), emittente,
/// audience (AUD tag dell'applicazione) e scadenza. L'utente è identificato dall'email contenuta nel token.
/// Il login avviene a monte (Cloudflare Access). Un utente che si presenta senza alcun ruolo
/// (perché sconosciuto o mai assegnato) viene registrato come <see cref="HerdRoleNames.Rover"/>,
/// annotando momento e indirizzo IP di origine.
/// </summary>
public class CloudflareAccessAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    IOptions<CloudflareAccessOptions> cloudflareOptions,
    CloudflareAccessKeyProvider keyProvider,
    UserManager<Capybara> userManager,
    CapyDbContext dbContext) : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "CloudflareAccess";

    /// <summary>Claim con il <see cref="Capybara.Nickname"/> dell'utente, presente solo se valorizzato.</summary>
    public const string NicknameClaimType = "nickname";

    /// <summary>Tentativi in caso di conflitto con richieste concorrenti dello stesso nuovo utente.</summary>
    private const int MaxAttempts = 3;

    /// <summary>Algoritmo con cui Cloudflare Access firma i token.</summary>
    private static readonly string[] ValidAlgorithms = [SecurityAlgorithms.RsaSha256];

    private static readonly JsonWebTokenHandler TokenHandler = new() { MapInboundClaims = false };

    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
#if DEBUG
        // SOLO DEBUG + Development + loopback: impersona l'utente indicato in DevAuth:Email (vedi DevelopmentAuthenticationBypass).
        var devAuth = DevelopmentAuthenticationBypass.GetSettings(
            Context.RequestServices.GetRequiredService<IConfiguration>(),
            Context.RequestServices.GetRequiredService<IHostEnvironment>());
        if (devAuth is not null && DevelopmentAuthenticationBypass.IsAllowed(Context))
        {
            Logger.LogDebug("Bypass di sviluppo: richiesta autenticata come {Email}.", devAuth.Email);
            return await AuthenticateWithRetryAsync(devAuth.Email, devAuth.Roles);
        }
#endif

        var cloudflare = cloudflareOptions.Value;
        if (!cloudflare.IsConfigured)
            return AuthenticateResult.NoResult();

        var token = Request.Cookies[cloudflare.JwtCookieName]?.Trim();
        if (string.IsNullOrEmpty(token))
            return AuthenticateResult.NoResult();

        var validation = await ValidateTokenAsync(token, cloudflare);
        if (!validation.IsValid)
        {
            Logger.LogWarning(validation.Exception, "Token Cloudflare Access non valido da {Ip}.", GetClientIp());
            return AuthenticateResult.Fail("Token Cloudflare Access non valido.");
        }

        // I service token di Cloudflare Access non hanno un'email: non corrispondono a un utente.
        if (validation.SecurityToken is not JsonWebToken jwt
            || !jwt.TryGetPayloadValue<string>("email", out var email)
            || string.IsNullOrWhiteSpace(email))
        {
            Logger.LogWarning("Token Cloudflare Access senza email da {Ip}.", GetClientIp());
            return AuthenticateResult.Fail("Token Cloudflare Access senza email.");
        }

        return await AuthenticateWithRetryAsync(email.Trim(), null);
    }

    /// <param name="roleOverride">Se indicato, ruoli da usare al posto di quelli del database (solo per il bypass di sviluppo).</param>
    private async Task<AuthenticateResult> AuthenticateWithRetryAsync(string email, IReadOnlyList<string>? roleOverride)
    {
        // Le prime richieste di un nuovo utente possono arrivare in parallelo: chi perde la corsa
        // alla registrazione riparte da zero e ritrova l'utente creato dall'altra richiesta.
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var result = await AuthenticateEmailAsync(email, roleOverride);
                if (result is not null)
                    return result;
            }
            catch (DbUpdateException ex) when (attempt < MaxAttempts)
            {
                Logger.LogDebug(ex, "Conflitto nella registrazione di {Email}, nuovo tentativo.", email);
            }

            if (attempt >= MaxAttempts)
            {
                Logger.LogError("Registrazione di {Email} non riuscita dopo {Attempts} tentativi.", email, attempt);
                return AuthenticateResult.Fail("Registrazione dell'utente non riuscita.");
            }

            dbContext.ChangeTracker.Clear();
        }
    }

    /// <summary>
    /// Verifica il token. Se è firmato con una chiave non ancora in cache (rotazione delle chiavi
    /// di Cloudflare) si riscaricano le chiavi e si riprova una volta.
    /// </summary>
    private async Task<TokenValidationResult> ValidateTokenAsync(string token, CloudflareAccessOptions cloudflare)
    {
        var result = await ValidateWithCurrentKeysAsync(token, cloudflare);
        if (result.IsValid || result.Exception is not SecurityTokenSignatureKeyNotFoundException)
            return result;

        keyProvider.RequestRefresh();
        return await ValidateWithCurrentKeysAsync(token, cloudflare);
    }

    private async Task<TokenValidationResult> ValidateWithCurrentKeysAsync(string token, CloudflareAccessOptions cloudflare)
    {
        IList<SecurityKey> keys;
        try
        {
            keys = await keyProvider.GetSigningKeysAsync(Context.RequestAborted);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Logger.LogError(ex, "Impossibile scaricare le chiavi di Cloudflare Access da {Url}.", cloudflare.CertsUrl);
            return new TokenValidationResult { IsValid = false, Exception = ex };
        }

        var parameters = new TokenValidationParameters
        {
            ValidIssuer = cloudflare.Issuer,
            ValidAudiences = cloudflare.Audiences,
            IssuerSigningKeys = keys,
            ValidAlgorithms = ValidAlgorithms,
            RequireSignedTokens = true,
            RequireExpirationTime = true,
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ClockSkew = cloudflare.ClockSkew,
        };

        return await TokenHandler.ValidateTokenAsync(token, parameters);
    }

    /// <returns>Il risultato, oppure <c>null</c> se un conflitto di concorrenza richiede un nuovo tentativo.</returns>
    private async Task<AuthenticateResult?> AuthenticateEmailAsync(string email, IReadOnlyList<string>? roleOverride)
    {
        Capybara? user;
        try
        {
            user = await userManager.FindByEmailAsync(email);
        }
        catch (InvalidOperationException ex)
        {
            // Lo store usa SingleOrDefault: più utenti con la stessa email normalizzata rendono l'associazione ambigua.
            Logger.LogError(ex, "Più utenti associati all'email {Email} ricevuta da Cloudflare Access.", email);
            return AuthenticateResult.Fail("Email associata a più utenti.");
        }

        var now = DateTimeOffset.UtcNow;
        var ip = GetClientIp();

        if (user is null)
        {
            user = new Capybara
            {
                UserName = email,
                Email = email,
                // L'indirizzo è già stato verificato da Cloudflare Access.
                EmailConfirmed = true,
                RegisteredAt = now,
                RegisteredFromIp = ip,
            };

            var created = await userManager.CreateAsync(user);
            if (!created.Succeeded)
            {
                if (IsConflict(created))
                    return null;

                Logger.LogWarning("Impossibile registrare {Email}: {Errors}", email, Describe(created));
                return AuthenticateResult.Fail("Registrazione dell'utente non riuscita.");
            }

            Logger.LogInformation("Nuovo utente {UserId} ({Email}) registrato da {Ip}.", user.Id, email, ip);
        }

        if (await userManager.IsLockedOutAsync(user))
        {
            Logger.LogWarning("Utente {UserId} bloccato: accesso negato.", user.Id);
            return AuthenticateResult.Fail("Utente bloccato.");
        }

        var roles = await userManager.GetRolesAsync(user);
        if (roles.Count == 0)
        {
            // Utente presente ma senza ruoli: lo si registra come Rover, conservando i dati di una registrazione precedente.
            user.RegisteredAt ??= now;
            user.RegisteredFromIp ??= ip;

            var added = await userManager.AddToRoleAsync(user, HerdRoleNames.Rover);
            if (!added.Succeeded)
            {
                if (IsConflict(added))
                    return null;

                Logger.LogWarning("Impossibile assegnare il ruolo {Role} a {UserId}: {Errors}", HerdRoleNames.Rover, user.Id, Describe(added));
                return AuthenticateResult.Fail("Assegnazione del ruolo non riuscita.");
            }

            Logger.LogInformation("Utente {UserId} ({Email}) registrato come {Role} da {Ip}.", user.Id, email, HerdRoleNames.Rover, ip);
            roles = [HerdRoleNames.Rover];
        }

        if (roleOverride is not null)
            roles = [.. roleOverride];

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString(CultureInfo.InvariantCulture)),
            new(ClaimTypes.Email, user.Email ?? email),
            new(ClaimTypes.Name, user.UserName ?? user.Email ?? email),
        };

        if (!string.IsNullOrWhiteSpace(user.Nickname))
            claims.Add(new Claim(NicknameClaimType, user.Nickname));

        foreach (var role in roles)
            claims.Add(new Claim(ClaimTypes.Role, role));

        claims.AddRange(await userManager.GetClaimsAsync(user));

        var identity = new ClaimsIdentity(claims, Scheme.Name, ClaimTypes.Name, ClaimTypes.Role);
        var ticket = new AuthenticationTicket(new ClaimsPrincipal(identity), Scheme.Name);
        return AuthenticateResult.Success(ticket);
    }

    /// <summary>
    /// IP del client: grazie al middleware dei forwarded headers è quello indicato da Cloudflare
    /// (CF-Connecting-IP), non quello della macchina su cui gira il tunnel.
    /// </summary>
    private string? GetClientIp()
    {
        var address = Context.Connection.RemoteIpAddress;
        if (address is null)
            return null;

        return (address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address).ToString();
    }

    private static bool IsConflict(IdentityResult result) =>
        result.Errors.Any(e => e.Code is nameof(IdentityErrorDescriber.DuplicateUserName)
                                      or nameof(IdentityErrorDescriber.DuplicateEmail)
                                      or nameof(IdentityErrorDescriber.ConcurrencyFailure)
                                      or nameof(IdentityErrorDescriber.UserAlreadyInRole));

    private static string Describe(IdentityResult result) =>
        string.Join("; ", result.Errors.Select(e => $"{e.Code}: {e.Description}"));

    /// <summary>Nessun redirect a una pagina di login locale: il login è gestito da Cloudflare Access.</summary>
    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    }
}
