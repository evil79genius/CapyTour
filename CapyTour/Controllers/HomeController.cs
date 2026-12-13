using CapyData;
using CapyTour.Authentication;
using CapyTour.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Controllers
{
    public class HomeController(IOptions<CloudflareAccessOptions> cloudflareOptions, CapyDbContext dbContext) : Controller
    {
        /// <summary>Periodo massimo richiedibile a <see cref="Events"/>: una vista mensile copre al più 42 giorni.</summary>
        private const int MaxEventsRangeDays = 62;

        /// <summary>Home: calendario mensile degli eventi pubblici, caricati dal browser con <see cref="Events"/>.</summary>
        public IActionResult Index()
        {
            return View();
        }

        /// <summary>
        /// Eventi pubblici dal <paramref name="from"/> al <paramref name="to"/> (inclusi), in JSON: nello stesso giorno
        /// prima quelli senza ora, poi in ordine di ora. Con <c>nextDate</c>, il giorno del primo evento successivo al periodo
        /// (per la scorciatoia dei mesi vuoti). Pubblico: deve essere in bypass su Cloudflare Access.
        /// </summary>
        [HttpGet]
        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public async Task<IActionResult> Events(DateOnly from, DateOnly to, CancellationToken cancellationToken)
        {
            if (to < from || to.DayNumber - from.DayNumber > MaxEventsRangeDays)
                return BadRequest();

            var events = await dbContext.Visits
                .AsNoTracking()
                .Where(v => v.IsPublicEvent && v.Date >= from && v.Date <= to)
                .OrderBy(v => v.Date)
                .ThenBy(v => v.Time != null)
                .ThenBy(v => v.Time)
                .ThenBy(v => v.Title)
                .Select(v => new { v.Id, v.Date, v.Time, v.Title })
                .ToListAsync(cancellationToken);

            var nextDate = await dbContext.Visits
                .Where(v => v.IsPublicEvent && v.Date > to)
                .OrderBy(v => v.Date)
                .Select(v => (DateOnly?)v.Date)
                .FirstOrDefaultAsync(cancellationToken);

            return Ok(new
            {
                events = events.Select(e => new { e.Id, e.Date, Time = e.Time?.ToString("HH:mm"), e.Title }),
                nextDate,
            });
        }

        /// <summary>
        /// Dettaglio di un evento pubblico, in JSON: titolo, descrizione e link dell'evento; nome, indirizzo e posizione
        /// del sostenitore che lo ospita. Le visite che non sono eventi pubblici non esistono per questa azione.
        /// Pubblico: deve essere in bypass su Cloudflare Access.
        /// </summary>
        [HttpGet]
        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public async Task<IActionResult> Event(int id, CancellationToken cancellationToken)
        {
            var visit = await dbContext.Visits
                .AsNoTracking()
                .Where(v => v.Id == id && v.IsPublicEvent)
                .Select(v => new
                {
                    v.Date,
                    v.Time,
                    v.Title,
                    v.Description,
                    v.Url,
                    SupporterName = v.Supporter!.Name,
                    v.Supporter.Address,
                    v.Supporter.Latitude,
                    v.Supporter.Longitude,
                })
                .FirstOrDefaultAsync(cancellationToken);
            if (visit is null)
                return NotFound();

            return Ok(new
            {
                visit.Date,
                Time = visit.Time?.ToString("HH:mm"),
                visit.Title,
                visit.Description,
                visit.Url,
                visit.SupporterName,
                visit.Address,
                visit.Latitude,
                visit.Longitude,
            });
        }

        /// <summary>
        /// Pagina non in bypass su Cloudflare Access: raggiungerla senza essere autenticati avvia il login
        /// di Cloudflare, che al termine riporta qui. L'unico compito è rimandare l'utente alla pagina di partenza.
        /// </summary>
        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Login(string? returnUrl)
        {
            if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                return LocalRedirect(returnUrl);

            return RedirectToAction(nameof(Index));
        }

        /// <summary>
        /// Cancella il cookie di Cloudflare Access dell'applicazione e chiude la sessione sul dominio del team,
        /// che al termine riporta alla home. Senza Cloudflare configurato (sviluppo) si torna direttamente alla home.
        /// </summary>
        [HttpPost]
        [ValidateAntiForgeryToken]
        public IActionResult Logout()
        {
            var cloudflare = cloudflareOptions.Value;
            Response.Cookies.Delete(cloudflare.JwtCookieName, new CookieOptions { Path = "/", Secure = true, HttpOnly = true });

            if (!cloudflare.IsConfigured)
                return RedirectToAction(nameof(Index));

            var home = Url.Action(nameof(Index), "Home", null, Request.Scheme)!;
            return Redirect($"{cloudflare.Issuer}/cdn-cgi/access/logout?returnTo={Uri.EscapeDataString(home)}");
        }

        [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
        public IActionResult Error()
        {
            return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
        }
    }
}
