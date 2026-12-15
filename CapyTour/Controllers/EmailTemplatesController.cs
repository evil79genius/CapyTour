using CapyData;
using CapyData.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Controllers;

/// <summary>
/// Gestione dei modelli di email: più modelli, ciascuno identificato da una descrizione,
/// modificati con l'editor HTML. Il salvataggio sovrascrive il modello, senza versioni.
/// </summary>
[Authorize(Roles = HerdRoleNames.ChillGrazer + "," + HerdRoleNames.Matriarch + "," + HerdRoleNames.HerdLeader)]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public class EmailTemplatesController(CapyDbContext dbContext) : Controller
{
    private const int DescriptionMaxLength = 200;
    private const int SubjectMaxLength = 500;

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var templates = await dbContext.EmailTemplates
            .AsNoTracking()
            .OrderBy(t => t.Description)
            .ToListAsync(cancellationToken);
        return View(templates);
    }

    /// <summary>Contenuto del modal di modifica: il modello indicato, oppure uno vuoto se <paramref name="id"/> manca.</summary>
    [HttpGet]
    public async Task<IActionResult> Editor(int? id, CancellationToken cancellationToken)
    {
        if (id is null)
            return PartialView("_Editor", new EmailTemplate { Description = "", Subject = "", Body = "" });

        var template = await dbContext.EmailTemplates
            .AsNoTracking()
            .FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
        return template is null ? NotFound() : PartialView("_Editor", template);
    }

    /// <summary>Crea il modello (se <paramref name="id"/> manca) o lo sovrascrive.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Save(int? id, string? description, string? subject, string? body, CancellationToken cancellationToken)
    {
        description = description?.Trim() ?? "";
        subject = subject?.Trim() ?? "";
        body ??= "";

        if (description.Length == 0)
            return BadRequest("La descrizione è obbligatoria.");
        if (description.Length > DescriptionMaxLength)
            return BadRequest($"La descrizione non può superare {DescriptionMaxLength} caratteri.");
        if (subject.Length > SubjectMaxLength)
            return BadRequest($"L'oggetto non può superare {SubjectMaxLength} caratteri.");
        if (await dbContext.EmailTemplates.AnyAsync(t => t.Description == description && t.Id != id, cancellationToken))
            return BadRequest($"Esiste già un modello «{description}».");

        EmailTemplate? template;
        if (id is null)
        {
            template = new EmailTemplate { Description = description, Subject = subject, Body = body };
            dbContext.EmailTemplates.Add(template);
        }
        else
        {
            template = await dbContext.EmailTemplates.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);
            if (template is null)
                return NotFound();
            template.Description = description;
            template.Subject = subject;
            template.Body = body;
        }
        template.UpdatedAt = DateTimeOffset.UtcNow;

        await dbContext.SaveChangesAsync(cancellationToken);
        return Ok(new { template.Id });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> Delete(int id, CancellationToken cancellationToken)
    {
        var deleted = await dbContext.EmailTemplates
            .Where(t => t.Id == id)
            .ExecuteDeleteAsync(cancellationToken);
        return deleted == 0 ? NotFound() : Ok();
    }
}
