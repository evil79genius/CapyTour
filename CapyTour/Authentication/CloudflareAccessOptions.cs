using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Net;
using System.Net.Sockets;

namespace CapyTour.Authentication;

/// <summary>
/// Configurazione dell'autenticazione delegata a Cloudflare Access (sezione "CloudflareAccess").
/// L'utente si autentica a monte; l'applicazione verifica il token JWT firmato da Cloudflare
/// che accompagna ogni richiesta.
/// </summary>
public class CloudflareAccessOptions : IValidatableObject
{
    public const string SectionName = "CloudflareAccess";

    /// <summary>
    /// Dominio del team Cloudflare Zero Trust, es. "https://mioteam.cloudflareaccess.com".
    /// È l'emittente (iss) atteso dei token e la base da cui si scaricano le chiavi pubbliche.
    /// </summary>
    public string TeamDomain { get; set; } = string.Empty;

    /// <summary>
    /// Application Audience (AUD) tag dell'applicazione Access (o delle applicazioni) che protegge il sito.
    /// </summary>
    public List<string> Audiences { get; set; } = [];

    /// <summary>
    /// Cookie in cui Cloudflare Access memorizza il token JWT dell'utente dopo il login.
    /// </summary>
    [Required]
    public string JwtCookieName { get; set; } = "CF_Authorization";

    /// <summary>
    /// Tolleranza sugli orari di validità del token (exp/nbf/iat).
    /// </summary>
    public TimeSpan ClockSkew { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Header con l'IP originario del client, impostato da Cloudflare. Usato al posto di X-Forwarded-For.
    /// </summary>
    [Required]
    public string ClientIpHeaderName { get; set; } = "CF-Connecting-IP";

    /// <summary>
    /// Indirizzi o reti CIDR (IPv4/IPv6) da cui arrivano le richieste inoltrate dal tunnel (cloudflared).
    /// Solo da questi si accetta <see cref="ClientIpHeaderName"/>; il loopback è sempre considerato attendibile.
    /// Es. "172.18.0.0/16" se cloudflared gira in un altro container Docker.
    /// </summary>
    public List<string> TrustedProxies { get; set; } = [];

    /// <summary>Vero se sono indicati il dominio del team e almeno un AUD tag.</summary>
    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(TeamDomain) && Audiences.Any(a => !string.IsNullOrWhiteSpace(a));

    /// <summary>Emittente atteso dei token: il dominio del team senza "/" finale.</summary>
    public string Issuer => TeamDomain.Trim().TrimEnd('/');

    /// <summary>Indirizzo del JWKS con le chiavi pubbliche di firma del team.</summary>
    public string CertsUrl => $"{Issuer}/cdn-cgi/access/certs";

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.IsNullOrWhiteSpace(TeamDomain)
            && (!Uri.TryCreate(Issuer, UriKind.Absolute, out var uri)
                || uri.Scheme != Uri.UriSchemeHttps
                || uri.AbsolutePath != "/"
                || !string.IsNullOrEmpty(uri.Query)))
        {
            yield return new ValidationResult(
                $"Dominio del team non valido: '{TeamDomain}'. Atteso es. 'https://mioteam.cloudflareaccess.com'.",
                [nameof(TeamDomain)]);
        }

        if (Audiences.Any(string.IsNullOrWhiteSpace))
            yield return new ValidationResult("AUD tag vuoto.", [nameof(Audiences)]);

        if (ClockSkew < TimeSpan.Zero || ClockSkew > TimeSpan.FromMinutes(5))
            yield return new ValidationResult("La tolleranza deve essere compresa tra 0 e 5 minuti.", [nameof(ClockSkew)]);

        foreach (var proxy in TrustedProxies)
        {
            if (!TryParseNetwork(proxy, out _))
                yield return new ValidationResult($"Indirizzo o rete non valida: '{proxy}'.", [nameof(TrustedProxies)]);
        }
    }

    /// <summary>Accetta sia un indirizzo singolo ("10.0.0.5", "::1") sia una rete CIDR ("10.0.0.0/8").</summary>
    public static bool TryParseNetwork(string? value, [NotNullWhen(true)] out IPNetwork? network)
    {
        network = null;
        if (string.IsNullOrWhiteSpace(value))
            return false;

        value = value.Trim();
        if (IPNetwork.TryParse(value, out var parsed))
        {
            network = parsed;
            return true;
        }

        if (IPAddress.TryParse(value, out var address))
        {
            network = new IPNetwork(address, address.AddressFamily == AddressFamily.InterNetworkV6 ? 128 : 32);
            return true;
        }

        return false;
    }
}
