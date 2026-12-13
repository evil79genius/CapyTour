#if DEBUG
using CapyData.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;

namespace CapyTour.Authentication;

/// <summary>
/// SOLO PER I TEST IN LOCALE. Permette di accedere alle pagine protette senza passare da Cloudflare Access,
/// impersonando l'utente indicato in configurazione (tipicamente da variabile d'ambiente):
/// <list type="bullet">
/// <item><c>DevAuth__Email</c>: email dell'utente da impersonare (registrato come gli utenti veri se non esiste).</item>
/// <item><c>DevAuth__Roles</c>: facoltativo, ruoli separati da virgola che sostituiscono quelli presenti nel database
/// (es. <c>HerdLeader</c>), senza modificarli.</item>
/// </list>
/// Il bypass è attivo solo se valgono tutte le condizioni: build DEBUG (in Release questo file non viene
/// nemmeno compilato), ambiente Development e richiesta proveniente dal loopback.
/// </summary>
internal static class DevelopmentAuthenticationBypass
{
    public const string SectionName = "DevAuth";

    public sealed record Settings(string Email, IReadOnlyList<string>? Roles);

    /// <summary>Configurazione del bypass, se impostata e se l'ambiente lo consente; altrimenti <c>null</c>.</summary>
    public static Settings? GetSettings(IConfiguration configuration, IHostEnvironment environment)
    {
        if (!environment.IsDevelopment())
            return null;

        var section = configuration.GetSection(SectionName);
        var email = section["Email"]?.Trim();
        if (string.IsNullOrEmpty(email))
            return null;

        var roles = section["Roles"]?
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToArray();

        var unknown = roles?.Where(r => !HerdRoleNames.All.Contains(r, StringComparer.Ordinal)).ToArray();
        if (unknown is { Length: > 0 })
        {
            throw new InvalidOperationException(
                $"{SectionName}:Roles contiene ruoli sconosciuti: {string.Join(", ", unknown)}. Ammessi: {string.Join(", ", HerdRoleNames.All)}.");
        }

        return new Settings(email, roles is { Length: > 0 } ? roles : null);
    }

    /// <summary>Il bypass si applica solo alle richieste fatte dalla macchina locale.</summary>
    public static bool IsAllowed(HttpContext context)
    {
        var address = context.Connection.RemoteIpAddress;
        return address is not null && IPAddress.IsLoopback(address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address);
    }
}
#endif
