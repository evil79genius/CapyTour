using CapyData;
using CapyData.Configuration;
using CapyData.Enums;
using CapyTour.Controllers;
using CapyTour.Services;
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
                case DatabaseProvider.SqlServer:
                    options.UseSqlServer(databaseConfig.ConnectionString, sqlServerOptions =>
                    {
                        sqlServerOptions.MigrationsHistoryTable("MigrationsHistory");
                        sqlServerOptions.MigrationsAssembly(typeof(CapySQLServer.IDbInfo).Assembly);
                    });
                    break;
                default:
                    throw new InvalidOperationException($"Unsupported database provider: {databaseConfig.Provider}");
            }
            options.LogTo(message => Debug.WriteLine(message), [RelationalEventId.CommandExecuting]);
        });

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
            options.AddPolicy(SupportersController.GeocodeRateLimitPolicy, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = 30, Window = TimeSpan.FromMinutes(1) }));
            options.AddPolicy(SupportersController.SuggestRateLimitPolicy, httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
                    _ => new FixedWindowRateLimiterOptions { PermitLimit = 60, Window = TimeSpan.FromMinutes(1) }));
        });

        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders =
                ForwardedHeaders.XForwardedFor |
                ForwardedHeaders.XForwardedProto |
                ForwardedHeaders.XForwardedHost;
        });

        var app = builder.Build();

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
        app.UseRateLimiter();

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
        }

        await app.RunAsync();
    }
}
