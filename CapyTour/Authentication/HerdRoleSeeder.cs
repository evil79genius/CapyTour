using CapyData.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace CapyTour.Authentication;

/// <summary>
/// Crea i ruoli predefiniti (<see cref="HerdRoleNames.All"/>) se non esistono ancora. Idempotente.
/// </summary>
public static class HerdRoleSeeder
{
    public static async Task SeedRolesAsync(IServiceProvider services)
    {
        var roleManager = services.GetRequiredService<RoleManager<HerdRole>>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(HerdRoleSeeder));

        foreach (var roleName in HerdRoleNames.All)
        {
            if (await roleManager.RoleExistsAsync(roleName))
                continue;

            var result = await roleManager.CreateAsync(new HerdRole { Name = roleName });
            if (!result.Succeeded)
            {
                throw new InvalidOperationException(
                    $"Impossibile creare il ruolo {roleName}: {string.Join("; ", result.Errors.Select(e => e.Description))}");
            }

            logger.LogInformation("Creato il ruolo {Role}.", roleName);
        }
    }
}
