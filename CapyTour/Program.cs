using CapyData;
using CapyData.Configuration;
using CapyData.Enums;
using CapyData.Models;
using CapyTour.Authentication;
using CapyTour.Controllers;
using CapyTour.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using Serilog;
using System;
using System.Diagnostics;
using System.Threading.RateLimiting;
using System.Threading.Tasks;

namespace CapyTour;

public static class Program
{
    public static async Task Main(string[] args)
    {
        var builder = WebApplication.CreateBuilder(args);

        // Add services to the container.
        builder.Services.AddControllersWithViews();

        builder.Host.UseSerilog((context, services, configuration) => configuration
            .ReadFrom.Configuration(context.Configuration)
            .ReadFrom.Services(services));

        builder.Services.AddOptions<DatabaseConfig>().Bind(builder.Configuration.GetSection("Database")).ValidateDataAnnotations().ValidateOnStart();

        builder.Services.AddDbContext<CapyDbContext>((serviceProvider, options) =>
        {
            var databaseConfig = serviceProvider.GetRequiredService<IOptions<DatabaseConfig>>().Value;
            switch (databaseConfig.Provider)
            {
                case DatabaseProvider.PostgreSQL:
                    options.UseNpgsql(databaseConfig.ConnectionString, npgsqlOptions =>
                    {
                        npgsqlOptions.MigrationsHistoryTable("MigrationsHistory");
                        npgsqlOptions.MigrationsAssembly(typeof(CapyPostgreSQL.IDbInfo).Assembly);
                    });
                    break;
#if !LINUX_ARM64
                case DatabaseProvider.SqlServer:
                    options.UseSqlServer(databaseConfig.ConnectionString, sqlServerOptions =>
                    {
                        sqlServerOptions.MigrationsHistoryTable("MigrationsHistory");
                        sqlServerOptions.MigrationsAssembly(typeof(CapySQLServer.IDbInfo).Assembly);
                    });
                    break;
#endif
                default:
                    throw new InvalidOperationException($"Unsupported database provider: {databaseConfig.Provider}");
            }
            options.LogTo(message => Debug.WriteLine(message), [RelationalEventId.CommandExecuting]);
        });

        // Identity senza cookie né pagine di login: servono solo UserManager/RoleManager sullo store EF.
        builder.Services.AddIdentityCore<Capybara>()
            .AddRoles<HerdRole>()
            .AddEntityFrameworkStores<CapyDbContext>();

        // Autenticazione delegata a Cloudflare Access: l'utente arriva già autenticato e ogni richiesta porta
        // un token JWT firmato da Cloudflare, di cui si verificano firma, emittente, audience e scadenza.
        // Fuori dallo sviluppo la configurazione è obbligatoria; in sviluppo, se manca, nessuno risulta autenticato.
        builder.Services.AddOptions<CloudflareAccessOptions>().Bind(builder.Configuration.GetSection(CloudflareAccessOptions.SectionName))
            .ValidateDataAnnotations()
            .Validate(options => options.IsConfigured || builder.Environment.IsDevelopment(),
                $"Configurare {CloudflareAccessOptions.SectionName}:{nameof(CloudflareAccessOptions.TeamDomain)} e {CloudflareAccessOptions.SectionName}:{nameof(CloudflareAccessOptions.Audiences)}.")
            .ValidateOnStart();
        builder.Services.AddHttpClient(CloudflareAccessKeyProvider.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(10));
        builder.Services.AddSingleton<CloudflareAccessKeyProvider>();
        builder.Services.AddAuthentication(options =>
            {
                options.DefaultScheme = CloudflareAccessAuthenticationHandler.SchemeName;
                options.DefaultAuthenticateScheme = CloudflareAccessAuthenticationHandler.SchemeName;
                options.DefaultChallengeScheme = CloudflareAccessAuthenticationHandler.SchemeName;
                options.DefaultForbidScheme = CloudflareAccessAuthenticationHandler.SchemeName;
            })
            .AddScheme<AuthenticationSchemeOptions, CloudflareAccessAuthenticationHandler>(CloudflareAccessAuthenticationHandler.SchemeName, null);

        // Geolocalizzazione indirizzi su OpenStreetMap (Nominatim).
        builder.Services.AddMemoryCache();
        builder.Services.AddOptions<NominatimOptions>().Bind(builder.Configuration.GetSection("Nominatim")).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddHttpClient<IGeocodingService, NominatimGeocodingService>((serviceProvider, client) =>
        {
            var nominatim = serviceProvider.GetRequiredService<IOptions<NominatimOptions>>().Value;
            client.BaseAddress = new Uri(nominatim.BaseUrl);
            client.Timeout = TimeSpan.FromSeconds(10);
            client.DefaultRequestHeaders.UserAgent.ParseAdd(nominatim.UserAgent);
        });

        // Suggerimenti di indirizzi durante la digitazione (Photon, dati OpenStreetMap).
        builder.Services.AddOptions<PhotonOptions>().Bind(builder.Configuration.GetSection("Photon")).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddHttpClient<IAddressSuggestionService, PhotonSuggestionService>((serviceProvider, client) =>
        {
            var photon = serviceProvider.GetRequiredService<IOptions<PhotonOptions>>().Value;
            var nominatim = serviceProvider.GetRequiredService<IOptions<NominatimOptions>>().Value;
            client.BaseAddress = new Uri(photon.BaseUrl);
            client.Timeout = TimeSpan.FromSeconds(5);
            client.DefaultRequestHeaders.UserAgent.ParseAdd(nominatim.UserAgent);
        });

        // Limita le richieste anonime che interrogano Nominatim e Photon, per indirizzo IP.
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.AddPolicy(SostieniciController.GeocodeRateLimitPolicy, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
            options.AddPolicy(SostieniciController.SuggestRateLimitPolicy, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) }));
        });

        // Captcha Cloudflare Turnstile sul form pubblico "Sostienici".
        // Fuori dallo sviluppo la configurazione è obbligatoria; in sviluppo, se manca, il captcha è disattivato.
        builder.Services.AddOptions<TurnstileOptions>().Bind(builder.Configuration.GetSection(TurnstileOptions.SectionName))
            .Validate(options => options.IsConfigured, $"Configurare {TurnstileOptions.SectionName}:{nameof(TurnstileOptions.SiteKey)} e {TurnstileOptions.SectionName}:{nameof(TurnstileOptions.SecretKey)}.")
            .ValidateOnStart();
        builder.Services.AddHttpClient<TurnstileVerifier>(client => client.Timeout = TimeSpan.FromSeconds(10));

        // Ricezione delle email inoltrate dall'Email Worker di Cloudflare (Email Routing).
        builder.Services.AddOptions<InboundEmailOptions>().Bind(builder.Configuration.GetSection(InboundEmailOptions.SectionName));
        builder.Services.AddScoped<InboundEmailService>();
        builder.Services.AddScoped<EmailConversationService>();

        // API REST di Cloudflare: account e token comuni, impostazioni di ogni funzione nelle sottosezioni.
        builder.Services.AddOptions<CloudflareOptions>().Bind(builder.Configuration.GetSection(CloudflareOptions.SectionName));

        // Invio delle email tramite Cloudflare Email Sending.
        builder.Services.AddHttpClient<CloudflareEmailSender>((serviceProvider, client) =>
        {
            client.BaseAddress = serviceProvider.GetRequiredService<IOptions<CloudflareOptions>>().Value.BaseAddress;
            client.Timeout = TimeSpan.FromSeconds(30);
        });

        // Invio delle email dei modelli (massive e di benvenuto ai nuovi sostenitori).
        builder.Services.AddScoped<TemplateEmailService>();

        // Caricamento massivo dei sostenitori da file XLSX, eseguito in background.
        builder.Services.AddSingleton<SupporterImportService>();

        // Contenuto della home, personalizzabile e conservato in un file.
        builder.Services.AddOptions<HomePageOptions>().Bind(builder.Configuration.GetSection(HomePageOptions.SectionName)).ValidateDataAnnotations().ValidateOnStart();
        builder.Services.AddSingleton<HomePageImages>();
        builder.Services.AddSingleton<HomePageStore>();

        // Allineamento della policy di Cloudflare Access agli utenti registrati, alla creazione e alla rimozione.
        builder.Services.AddHttpClient<CloudflareAccessPolicySync>((serviceProvider, client) =>
        {
            client.BaseAddress = serviceProvider.GetRequiredService<IOptions<CloudflareOptions>>().Value.BaseAddress;
            client.Timeout = TimeSpan.FromSeconds(15);
        });

        // L'IP originario del client arriva da Cloudflare in CF-Connecting-IP: senza questa impostazione
        // tutte le richieste sembrerebbero provenire dalla macchina su cui gira il tunnel.
        builder.Services.AddOptions<ForwardedHeadersOptions>().Configure<IOptions<CloudflareAccessOptions>>((options, cloudflare) =>
        {
            options.ForwardedHeaders =
                ForwardedHeaders.XForwardedFor |
                ForwardedHeaders.XForwardedProto |
                ForwardedHeaders.XForwardedHost;
            options.ForwardedForHeaderName = cloudflare.Value.ClientIpHeaderName;
            foreach (var proxy in cloudflare.Value.TrustedProxies)
            {
                if (CloudflareAccessOptions.TryParseNetwork(proxy, out var network))
                    options.KnownIPNetworks.Add(network.Value);
            }
        });

        var app = builder.Build();

