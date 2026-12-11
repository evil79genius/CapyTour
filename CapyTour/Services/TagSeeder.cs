using CapyData;
using CapyData.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Services;

/// <summary>
/// Crea i tag predefiniti (<see cref="TagCodes.All"/>: vitto, alloggio e regioni italiane) se non esistono ancora.
/// Idempotente: i tag sono riconosciuti dal codice.
/// </summary>
public static class TagSeeder
{
    public static async Task SeedTagsAsync(IServiceProvider services, CancellationToken cancellationToken)
    {
        var dbContext = services.GetRequiredService<CapyDbContext>();
        var logger = services.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(TagSeeder));

        var existing = await dbContext.Tags
            .Where(t => t.Code != null)
            .Select(t => t.Code!)
            .ToListAsync(cancellationToken);

        var missing = TagCodes.All.Where(d => !existing.Contains(d.Code)).ToList();
        if (missing.Count == 0)
            return;

        dbContext.Tags.AddRange(missing.Select(d => new Tag { Code = d.Code, Name = d.Name, Kind = d.Kind }));
        await dbContext.SaveChangesAsync(cancellationToken);
        logger.LogInformation("Creati i tag predefiniti: {Tags}.", string.Join(", ", missing.Select(d => d.Name)));
    }
}
