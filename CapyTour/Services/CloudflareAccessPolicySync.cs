using CapyData;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Services;

/// <summary>Sincronizzazione non riuscita: <see cref="Exception.Message"/> è adatto a essere mostrato all'utente.</summary>
public class AccessPolicySyncException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Esito di una sincronizzazione: le email aggiunte e tolte dalla policy.</summary>
public sealed record AccessPolicySyncResult(IReadOnlyList<string> Added, IReadOnlyList<string> Removed)
{
    public bool Changed => Added.Count > 0 || Removed.Count > 0;
}

/// <summary>
/// Allinea le regole "Emails" della policy di Cloudflare Access alle email degli utenti registrati.
/// Le altre regole della policy (domini, gruppi, Everyone, ...) e le sezioni Exclude/Require restano invariate.
/// </summary>
public class CloudflareAccessPolicySync(
    HttpClient httpClient,
    CapyDbContext dbContext,
    IOptions<CloudflareOptions> options,
    ILogger<CloudflareAccessPolicySync> logger)
{
    /// <summary>Serializza le sincronizzazioni: ognuna legge la policy, la modifica e la riscrive.</summary>
    private static readonly SemaphoreSlim SyncLock = new(1, 1);

    /// <summary>Proprietà restituite dall'API ma non accettate in scrittura.</summary>
    private static readonly string[] ReadOnlyProperties = ["id", "uid", "created_at", "updated_at", "app_count", "reusable", "precedence"];

    /// <summary>Vero se sono indicati account, token e policy.</summary>
    public bool IsConfigured =>
        options.Value.IsApiConfigured && !string.IsNullOrWhiteSpace(options.Value.AccessPolicy.PolicyId);

    /// <summary>
    /// Riscrive le regole "Emails" della policy con le email degli utenti presenti nel database.
    /// </summary>
    /// <param name="excludedEmail">
    /// Email da escludere anche se l'utente è ancora nel database: serve a togliere l'accesso prima di eliminarlo.
    /// </param>
    /// <returns>L'esito, o null se la sincronizzazione non è configurata.</returns>
    public async Task<AccessPolicySyncResult?> SyncAsync(string? excludedEmail, CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!IsConfigured)
        {
            logger.LogWarning("Sincronizzazione della policy di Cloudflare Access non configurata: policy non aggiornata.");
            return null;
        }

        await SyncLock.WaitAsync(cancellationToken);
        try
        {
            // Lettura del database dentro il lock, così due sincronizzazioni concorrenti non si sovrascrivono.
            var emails = (await dbContext.Users
                    .AsNoTracking()
                    .Where(u => u.Email != null && u.Email != "")
                    .Select(u => u.Email!)
                    .ToListAsync(cancellationToken))
                .Select(e => e.Trim())
                .Where(e => !string.Equals(e, excludedEmail?.Trim(), StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var policy = await GetPolicyAsync(settings, cancellationToken);
            var include = policy["include"] as JsonArray ?? [];

            var otherRules = include.Where(rule => EmailOf(rule) is null).Select(rule => rule!.DeepClone()).ToList();
            var current = include.Select(EmailOf).OfType<string>().ToHashSet(StringComparer.OrdinalIgnoreCase);
            var desired = emails.ToHashSet(StringComparer.OrdinalIgnoreCase);

            var result = new AccessPolicySyncResult(
                [.. emails.Where(e => !current.Contains(e))],
                [.. current.Where(e => !desired.Contains(e)).Order(StringComparer.OrdinalIgnoreCase)]);
            if (!result.Changed)
                return result;

            var newInclude = new JsonArray([.. otherRules]);
            foreach (var email in emails)
                newInclude.Add(new JsonObject { ["email"] = new JsonObject { ["email"] = email } });

            // Una policy senza regole Include è rifiutata da Cloudflare e comunque non ammetterebbe nessuno.
            if (newInclude.Count == 0)
                throw new AccessPolicySyncException("la policy resterebbe senza regole di inclusione.");

            policy["include"] = newInclude;
            foreach (var property in ReadOnlyProperties)
                policy.Remove(property);

            await PutPolicyAsync(settings, policy, cancellationToken);

            logger.LogInformation("Policy di Cloudflare Access {PolicyId} aggiornata: aggiunte {Added}, rimosse {Removed}.",
                settings.AccessPolicy.PolicyId, result.Added, result.Removed);
            return result;
        }
        finally
        {
            SyncLock.Release();
        }
    }

    /// <summary>Email di una regola di tipo "email", null per gli altri tipi di regola.</summary>
    private static string? EmailOf(JsonNode? rule) =>
        rule is JsonObject obj && obj["email"] is JsonObject email && email["email"] is JsonValue value
            && value.TryGetValue<string>(out var address) && !string.IsNullOrWhiteSpace(address)
            ? address.Trim()
            : null;

    private string PolicyPath(CloudflareOptions settings) =>
        $"accounts/{Uri.EscapeDataString(settings.AccountId!.Trim())}/access/policies/{Uri.EscapeDataString(settings.AccessPolicy.PolicyId!.Trim())}";

    private async Task<JsonObject> GetPolicyAsync(CloudflareOptions settings, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, PolicyPath(settings));
        var body = await SendAsync(settings, request, cancellationToken);
        return body["result"] as JsonObject
            ?? throw new AccessPolicySyncException("risposta di Cloudflare senza la policy.");
    }

    private async Task PutPolicyAsync(CloudflareOptions settings, JsonObject policy, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Put, PolicyPath(settings))
        {
            Content = JsonContent.Create(policy),
        };
        await SendAsync(settings, request, cancellationToken);
    }

    private async Task<JsonObject> SendAsync(CloudflareOptions settings, HttpRequestMessage request, CancellationToken cancellationToken)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiToken!.Trim());

        HttpResponseMessage response;
        try
        {
            response = await httpClient.SendAsync(request, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "API di Cloudflare non raggiungibile.");
            throw new AccessPolicySyncException("API di Cloudflare non raggiungibile.", ex);
        }

        using (response)
        {
            JsonObject? body = null;
            try
            {
                body = await response.Content.ReadFromJsonAsync<JsonObject>(cancellationToken);
            }
            catch (JsonException)
            {
                // Risposta non JSON: si usa solo il codice HTTP.
            }

            if (response.IsSuccessStatusCode && body?["success"] is JsonValue success && success.TryGetValue<bool>(out var ok) && ok)
                return body;

            var errors = (body?["errors"] as JsonArray ?? [])
                .Select(e => $"{e?["code"]} {e?["message"]}")
                .ToList();
            logger.LogWarning("{Method} della policy di Cloudflare Access non riuscita: HTTP {Status} {Errors}",
                request.Method, (int)response.StatusCode, string.Join("; ", errors));

            throw new AccessPolicySyncException(response.StatusCode switch
            {
                HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "token Cloudflare non valido o senza permessi.",
                HttpStatusCode.NotFound => "policy non trovata: verificare AccountId e PolicyId.",
                HttpStatusCode.TooManyRequests => "troppe richieste a Cloudflare, riprova più tardi.",
                _ => errors.Count > 0 ? string.Join("; ", errors) : $"errore HTTP {(int)response.StatusCode}.",
            });
        }
    }
}