#if DEBUG
        if (DevelopmentAuthenticationBypass.GetSettings(app.Configuration, app.Environment) is { } devAuth)
        {
            Log.Warning("BYPASS DI AUTENTICAZIONE ATTIVO: le richieste dal loopback sono autenticate come {Email} (ruoli: {Roles}).",
                devAuth.Email, devAuth.Roles is null ? "dal database" : string.Join(", ", devAuth.Roles));
        }
#endif

        var lifetime = app.Services.GetRequiredService<IHostApplicationLifetime>();
        var cancellationToken = lifetime.ApplicationStopping;

        // Configure the HTTP request pipeline.
        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/Home/Error");
            // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
            app.UseHsts();
        }

        app.UseForwardedHeaders();
        app.UseRouting();
        app.UseStaticFiles();
        app.UseRateLimiter();

        app.UseAuthentication();
        app.UseAuthorization();

        app.MapStaticAssets();
        app.MapControllerRoute(
            name: "default",
            pattern: "{controller=Home}/{action=Index}/{id?}")
            .WithStaticAssets();

        using (var scope = app.Services.CreateScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<CapyDbContext>();
            await dbContext.Database.MigrateAsync(cancellationToken);
            await HerdRoleSeeder.SeedRolesAsync(scope.ServiceProvider);
        }

        await app.RunAsync();
    }
}
