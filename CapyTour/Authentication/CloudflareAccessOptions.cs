using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Diagnostics.CodeAnalysis;
using System.Net;
using System.Net.Sockets;

namespace CapyTour.Authentication;

/// <summary>
/// Configurazione dell'autenticazione delegata a Cloudflare Access (sezione "CloudflareAccess").
/// </summary>
public class CloudflareAccessOptions : IValidatableObject
{
    public const string SectionName = "CloudflareAccess";

    /// <summary>
    /// Header HTTP con cui Cloudflare Access comunica l'email dell'utente già autenticato a monte.
    /// </summary>
    [Required]
    public string HeaderName { get; set; } = "Cf-Access-Authenticated-User-Email";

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

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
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
