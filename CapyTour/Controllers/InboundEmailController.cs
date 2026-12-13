using CapyTour.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Controllers;

/// <summary>
/// Riceve le email inoltrate dall'Email Worker di Cloudflare (cartella EmailWorker della soluzione).
/// Non passa da Cloudflare Access: il percorso va escluso con una policy Bypass, e la richiesta
/// è autenticata dal segreto condiviso <see cref="InboundEmailOptions.Secret"/>.
/// </summary>
[AllowAnonymous]
[ApiController]
[Route("InboundEmail")]
public class InboundEmailController(
    InboundEmailService inboundEmailService,
    IOptions<InboundEmailOptions> options,
    ILogger<InboundEmailController> logger) : ControllerBase
{
    /// <summary>Email Routing accetta messaggi fino a 25 MiB: si lascia un margine.</summary>
    private const long MaxMessageSize = 30L * 1024 * 1024;

    public const string EnvelopeFromHeader = "X-Envelope-From";
    public const string EnvelopeToHeader = "X-Envelope-To";

    /// <summary>
    /// Corpo della richiesta: il messaggio originale (message/rfc822). Intestazioni: Authorization: Bearer &lt;segreto&gt;,
    /// e facoltativamente X-Envelope-From / X-Envelope-To con mittente e destinatario della busta SMTP.
    /// </summary>
    /// <returns>200 se archiviata (o già presente), 401 se il segreto è errato, 400 se il messaggio non è leggibile.</returns>
    [HttpPost("Receive")]
    [Consumes("message/rfc822", "application/octet-stream")]
    [RequestSizeLimit(MaxMessageSize)]
    public async Task<IActionResult> Receive(CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!settings.IsConfigured)
        {
            logger.LogWarning("Email ricevuta ma {Section}:{Key} non è configurato: ricezione disattivata.",
                InboundEmailOptions.SectionName, nameof(InboundEmailOptions.Secret));
            return StatusCode(StatusCodes.Status503ServiceUnavailable);
        }
        if (!IsAuthorized(settings.Secret!))
        {
            logger.LogWarning("Email ricevuta con un segreto non valido da {RemoteIp}.", HttpContext.Connection.RemoteIpAddress);
            return Unauthorized();
        }

        // Il messaggio viene letto per intero prima dell'analisi: la dimensione è già limitata.
        using var mime = new MemoryStream();
        await Request.Body.CopyToAsync(mime, cancellationToken);
        if (mime.Length == 0)
            return BadRequest("Messaggio vuoto.");
        mime.Position = 0;

        try
        {
            var (result, emailId) = await inboundEmailService.StoreAsync(
                mime,
                Request.Headers[EnvelopeFromHeader].ToString(),
                Request.Headers[EnvelopeToHeader].ToString(),
                cancellationToken);
            return Ok(new { result = result.ToString(), id = emailId });
        }
        catch (FormatException ex)
        {
            logger.LogWarning(ex, "Email ricevuta non leggibile come messaggio MIME.");
            return BadRequest("Messaggio MIME non valido.");
        }
    }

    private bool IsAuthorized(string secret)
    {
        const string prefix = "Bearer ";
        var authorization = Request.Headers.Authorization.ToString();
        if (!authorization.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return false;

        // Confronto a tempo costante sugli hash, che hanno sempre la stessa lunghezza.
        var expected = SHA256.HashData(Encoding.UTF8.GetBytes(secret));
        var actual = SHA256.HashData(Encoding.UTF8.GetBytes(authorization[prefix.Length..].Trim()));
        return CryptographicOperations.FixedTimeEquals(expected, actual);
    }
}
