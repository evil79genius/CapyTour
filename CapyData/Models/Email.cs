using System;
using System.Collections.Generic;

namespace CapyData.Models;

/// <summary>
/// Email archiviata, inviata o ricevuta. Invio e ricezione saranno gestiti in seguito:
/// questa tabella fa solo da appoggio per conservare i messaggi.
/// </summary>
public class Email
{
    public int Id { get; set; }

    public EmailDirection Direction { get; set; }

    /// <summary>Supporter a cui l'email si riferisce, se individuato (facoltativo).</summary>
    public int? SupporterId { get; set; }
    public Supporter? Supporter { get; set; }

    /// <summary>Intestazione Message-ID del messaggio, utile per riconoscere duplicati e risposte.</summary>
    public string? MessageId { get; set; }

    /// <summary>Message-ID del messaggio a cui questa email risponde (intestazione In-Reply-To).</summary>
    public string? InReplyTo { get; set; }

    // Mittente.
    public required string FromAddress { get; set; }
    public string? FromName { get; set; }

    public required string Subject { get; set; }

    // Corpo: un messaggio può avere la versione HTML, quella testuale o entrambe.
    public string? HtmlBody { get; set; }
    public string? TextBody { get; set; }

    /// <summary>Data del messaggio: invio per le email in uscita, ricezione per quelle in arrivo.</summary>
    public DateTimeOffset? Date { get; set; }

    /// <summary>Momento in cui l'email è stata archiviata.</summary>
    public DateTimeOffset CreatedAt { get; set; }

    /// <summary>
    /// Momento in cui un'email ricevuta è stata letta dal branco; null se non è ancora stata letta.
    /// Non usato per le email inviate.
    /// </summary>
    public DateTimeOffset? ReadAt { get; set; }

    public ICollection<EmailRecipient> Recipients { get; set; } = [];

    public ICollection<EmailAttachment> Attachments { get; set; } = [];
}

public enum EmailDirection
{
    /// <summary>Email inviata (o da inviare).</summary>
    Outgoing = 1,

    /// <summary>Email ricevuta.</summary>
    Incoming = 2,
}

/// <summary>Destinatario di un'email (A, Cc o Ccn).</summary>
public class EmailRecipient
{
    public int Id { get; set; }

    public int EmailId { get; set; }
    public Email Email { get; set; } = null!;

    public EmailRecipientKind Kind { get; set; }

    public required string Address { get; set; }
    public string? Name { get; set; }
}

public enum EmailRecipientKind
{
    To = 1,
    Cc = 2,
    Bcc = 3,
}

/// <summary>Allegato di un'email, conservato nel database.</summary>
public class EmailAttachment
{
    public int Id { get; set; }

    public int EmailId { get; set; }
    public Email Email { get; set; } = null!;

    public required string FileName { get; set; }
    public string? ContentType { get; set; }

    /// <summary>Content-ID degli allegati incorporati nel corpo HTML (immagini richiamate con "cid:").</summary>
    public string? ContentId { get; set; }

    /// <summary>Dimensione in byte di <see cref="Content"/>, per mostrarla senza leggere il contenuto.</summary>
    public long Size { get; set; }

    public required byte[] Content { get; set; }
}
