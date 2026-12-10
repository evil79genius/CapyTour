using Microsoft.AspNetCore.Identity;
using System;

namespace CapyData.Models;

public class Capybara : IdentityUser<int>
{
    public string? Nickname { get; set; }

    /// <summary>Momento (UTC) in cui l'utente si è presentato per la prima volta ed è stato registrato come Rover.</summary>
    public DateTimeOffset? RegisteredAt { get; set; }

    /// <summary>Indirizzo IP (IPv4 o IPv6) di origine al momento della registrazione.</summary>
    public string? RegisteredFromIp { get; set; }
}
