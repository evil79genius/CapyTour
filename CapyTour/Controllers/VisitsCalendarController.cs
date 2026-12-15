using CapyData;
using CapyData.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Controllers;

/// <summary>
/// Calendario delle visite programmate ai supporter, con vista mensile o settimanale e filtro per tag.
/// </summary>
[Authorize(Roles = HerdRoleNames.ChillGrazer + "," + HerdRoleNames.Matriarch + "," + HerdRoleNames.HerdLeader)]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public class VisitsCalendarController(CapyDbContext dbContext) : Controller
{
    /// <summary>
    /// Pagina del calendario. Vista, periodo e tag scelti stanno nella query string
    /// (<c>view=month|week</c>, <c>date=aaaa-mm-gg</c>, <c>tagIds</c>) e sono gestiti nel browser.
    /// </summary>
    [HttpGet]
    public IActionResult Index()
    {
        // Messaggio di esito al ritorno dalla modifica di un supporter aperta dal calendario.
        ViewData["Message"] = TempData[ManageSupportersController.MessageKey];
        return View();
    }

    /// <summary>Tag e visite programmate (ordinate per giorno e ora), in JSON: il calendario le filtra e le dispone nel browser.</summary>
    [HttpGet]
    public async Task<IActionResult> Data(CancellationToken cancellationToken)
    {
        var tags = await dbContext.Tags
            .AsNoTracking()
            .OrderBy(t => t.Kind)
            .ThenBy(t => t.Name)
            .Select(t => new { t.Id, t.Name, t.Kind })
            .ToListAsync(cancellationToken);

        // Nello stesso giorno prima le visite senza ora, poi quelle con l'ora in ordine crescente.
        var visits = await dbContext.Visits
            .AsNoTracking()
            .OrderBy(v => v.Date)
            .ThenBy(v => v.Time != null)
            .ThenBy(v => v.Time)
            .ThenBy(v => v.Supporter!.Name)
            .Select(v => new
            {
                v.Supporter!.Id,
                v.Supporter.Name,
                v.Date,
                Time = v.Time == null ? null : v.Time.Value.ToString("HH:mm"),
                TagIds = v.Supporter.Tags.Select(t => t.Id).ToList(),
            })
            .ToListAsync(cancellationToken);

        return Ok(new
        {
            tags = tags.Select(t => new { t.Id, t.Name, Kind = t.Kind.ToString().ToLowerInvariant() }),
            visits,
        });
    }
}
