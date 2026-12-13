using CapyTour.Authentication;
using CapyTour.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using System;
using System.Diagnostics;

namespace CapyTour.Controllers
{
    public class HomeController(IOptions<CloudflareAccessOptions> cloudflareOptions) : Controller
    {
        public IActionResult Index()
        {
            return View();
        }

        public IActionResult Privacy()
        {
            return View();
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
