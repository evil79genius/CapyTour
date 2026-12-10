using CapyData.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using System.Security.Claims;

namespace CapyTour.Authentication;

public static class AnonymousRoverMiddleware
{
    /// <summary>
    /// Assegna il ruolo <see cref="HerdRoleNames.Rover"/> a chi non è autenticato: utenti anonimi
    /// e utenti la cui autenticazione è fallita (es. bloccati o con email ambigua).
    /// L'identità resta NON autenticata: <c>[Authorize]</c> continua a rispondere 401, mentre
    /// <c>[Authorize(Roles = HerdRoleNames.Rover)]</c> e <c>User.IsInRole(...)</c> riconoscono il ruolo.
    /// Va registrato dopo <c>UseAuthentication()</c> e prima di <c>UseAuthorization()</c>.
    /// </summary>
    public static IApplicationBuilder UseAnonymousRover(this IApplicationBuilder app) =>
        app.Use((context, next) =>
        {
            if (context.User.Identity?.IsAuthenticated != true)
            {
                // Nessun authenticationType: l'identità risulta non autenticata.
                var identity = new ClaimsIdentity(
                    [new Claim(ClaimTypes.Role, HerdRoleNames.Rover)],
                    authenticationType: null,
                    ClaimTypes.Name,
                    ClaimTypes.Role);
                context.User = new ClaimsPrincipal(identity);
            }

            return next(context);
        });
}
