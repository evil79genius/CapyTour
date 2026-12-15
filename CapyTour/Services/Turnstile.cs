using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Services;

/// <summary>Configurazione del captcha Cloudflare Turnstile.</summary>
public class TurnstileOptions
{
    public const string SectionName = "Turnstile";

    /// <summary>Nome del campo che il widget aggiunge al form con il token da verificare.</summary>
    public const string ResponseFieldName = "cf-turnstile-response";

    public string VerifyUrl { get; set; } = "https://challenges.cloudflare.com/turnstile/v0/siteverify";

    /// <summary>Chiave pubblica del widget (Site Key), inserita nella pagina.</summary>
    public string? SiteKey { get; set; }

    /// <summary>Chiave segreta (Secret Key), usata solo dal server per verificare il token.</summary>
    public string? SecretKey { get; set; }

    /// <summary>
    /// Nomi host ammessi per il token (facoltativo): se indicati, un token generato su un altro dominio è rifiutato.
    /// </summary>
    public string[] AllowedHostnames { get; set; } = [];

    public bool IsConfigured => !string.IsNullOrWhiteSpace(SiteKey) && !string.IsNullOrWhiteSpace(SecretKey);
}

/// <summary>Esito della verifica di un token Turnstile.</summary>
public enum TurnstileResult
{
    Valid,

    /// <summary>Token mancante, scaduto, già usato o non valido: l'utente deve ripetere la verifica.</summary>
    Invalid,

    /// <summary>Il servizio di verifica di Cloudflare non è raggiungibile.</summary>
    Unavailable,
}

/// <summary>Verifica lato server dei token del captcha Cloudflare Turnstile (API Siteverify).</summary>
public class TurnstileVerifier(
    HttpClient httpClient,
    IOptions<TurnstileOptions> options,
    ILogger<TurnstileVerifier> logger)
{
    public bool IsConfigured => options.Value.IsConfigured;

    public string? SiteKey => options.Value.SiteKey;

    /// <param name="token">Valore del campo <see cref="TurnstileOptions.ResponseFieldName"/>.</param>
    /// <param name="expectedAction">Azione indicata nel widget (data-action): un token di un altro form è rifiutato.</param>
    /// <param name="remoteIp">IP del visitatore (facoltativo), come ulteriore controllo.</param>
    public async Task<TurnstileResult> VerifyAsync(string? token, string expectedAction, string? remoteIp, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.IsConfigured)
            throw new InvalidOperationException("Turnstile non è configurato.");

        // I token Turnstile sono lunghi al massimo 2048 caratteri.
        if (string.IsNullOrWhiteSpace(token) || token.Length > 2048)
            return TurnstileResult.Invalid;

        var form = new Dictionary<string, string>
        {
            ["secret"] = settings.SecretKey!,
            ["response"] = token,
        };
        if (!string.IsNullOrEmpty(remoteIp))
            form["remoteip"] = remoteIp;

        SiteverifyResponse? body;
        try
        {
            using var response = await httpClient.PostAsync(settings.VerifyUrl, new FormUrlEncodedContent(form), cancellationToken);
            body = await response.Content.ReadFromJsonAsync<SiteverifyResponse>(cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Verifica Turnstile non riuscita: servizio non raggiungibile.");
            return TurnstileResult.Unavailable;
        }

        if (body is null)
            return TurnstileResult.Unavailable;

        if (!body.Success)
        {
            var errors = body.ErrorCodes ?? [];
            // Errori di configurazione (chiave segreta errata o mancante): non dipendono dal visitatore.
            if (Array.Exists(errors, e => e is "missing-input-secret" or "invalid-input-secret" or "internal-error"))
            {
                logger.LogError("Verifica Turnstile non riuscita: {Errors}", string.Join(", ", errors));
                return TurnstileResult.Unavailable;
            }

            logger.LogInformation("Token Turnstile rifiutato: {Errors}", string.Join(", ", errors));
            return TurnstileResult.Invalid;
        }

        // Le chiavi di test di Cloudflare restituiscono un'azione vuota: si controlla solo se presente.
        if (!string.IsNullOrEmpty(body.Action) && !string.Equals(body.Action, expectedAction, StringComparison.Ordinal))
        {
            logger.LogWarning("Token Turnstile con azione inattesa: {Action} invece di {Expected}.", body.Action, expectedAction);
            return TurnstileResult.Invalid;
        }

        if (settings.AllowedHostnames.Length > 0
            && !Array.Exists(settings.AllowedHostnames, h => string.Equals(h, body.Hostname, StringComparison.OrdinalIgnoreCase)))
        {
            logger.LogWarning("Token Turnstile generato su un host non ammesso: {Hostname}.", body.Hostname);
            return TurnstileResult.Invalid;
        }

        return TurnstileResult.Valid;
    }

    private sealed class SiteverifyResponse
    {
        [JsonPropertyName("success")] public bool Success { get; set; }
        [JsonPropertyName("error-codes")] public string[]? ErrorCodes { get; set; }
        [JsonPropertyName("hostname")] public string? Hostname { get; set; }
        [JsonPropertyName("action")] public string? Action { get; set; }
    }
}
