using System;

namespace CapyTour.Services;

/// <summary>
/// Configurazione comune delle chiamate all'API REST di Cloudflare (sezione "Cloudflare"),
/// con le impostazioni specifiche di ogni funzione nelle sottosezioni.
/// </summary>
public class CloudflareOptions
{
    public const string SectionName = "Cloudflare";

    public string BaseUrl { get; set; } = "https://api.cloudflare.com/client/v4/";

    /// <summary>Identificativo dell'account Cloudflare.</summary>
    public string? AccountId { get; set; }

    /// <summary>
    /// Token API dell'account, con i permessi richiesti dalle funzioni usate:
    /// "Email Sending Write" per <see cref="EmailSending"/>, "Access: Apps and Policies Edit" per <see cref="AccessPolicy"/>.
    /// </summary>
    public string? ApiToken { get; set; }

    public CloudflareEmailSendingOptions EmailSending { get; set; } = new();

    public CloudflareAccessPolicyOptions AccessPolicy { get; set; } = new();

    /// <summary>Vero se sono indicati account e token, necessari a qualsiasi chiamata.</summary>
    public bool IsApiConfigured => !string.IsNullOrWhiteSpace(AccountId) && !string.IsNullOrWhiteSpace(ApiToken);

    /// <summary>Indirizzo base dell'API, con la "/" finale necessaria a comporre i percorsi relativi.</summary>
    public Uri BaseAddress => new(BaseUrl.EndsWith('/') ? BaseUrl : BaseUrl + "/");
}

/// <summary>Configurazione dell'invio delle email tramite Cloudflare Email Sending (sezione "Cloudflare:EmailSending").</summary>
public class CloudflareEmailSendingOptions
{
    /// <summary>Indirizzo del mittente: il dominio deve essere configurato in Email Sending.</summary>
    public string? FromAddress { get; set; }

    public string? FromName { get; set; }

    /// <summary>Indirizzo per le risposte (facoltativo), ad esempio quello gestito dall'Email Worker.</summary>
    public string? ReplyTo { get; set; }
}

/// <summary>
/// Configurazione della sincronizzazione della policy di Cloudflare Access con gli utenti registrati
/// (sezione "Cloudflare:AccessPolicy").
/// </summary>
public class CloudflareAccessPolicyOptions
{
    /// <summary>
    /// Id della policy riutilizzabile (Zero Trust → Access → Policies) che ammette gli utenti all'applicazione.
    /// Va dedicata a questa applicazione: le sue regole "Emails" vengono riscritte a ogni sincronizzazione.
    /// </summary>
    public string? PolicyId { get; set; }
}
