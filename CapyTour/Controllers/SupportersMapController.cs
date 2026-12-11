using CapyData;
using CapyData.Models;
using CapyTour.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Controllers;

/// <summary>
/// Mappa riservata di tutti i supporter, con i pin aggregati quando sono troppo vicini e filtrabili per tag.
/// </summary>
[Authorize(Roles = HerdRoleNames.Matriarch + "," + HerdRoleNames.HerdLeader)]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public class SupportersMapController(CapyDbContext dbContext) : Controller
{
    /// <summary>
    /// Pagina con la mappa e i filtri per tag; sotto elenca i supporter senza posizione (che non possono comparire sulla mappa).
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var tags = await LoadTagsAsync(cancellationToken);
        var unlocated = await Project(dbContext.Supporters.Where(s => s.Latitude == null || s.Longitude == null))
            .ToListAsync(cancellationToken);
        return View(new SupportersMapViewModel(tags, unlocated));
    }

    /// <summary>
    /// Tag e supporter con posizione, in JSON, per i pin della mappa.
    /// </summary>
    [HttpGet]
    public async Task<IActionResult> Data(CancellationToken cancellationToken)
    {
        var tags = await LoadTagsAsync(cancellationToken);
        var located = await Project(dbContext.Supporters.Where(s => s.Latitude != null && s.Longitude != null))
            .ToListAsync(cancellationToken);
        return Ok(new
        {
            tags = tags.Select(t => new { t.Id, t.Name, Kind = t.Kind.ToString().ToLowerInvariant() }),
            supporters = located,
        });
    }

    private async Task<List<SupporterMapTag>> LoadTagsAsync(CancellationToken cancellationToken) =>
        await dbContext.Tags
            .AsNoTracking()
            .OrderBy(t => t.Kind)
            .ThenBy(t => t.Name)
            .Select(t => new SupporterMapTag(t.Id, t.Name, t.Kind, t.Supporters.Count))
            .ToListAsync(cancellationToken);

    private static IQueryable<SupporterMapItem> Project(IQueryable<Supporter> supporters) =>
        supporters
            .AsNoTracking()
            .OrderBy(s => s.CreatedAt)
            .Select(s => new SupporterMapItem(
                s.Id,
                s.Name,
                s.Email,
                s.Phone,
                s.DeltaChat,
                s.OtherOffer,
                s.Address,
                s.ResolvedAddress,
                s.Latitude,
                s.Longitude,
                s.CreatedAt,
                s.Tags.Select(t => t.Id).ToList()));
}
