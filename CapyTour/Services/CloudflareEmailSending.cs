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
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Services;

/// <summary>Configurazione dell'invio delle email tramite Cloudflare Email Sending (API REST).</summary>
public class CloudflareEmailSendingOptions
{
    public const string SectionName = "CloudflareEmailSending";

    public string BaseUrl { get; set; } = "https://api.cloudflare.com/client/v4/";

    /// <summary>Identificativo dell'account Cloudflare.</summary>
    public string? AccountId { get; set; }

    /// <summary>Token API con il permesso "Email Sending Write".</summary>
    public string? ApiToken { get; set; }

    /// <summary>Indirizzo del mittente: il dominio deve essere configurato in Email Sending.</summary>
    public string? FromAddress { get; set; }

    public string? FromName { get; set; }

    /// <summary>Indirizzo per le risposte (facoltativo), ad esempio quello gestito dall'Email Worker.</summary>
    public string? ReplyTo { get; set; }

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(AccountId) && !string.IsNullOrWhiteSpace(ApiToken) && !string.IsNullOrWhiteSpace(FromAddress);
}

/// <summary>Invio non riuscito: <see cref="Exception.Message"/> è adatto a essere mostrato all'utente.</summary>
public class EmailSendingException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Allegato di un'email da inviare.</summary>
public sealed record OutgoingAttachment(string FileName, string ContentType, byte[] Content);

