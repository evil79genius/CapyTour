using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Tokens;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Authentication;

/// <summary>
/// Chiavi pubbliche con cui Cloudflare Access firma i token del team, scaricate da
/// <see cref="CloudflareAccessOptions.CertsUrl"/> e tenute in cache. Cloudflare ruota le chiavi
/// periodicamente: la cache si aggiorna da sola e può essere forzata con <see cref="RequestRefresh"/>
/// quando arriva un token firmato con una chiave sconosciuta.
/// </summary>
public sealed class CloudflareAccessKeyProvider
{
    public const string HttpClientName = "CloudflareAccess";

    private readonly ConfigurationManager<JsonWebKeySet> configurationManager;

    public CloudflareAccessKeyProvider(IOptions<CloudflareAccessOptions> options, IHttpClientFactory httpClientFactory)
    {
        var documentRetriever = new HttpDocumentRetriever(httpClientFactory.CreateClient(HttpClientName)) { RequireHttps = true };
        configurationManager = new ConfigurationManager<JsonWebKeySet>(options.Value.CertsUrl, new JsonWebKeySetRetriever(), documentRetriever);
    }

    public async Task<IList<SecurityKey>> GetSigningKeysAsync(CancellationToken cancellationToken)
    {
        var keySet = await configurationManager.GetConfigurationAsync(cancellationToken);
        return keySet.GetSigningKeys();
    }

    /// <summary>Richiede di riscaricare le chiavi alla prossima lettura (al più una volta ogni pochi minuti).</summary>
    public void RequestRefresh() => configurationManager.RequestRefresh();

    private sealed class JsonWebKeySetRetriever : IConfigurationRetriever<JsonWebKeySet>
    {
        public async Task<JsonWebKeySet> GetConfigurationAsync(string address, IDocumentRetriever retriever, CancellationToken cancel) =>
            new(await retriever.GetDocumentAsync(address, cancel));
    }
}
