using CapyData;
using CapyData.Models;
using CapyTour.Models;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Controllers;

/// <summary>
/// Gestione di tag e tipologie di tag, riservata a <see cref="HerdRoleNames.HerdLeader"/>.
/// La pagina presenta una sezione per tipologia, nell'ordine di <see cref="TagKind.Order"/>; tutte le modifiche
/// (azioni POST chiamate dalla pagina) hanno effetto immediato. In caso di errore le azioni rispondono
/// 400 (o 404) con il messaggio da mostrare come testo.
/// </summary>
[Authorize(Roles = HerdRoleNames.HerdLeader)]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public class ManageTagsController(CapyDbContext dbContext) : Controller
{
    private const int DescriptionMaxLength = 100;
    private const int NameMaxLength = 100;
    private const string NotFoundMessage = "Elemento non trovato: forse è stato eliminato. Ricarica la pagina.";

    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken cancellationToken)
    {
        var kinds = await dbContext.TagKinds
            .AsNoTracking()
            .OrderBy(k => k.Order)
            .ThenBy(k => k.Id)
            .Select(k => new TagKindSection(
                k.Id,
                k.Description,
                k.FreeAdd,
                k.Tags
                    .OrderBy(t => t.Name)
                    .Select(t => new TagManagementItem(t.Id, t.Name, t.Supporters.Count))
                    .ToList()))
            .ToListAsync(cancellationToken);
        return View(kinds);
    }

    // ---------------------------------------------------------------- tipologie

    /// <summary>Crea una tipologia, in coda alle altre e con <see cref="TagKind.FreeAdd"/> false; restituisce la sua sezione.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddKind(string? description, CancellationToken cancellationToken)
    {
        description = Clean(description);
        if (await ValidateKindDescriptionAsync(description, null, cancellationToken) is { } error)
            return BadRequest(error);

        var order = (await dbContext.TagKinds.MaxAsync(k => (int?)k.Order, cancellationToken) ?? 0) + 1;
        var kind = new TagKind { Description = description!, FreeAdd = false, Order = order };
        dbContext.TagKinds.Add(kind);
        await dbContext.SaveChangesAsync(cancellationToken);
        return PartialView("_KindSection", new TagKindSection(kind.Id, kind.Description, kind.FreeAdd, []));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RenameKind(int id, string? description, CancellationToken cancellationToken)
    {
        var kind = await dbContext.TagKinds.FindAsync([id], cancellationToken);
        if (kind is null)
            return NotFound(NotFoundMessage);

        description = Clean(description);
        if (await ValidateKindDescriptionAsync(description, id, cancellationToken) is { } error)
            return BadRequest(error);

        kind.Description = description!;
        await dbContext.SaveChangesAsync(cancellationToken);
        return Ok(new { kind.Id, kind.Description });
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> SetFreeAdd(int id, bool freeAdd, CancellationToken cancellationToken)
    {
        var kind = await dbContext.TagKinds.FindAsync([id], cancellationToken);
        if (kind is null)
            return NotFound(NotFoundMessage);

        kind.FreeAdd = freeAdd;
        await dbContext.SaveChangesAsync(cancellationToken);
        return Ok(new { kind.Id, kind.FreeAdd });
    }

    /// <summary>Elimina una tipologia, solo se non ha tag.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteKind(int id, CancellationToken cancellationToken)
    {
        var kind = await dbContext.TagKinds.FindAsync([id], cancellationToken);
        if (kind is null)
            return NotFound(NotFoundMessage);
        if (await dbContext.Tags.AnyAsync(t => t.TagKindId == id, cancellationToken))
            return BadRequest($"La tipologia «{kind.Description}» ha ancora dei tag: non può essere eliminata.");

        dbContext.TagKinds.Remove(kind);
        await dbContext.SaveChangesAsync(cancellationToken);
        return Ok();
    }

    /// <summary>
    /// Nuovo ordine delle tipologie: <paramref name="ids"/> le elenca tutte nell'ordine voluto.
    /// Le tipologie non elencate (es. create nel frattempo da un altro utente) restano in coda.
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> ReorderKinds(List<int> ids, CancellationToken cancellationToken)
    {
        var kinds = await dbContext.TagKinds
            .OrderBy(k => k.Order)
            .ThenBy(k => k.Id)
            .ToListAsync(cancellationToken);
        var position = ids.Distinct().Select((id, index) => (id, index)).ToDictionary(p => p.id, p => p.index);
        var ordered = kinds
            .OrderBy(k => position.TryGetValue(k.Id, out var index) ? index : int.MaxValue)
            .ToList();
        for (var i = 0; i < ordered.Count; i++)
            ordered[i].Order = i + 1;

        await dbContext.SaveChangesAsync(cancellationToken);
        return Ok();
    }

    // ---------------------------------------------------------------- tag

    /// <summary>Crea un tag nella tipologia indicata; restituisce il suo elemento.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> AddTag(int kindId, string? name, CancellationToken cancellationToken)
    {
        if (!await dbContext.TagKinds.AnyAsync(k => k.Id == kindId, cancellationToken))
            return NotFound(NotFoundMessage);

        name = Clean(name);
        if (await ValidateTagNameAsync(name, kindId, null, cancellationToken) is { } error)
            return BadRequest(error);

        var tag = new Tag { Name = name!, TagKindId = kindId };
        dbContext.Tags.Add(tag);
        await dbContext.SaveChangesAsync(cancellationToken);
        return PartialView("_TagItem", new TagManagementItem(tag.Id, tag.Name, 0));
    }

    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> RenameTag(int id, string? name, CancellationToken cancellationToken)
    {
        var tag = await dbContext.Tags.FindAsync([id], cancellationToken);
        if (tag is null)
            return NotFound(NotFoundMessage);

        name = Clean(name);
        if (await ValidateTagNameAsync(name, tag.TagKindId, id, cancellationToken) is { } error)
            return BadRequest(error);

        tag.Name = name!;
        await dbContext.SaveChangesAsync(cancellationToken);
        return Ok(new { tag.Id, tag.Name });
    }

    /// <summary>Sposta un tag in un'altra tipologia, se questa non ha già un tag con lo stesso nome.</summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> MoveTag(int id, int kindId, CancellationToken cancellationToken)
    {
        var tag = await dbContext.Tags.FindAsync([id], cancellationToken);
        if (tag is null || !await dbContext.TagKinds.AnyAsync(k => k.Id == kindId, cancellationToken))
            return NotFound(NotFoundMessage);
        if (tag.TagKindId == kindId)
            return Ok();
        if (await ValidateTagNameAsync(tag.Name, kindId, id, cancellationToken) is { } error)
            return BadRequest(error);

        tag.TagKindId = kindId;
        await dbContext.SaveChangesAsync(cancellationToken);
        return Ok();
    }

    /// <summary>
    /// Elimina un tag, solo se non è assegnato ad alcun sostenitore e non è usato dal modulo pubblico
    /// (<see cref="Tag.IsProtected"/>).
    /// </summary>
    [HttpPost]
    [ValidateAntiForgeryToken]
    public async Task<IActionResult> DeleteTag(int id, CancellationToken cancellationToken)
    {
        var tag = await dbContext.Tags.FindAsync([id], cancellationToken);
        if (tag is null)
            return NotFound(NotFoundMessage);
        if (Tag.IsProtected(id))
            return BadRequest($"Il tag «{tag.Name}» è usato dal modulo «Sostienici»: non può essere eliminato.");
        if (await dbContext.Tags.AnyAsync(t => t.Id == id && t.Supporters.Any(), cancellationToken))
            return BadRequest($"Il tag «{tag.Name}» è assegnato ad almeno un sostenitore: non può essere eliminato.");

        dbContext.Tags.Remove(tag);
        await dbContext.SaveChangesAsync(cancellationToken);
        return Ok();
    }

    // ---------------------------------------------------------------- validazione

    /// <summary>Testo senza spazi iniziali, finali e ripetuti.</summary>
    private static string? Clean(string? text) =>
        text is null ? null : string.Join(' ', text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));

    private async Task<string?> ValidateKindDescriptionAsync(string? description, int? excludeId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(description))
            return "Indica il nome della tipologia.";
        if (description.Length > DescriptionMaxLength)
            return $"Il nome della tipologia non può superare {DescriptionMaxLength} caratteri.";

        var existing = await dbContext.TagKinds
            .Where(k => k.Id != excludeId)
            .Select(k => k.Description)
            .ToListAsync(cancellationToken);
        return existing.Contains(description, StringComparer.OrdinalIgnoreCase)
            ? $"Esiste già una tipologia «{description}»."
            : null;
    }

    private async Task<string?> ValidateTagNameAsync(string? name, int kindId, int? excludeId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(name))
            return "Indica il nome del tag.";
        if (name.Length > NameMaxLength)
            return $"Il nome del tag non può superare {NameMaxLength} caratteri.";

        var existing = await dbContext.Tags
            .Where(t => t.TagKindId == kindId && t.Id != excludeId)
            .Select(t => t.Name)
            .ToListAsync(cancellationToken);
        if (!existing.Contains(name, StringComparer.OrdinalIgnoreCase))
            return null;

        var kind = await dbContext.TagKinds.Where(k => k.Id == kindId).Select(k => k.Description).FirstAsync(cancellationToken);
        return $"La tipologia «{kind}» ha già un tag «{name}».";
    }
}
