using Microsoft.AspNetCore.Mvc.ModelBinding.Validation;
using System;
using System.Collections.Generic;

namespace CapyTour.Models;

/// <summary>
/// Campi di ricerca dei sostenitori, condivisi tra i filtri delle email e la modale di assegnazione.
/// Il prefisso distingue gli id degli elementi quando i campi compaiono più volte nella stessa pagina.
/// Con <see cref="UnreadEmails"/> valorizzato compare anche l'interruttore delle email non lette (id "UnreadEmails",
/// gestito dalla pagina e non da supporter-filter.js): può quindi esserci una sola volta per pagina.
/// </summary>
public record SupporterFilterFieldsModel(
    string Prefix,
    IReadOnlyList<ManagedTag> AllTags,
    IReadOnlyList<ManagedRegion> AllRegions,
    string? Q = null,
    IReadOnlyList<int>? TagIds = null,
    IReadOnlyList<int>? RegionIds = null,
    DateOnly? VisitFrom = null,
    DateOnly? VisitTo = null,
    bool HasVisit = false,
    bool HasPublicEvent = false,
    bool Unlocated = false,
    string SearchPlaceholder = "Nome, contatti, offerta, indirizzo",
    bool? UnreadEmails = null);

/// <summary>
/// Stato iniziale dei filtri delle email (dalla query string, per ritrovarli tornando da una conversazione).
/// La ricerca vera e propria avviene nel browser, a ogni modifica dei filtri.
/// </summary>
public class EmailSearchViewModel
{
    /// <summary>
    /// Solo le conversazioni con email ancora senza sostenitore (attivo per impostazione predefinita):
    /// gli altri filtri, che riguardano i sostenitori, compaiono solo disattivandolo.
    /// </summary>
    public bool Unassigned { get; set; } = true;

    /// <summary>Testo cercato in oggetto, mittente e destinatari delle email e nei dati dei sostenitori.</summary>
    public string? Q { get; set; }

    /// <summary>Tag del sostenitore: tra tag dello stesso tipo basta uno, tra tipi diversi devono valere tutti.</summary>
    public List<int> TagIds { get; set; } = [];

    /// <summary>Regioni del sostenitore: basta una di esse.</summary>
    public List<int> RegionIds { get; set; } = [];

    public DateOnly? VisitFrom { get; set; }

    public DateOnly? VisitTo { get; set; }

    /// <summary>Solo sostenitori con una visita programmata.</summary>
    public bool HasVisit { get; set; }

    /// <summary>Solo sostenitori con almeno un evento pubblico.</summary>
    public bool HasPublicEvent { get; set; }

    /// <summary>Solo conversazioni con almeno un'email ricevuta non ancora letta.</summary>
    public bool UnreadEmails { get; set; }

    /// <summary>Solo sostenitori senza posizione.</summary>
    public bool Unlocated { get; set; }

    [ValidateNever]
    public IReadOnlyList<ManagedTag> AllTags { get; set; } = [];

    [ValidateNever]
    public IReadOnlyList<ManagedRegion> AllRegions { get; set; } = [];
}

/// <summary>Sostenitore coinvolto in una conversazione.</summary>
public record ConversationSupporter(int Id, string Name, string? Email);

/// <summary>Pagina di una conversazione: i suoi messaggi e i sostenitori associati.</summary>
public class EmailConversationViewModel
{
    /// <summary>Email da cui si è aperta la conversazione: identifica la conversazione nelle azioni.</summary>
    public int EmailId { get; set; }

    public required string Subject { get; set; }

    /// <summary>Messaggi, dal più recente.</summary>
    public IReadOnlyList<SupporterEmailItem> Emails { get; set; } = [];

    public IReadOnlyList<ConversationSupporter> Supporters { get; set; } = [];

    /// <summary>Messaggi ancora senza sostenitore.</summary>
    public int UnassignedCount { get; set; }

    /// <summary>Corrispondente dei messaggi senza sostenitore, proposto come nome ed email di un nuovo sostenitore.</summary>
    public string? SuggestedName { get; set; }
    public string? SuggestedEmail { get; set; }

    /// <summary>Sostenitore a cui si può rispondere dalla pagina: l'unico della conversazione, se ha un indirizzo.</summary>
    public ConversationSupporter? ReplySupporter { get; set; }

    public bool EmailSendingConfigured { get; set; }

    /// <summary>Elenco delle email (con i filtri di prima) a cui tornare.</summary>
    public string? ReturnUrl { get; set; }

    /// <summary>Filtri della ricerca dei sostenitori nella modale di assegnazione.</summary>
    public IReadOnlyList<ManagedTag> AllTags { get; set; } = [];
    public IReadOnlyList<ManagedRegion> AllRegions { get; set; } = [];
}
