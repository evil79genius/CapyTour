using CapyData;
using CapyTour.Models;
using Microsoft.EntityFrameworkCore;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Services;

/// <summary>Lettura di tag e tipologie di tag per form, filtri e pagine che li mostrano.</summary>
public static class TagCatalog
{
    /// <summary>Tutte le tipologie di tag, nell'ordine in cui vanno presentate.</summary>
    public static async Task<List<ManagedTagKind>> LoadTagKindsAsync(this CapyDbContext dbContext, CancellationToken cancellationToken) =>
        await dbContext.TagKinds
            .AsNoTracking()
            .OrderBy(k => k.Order)
            .ThenBy(k => k.Id)
            .Select(k => new ManagedTagKind(k.Id, k.Description, k.FreeAdd))
            .ToListAsync(cancellationToken);

    /// <summary>Tutti i tag, ordinati per tipologia (secondo <see cref="CapyData.Models.TagKind.Order"/>) e nome, con il numero di sostenitori a cui sono associati.</summary>
    public static async Task<List<ManagedTag>> LoadManagedTagsAsync(this CapyDbContext dbContext, CancellationToken cancellationToken) =>
        await dbContext.Tags
            .AsNoTracking()
            .OrderBy(t => t.TagKind.Order)
            .ThenBy(t => t.TagKindId)
            .ThenBy(t => t.Name)
            .Select(t => new ManagedTag(
                t.Id,
                t.Name,
                new ManagedTagKind(t.TagKind.Id, t.TagKind.Description, t.TagKind.FreeAdd),
                t.Supporters.Count))
            .ToListAsync(cancellationToken);

    /// <summary>Tag come inviati alle pagine (JSON), con la tipologia indicata dal suo id.</summary>
    public static IEnumerable<object> ToJson(this IEnumerable<ManagedTag> tags) =>
        tags.Select(t => new { t.Id, t.Name, KindId = t.Kind.Id });

    /// <summary>Tipologie dei tag come inviate alle pagine (JSON), solo quelle con almeno uno dei tag indicati.</summary>
    public static IEnumerable<ManagedTagKind> KindsOf(this IEnumerable<ManagedTag> tags) =>
        tags.Select(t => t.Kind).Distinct();
}