/// <summary>Invia un'email a un singolo destinatario tramite l'API REST di Cloudflare Email Sending.</summary>
public partial class CloudflareEmailSender(
    HttpClient httpClient,
    IOptions<CloudflareEmailSendingOptions> options,
    ILogger<CloudflareEmailSender> logger)
{
    public bool IsConfigured => options.Value.IsConfigured;

    public string FromAddress => options.Value.FromAddress ?? "";

    public string? FromName => string.IsNullOrWhiteSpace(options.Value.FromName) ? null : options.Value.FromName;

    /// <summary>
    /// Dimensione massima del messaggio accettata da Cloudflare, allegati compresi (che viaggiano in base64,
    /// circa un terzo più grandi).
    /// </summary>
    public const long MaxMessageSize = 25L * 1024 * 1024;

    /// <param name="attachments">Allegati (facoltativi).</param>
    /// <param name="inReplyTo">
    /// Message-ID del messaggio a cui si risponde (facoltativo): diventa le intestazioni In-Reply-To e References,
    /// così il client del destinatario raggruppa la risposta con la conversazione.
    /// </param>
    /// <returns>Il Message-ID restituito da Cloudflare, se presente.</returns>
    public async Task<string?> SendAsync(string toAddress, string? toName, string subject, string html, CancellationToken cancellationToken,
        IReadOnlyList<OutgoingAttachment>? attachments = null, string? inReplyTo = null)
    {
        var settings = options.Value;
        if (!settings.IsConfigured)
            throw new EmailSendingException("L'invio delle email non è configurato.");

        var request = new SendRequest
        {
            From = new Address(settings.FromAddress!, FromName),
            To = [new Address(toAddress, string.IsNullOrWhiteSpace(toName) ? null : toName)],
            Subject = subject,
            Html = html,
            Text = HtmlToText(html),
            ReplyTo = string.IsNullOrWhiteSpace(settings.ReplyTo) ? null : settings.ReplyTo,
            Attachments = attachments is { Count: > 0 }
                ? attachments.Select(a => new Attachment(Convert.ToBase64String(a.Content), a.FileName, a.ContentType, "attachment")).ToArray()
                : null,
            Headers = FormatMessageId(inReplyTo) is { } reference
                ? new Dictionary<string, string> { ["In-Reply-To"] = reference, ["References"] = reference }
                : null,
        };

        using var message = new HttpRequestMessage(HttpMethod.Post,
            $"accounts/{Uri.EscapeDataString(settings.AccountId!)}/email/sending/send")
        {
            Content = JsonContent.Create(request, options: JsonOptions),
        };
        message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", settings.ApiToken);

        HttpResponseMessage response;
        try
        {
            response = await httpClient.SendAsync(message, cancellationToken);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(ex, "Cloudflare Email Sending non raggiungibile.");
            throw new EmailSendingException("Servizio di invio non raggiungibile.", ex);
        }

        using (response)
        {
            ApiResponse? body = null;
            try
            {
                body = await response.Content.ReadFromJsonAsync<ApiResponse>(JsonOptions, cancellationToken);
            }
            catch (JsonException)
            {
                // Risposta non JSON: si usa solo il codice HTTP.
            }

            if (response.IsSuccessStatusCode && body?.Success == true)
                return body.Result?.MessageId;

            var errors = body?.Errors?.Select(e => $"{e.Code} {e.Message}").ToList() ?? [];
            logger.LogWarning("Invio a {To} non riuscito: HTTP {Status} {Errors}", toAddress, (int)response.StatusCode, string.Join("; ", errors));
            throw new EmailSendingException(Describe(response.StatusCode, body?.Errors?.FirstOrDefault()?.Message));
        }
    }

    /// <summary>Message-ID tra parentesi angolari, come vuole l'intestazione; null se mancante o non utilizzabile.</summary>
    private static string? FormatMessageId(string? messageId)
    {
        var id = messageId?.Trim().TrimStart('<').TrimEnd('>').Trim();
        if (string.IsNullOrEmpty(id) || id.Length > 900 || id.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '<' or '>'))
            return null;
        return $"<{id}>";
    }

    private static string Describe(HttpStatusCode status, string? error) => error switch
    {
        "email.sending.error.recipient_suppressed" => "destinatario soppresso (rimbalzi o segnalazioni precedenti).",
        "email.sending.error.sender_not_configured" => "mittente non configurato in Cloudflare.",
        "email.sending.error.recipient_plan_restricted" => "destinatario non verificato (limite del piano Cloudflare).",
        "email.sending.error.throttled" => "troppi invii, riprova più tardi.",
        "email.sending.error.email.invalid" => "indirizzo o messaggio non valido.",
        "email.sending.error.email.too_big" => "messaggio troppo grande (allegati compresi).",
        _ when status is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => "token Cloudflare non valido o senza permessi.",
        _ when status == HttpStatusCode.TooManyRequests => "troppi invii, riprova più tardi.",
        null => $"errore HTTP {(int)status}.",
        _ => error,
    };

    /// <summary>Versione testuale essenziale del corpo HTML, per i client che non mostrano l'HTML.</summary>
    internal static string HtmlToText(string html)
    {
        var text = BlockEnd().Replace(html, "\n");
        text = Tag().Replace(text, "");
        text = WebUtility.HtmlDecode(text);
        text = BlankLines().Replace(text, "\n\n");
        return text.Trim();
    }

    [GeneratedRegex(@"<\s*(br\s*/?|/p|/div|/li|/h[1-6]|/tr)\s*>", RegexOptions.IgnoreCase)]
    private static partial Regex BlockEnd();

    [GeneratedRegex(@"<[^>]*>")]
    private static partial Regex Tag();

    [GeneratedRegex(@"\n\s*\n(\s*\n)+")]
    private static partial Regex BlankLines();

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private sealed record Address(
        [property: JsonPropertyName("address")] string Value,
        [property: JsonPropertyName("name")] string? Name);

    private sealed class SendRequest
    {
        [JsonPropertyName("from")] public required Address From { get; init; }
        [JsonPropertyName("to")] public required Address[] To { get; init; }
        [JsonPropertyName("subject")] public required string Subject { get; init; }
        [JsonPropertyName("html")] public required string Html { get; init; }
        [JsonPropertyName("text")] public string? Text { get; init; }
        [JsonPropertyName("reply_to")] public string? ReplyTo { get; init; }
        [JsonPropertyName("attachments")] public Attachment[]? Attachments { get; init; }
        [JsonPropertyName("headers")] public Dictionary<string, string>? Headers { get; init; }
    }

    private sealed record Attachment(
        [property: JsonPropertyName("content")] string Content,
        [property: JsonPropertyName("filename")] string FileName,
        [property: JsonPropertyName("type")] string Type,
        [property: JsonPropertyName("disposition")] string Disposition);

    private sealed class ApiResponse
    {
        [JsonPropertyName("success")] public bool Success { get; set; }
        [JsonPropertyName("errors")] public ApiError[]? Errors { get; set; }
        [JsonPropertyName("result")] public ApiResult? Result { get; set; }
    }

    private sealed class ApiError
    {
        [JsonPropertyName("code")] public int Code { get; set; }
        [JsonPropertyName("message")] public string? Message { get; set; }
    }

    private sealed class ApiResult
    {
        [JsonPropertyName("message_id")] public string? MessageId { get; set; }
    }
}
