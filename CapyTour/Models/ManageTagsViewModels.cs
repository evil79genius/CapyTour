using System.Collections.Generic;

namespace CapyTour.Models;

/// <summary>Tag nella pagina di gestione dei tag, con il numero di sostenitori a cui è associato.</summary>
public record TagManagementItem(int Id, string Name, int SupporterCount);

/// <summary>Sezione della pagina di gestione dei tag: una tipologia con i suoi tag, ordinati per nome.</summary>
public record TagKindSection(int Id, string Description, bool FreeAdd, IReadOnlyList<TagManagementItem> Tags);
