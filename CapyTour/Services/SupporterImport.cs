using CapyData;
using CapyData.Models;
using CapyTour.Models;
using ExcelDataReader;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Services;

/// <summary>File non importabile nel suo insieme; il messaggio è destinato all'utente.</summary>
public class SupporterImportException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Problema riscontrato in una riga.</summary>
/// <param name="Row">Numero di riga come in Excel (la prima, delle intestazioni, è la 1).</param>
/// <param name="Skipped">Vero se la riga è stata saltata, falso se è stata importata con avvisi, null se riguarda le intestazioni.</param>
public record SupporterImportLogEntry(int Row, bool? Skipped, string Message);

/// <summary>Stato di un'importazione. <see cref="Log"/> è valorizzato solo al termine.</summary>
public record SupporterImportStatus(
    Guid Id, int Total, int Processed, int Imported, int WithWarnings, int Skipped,
    bool Completed, string? Error, IReadOnlyList<SupporterImportLogEntry>? Log);

/// <summary>
/// Caricamento massivo di sostenitori da un file XLSX conforme al modello wwwroot/files/modello-sostenitori.xlsx.
/// Il file è letto subito; le righe sono importate in background, una alla volta, perché Nominatim consente una
/// sola richiesta al secondo e una richiesta HTTP così lunga verrebbe interrotta dal proxy.
/// Lo stato è tenuto in memoria: un riavvio dell'applicazione interrompe l'importazione (le righe già salvate restano).
/// </summary>
public class SupporterImportService(
    IServiceScopeFactory scopeFactory,
    IHostApplicationLifetime lifetime,
    ILogger<SupporterImportService> logger)
{
    public const long MaxFileSize = 10L * 1024 * 1024;

    private const int MaxRows = 5000;
    private const int GeocodingAttempts = 2;

    /// <summary>Dopo questo numero di righe consecutive senza risposta si smette di interrogare il geocoder.</summary>
    private const int MaxGeocodingFailures = 3;

    private static readonly TimeSpan JobRetention = TimeSpan.FromHours(24);

    private readonly ConcurrentDictionary<Guid, Job> _jobs = new();

    /// <summary>Una sola importazione alla volta: le altre attendono il proprio turno.</summary>
    private readonly SemaphoreSlim _running = new(1, 1);

    private enum Column { Name, Email, Phone, Url, OtherOffer, OfferTags, OtherTags, Address }

    /// <summary>Intestazioni del modello, nell'ordine in cui vi compaiono.</summary>
    private static readonly IReadOnlyDictionary<Column, string> Headers = new Dictionary<Column, string>
    {
        [Column.Name] = "Nome",
        [Column.Email] = "Email",
        [Column.Phone] = "Telefono",
        [Column.Url] = "URL",
        [Column.OtherOffer] = "Note (Altro che offre)",
        [Column.OfferTags] = "Tag Offre",
        [Column.OtherTags] = "Tag Altri",
        [Column.Address] = "Indirizzo",
    };

    /// <summary>Riga del foglio con almeno una cella valorizzata.</summary>
    private sealed record SheetRow(int Number, IReadOnlyDictionary<Column, string> Values, IReadOnlyList<string> CellErrors);

    /// <summary>Avanzamento, aggiornato dall'importazione e letto dalle richieste di stato.</summary>
    private sealed class Job(int total, IEnumerable<SupporterImportLogEntry> headerWarnings)
    {
        private readonly Lock _lock = new();
        private readonly List<SupporterImportLogEntry> _log = [.. headerWarnings];
        private int _imported, _withWarnings, _skipped;
        private string? _error;

        public Guid Id { get; } = Guid.NewGuid();

        public DateTimeOffset? CompletedAt { get; private set; }

        public void AddRow(int row, bool skipped, IReadOnlyList<string> messages)
        {
            lock (_lock)
            {
                if (skipped) _skipped++;
                else if (messages.Count > 0) _withWarnings++;
                else _imported++;
                _log.AddRange(messages.Select(m => new SupporterImportLogEntry(row, skipped, m)));
            }
        }

        public void Complete(string? error = null)
        {
            lock (_lock)
            {
                _error = error;
                CompletedAt = DateTimeOffset.UtcNow;
            }
        }

        public SupporterImportStatus GetStatus()
        {
            lock (_lock)
            {
                var completed = CompletedAt is not null;
                return new SupporterImportStatus(Id, total, _imported + _withWarnings + _skipped,
                    _imported, _withWarnings, _skipped, completed, _error, completed ? _log.ToList() : null);
            }
        }
    }

    /// <summary>Legge il file e ne avvia l'importazione.</summary>
    /// <exception cref="SupporterImportException">Se il file non è leggibile o non è conforme al modello.</exception>
    public SupporterImportStatus Start(Stream file)
    {
        var (rows, headerWarnings) = ReadFile(file);

        foreach (var (id, old) in _jobs)
        {
            if (old.CompletedAt < DateTimeOffset.UtcNow - JobRetention)
                _jobs.TryRemove(id, out _);
        }

        var job = new Job(rows.Count, headerWarnings);
        _jobs[job.Id] = job;
        _ = Task.Run(() => RunAsync(job, rows, lifetime.ApplicationStopping));
        return job.GetStatus();
    }

    public SupporterImportStatus? GetStatus(Guid id) => _jobs.TryGetValue(id, out var job) ? job.GetStatus() : null;

    // ---------------------------------------------------------------- lettura del file

    private (List<SheetRow> Rows, List<SupporterImportLogEntry> HeaderWarnings) ReadFile(Stream file)
    {
        try
        {
            using var reader = ExcelReaderFactory.CreateOpenXmlReader(file);
            return ReadRows(reader);
        }
        catch (Exception ex) when (ex is not SupporterImportException)
        {
            // Un file danneggiato o di altro tipo può causare eccezioni di vario genere (zip, XML, formato).
            logger.LogWarning(ex, "File di importazione dei sostenitori non leggibile.");
            throw new SupporterImportException("Il file non è leggibile: verifica che sia un file Excel in formato XLSX, senza password.", ex);
        }
    }

    /// <summary>Legge il primo foglio: intestazioni nella prima riga, poi una riga per sostenitore. Le righe vuote sono ignorate.</summary>
    private static (List<SheetRow>, List<SupporterImportLogEntry>) ReadRows(IExcelDataReader reader)
    {
        if (!reader.Read())
            throw new SupporterImportException("Il file è vuoto.");

        // Le colonne si riconoscono dall'intestazione, quindi possono essere in un ordine diverso da quello del modello.
        var columns = new Dictionary<int, Column>();
        var warnings = new List<SupporterImportLogEntry>();
        for (var i = 0; i < reader.FieldCount; i++)
        {
            var title = CellText(reader, i);
            if (title is null)
                continue;
            if (FindColumn(title) is not { } column)
                warnings.Add(new(1, null, $"Colonna «{Shorten(title)}» non prevista dal modello: ignorata."));
            else if (columns.ContainsValue(column))
                warnings.Add(new(1, null, $"Colonna «{Shorten(title)}» ripetuta: è considerata solo la prima."));
            else
                columns.Add(i, column);
        }
        if (!columns.ContainsValue(Column.Name))
            throw new SupporterImportException("Nella riga 1 manca l'intestazione «Nome»: usa il modello scaricabile.");
        foreach (var (column, header) in Headers)
        {
            if (!columns.ContainsValue(column))
                warnings.Add(new(1, null, $"Manca la colonna «{header}»: il dato non è stato importato."));
        }

        var rows = new List<SheetRow>();
        while (reader.Read())
        {
            var values = new Dictionary<Column, string>();
            var errors = new List<string>();
            foreach (var (index, column) in columns)
            {
                if (index >= reader.FieldCount)
                    continue;
                if (reader.GetCellError(index) is not null)
                    errors.Add($"La cella «{Headers[column]}» contiene un errore di Excel: valore ignorato.");
                else if (CellText(reader, index) is { } text)
                    values[column] = text;
            }
            if (values.Count == 0 && errors.Count == 0)
                continue;
            if (rows.Count == MaxRows)
                throw new SupporterImportException($"Il file contiene più di {MaxRows} righe: suddividilo in più file.");
            // Depth è l'indice della riga nel foglio, a partire da 0 e comprese le righe vuote.
            rows.Add(new SheetRow(reader.Depth + 1, values, errors));
        }
        if (rows.Count == 0)
            throw new SupporterImportException("Il file non contiene righe da importare oltre alle intestazioni.");
        return (rows, warnings);
    }

    private static Column? FindColumn(string title)
    {
        var key = Simplify(title);
        foreach (var (column, header) in Headers)
        {
            if (Simplify(header) == key)
                return column;
        }
        return key switch
        {
            "note" or "altrocheoffre" => Column.OtherOffer,
            "offre" => Column.OfferTags,
            "altri" => Column.OtherTags,
            _ => null,
        };

        static string Simplify(string value) =>
            new(value.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
    }

    private static string? CellText(IExcelDataReader reader, int index)
    {
        // I numeri di telefono possono essere celle numeriche: niente notazione esponenziale.
        var text = reader.GetValue(index) switch
        {
            null => null,
            double number => number.ToString("0.##########", CultureInfo.InvariantCulture),
            IFormattable value => value.ToString(null, CultureInfo.GetCultureInfo("it-IT")),
            var value => value.ToString(),
        };
        return string.IsNullOrWhiteSpace(text) ? null : text.Trim();
    }

    // ---------------------------------------------------------------- importazione

    private async Task RunAsync(Job job, List<SheetRow> rows, CancellationToken cancellationToken)
    {
        try
        {
            await _running.WaitAsync(cancellationToken);
            try
            {
                var geocodingFailures = 0;
                foreach (var row in rows)
                {
                    var messages = new List<string>(row.CellErrors);
                    var saved = false;
                    try
                    {
                        // Un contesto per riga: un salvataggio fallito non compromette le righe successive.
                        await using var scope = scopeFactory.CreateAsyncScope();
                        (saved, geocodingFailures) = await ImportRowAsync(scope.ServiceProvider, row, messages, geocodingFailures, cancellationToken);
                    }
                    catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
                    {
                        logger.LogError(ex, "Importazione dei sostenitori: riga {Row} non salvata.", row.Number);
                        messages.Add("Errore durante il salvataggio: riga saltata.");
                    }
                    job.AddRow(row.Number, !saved, messages);
                }
            }
            finally
            {
                _running.Release();
            }
            job.Complete();
        }
        catch (Exception ex)
        {
            if (!cancellationToken.IsCancellationRequested)
                logger.LogError(ex, "Importazione dei sostenitori interrotta.");
            job.Complete("L'importazione è stata interrotta: le righe non ancora elaborate non sono state importate.");
        }
    }

    /// <summary>
    /// Importa una riga, aggiungendo a <paramref name="messages"/> i problemi riscontrati. L'unico dato indispensabile
    /// è il nome: gli altri, se non utilizzabili, vengono tralasciati.
    /// </summary>
    /// <returns>Se la riga è stata salvata, e il numero aggiornato di geolocalizzazioni consecutive senza risposta.</returns>
    private static async Task<(bool Saved, int GeocodingFailures)> ImportRowAsync(IServiceProvider services, SheetRow row,
        List<string> messages, int geocodingFailures, CancellationToken cancellationToken)
    {
        var dbContext = services.GetRequiredService<CapyDbContext>();

        var name = Truncate(SingleLine(row, Column.Name), 100, "Nome", messages);
        if (name is null)
        {
            messages.Add("Manca il nome, che è obbligatorio: riga saltata.");
            return (false, geocodingFailures);
        }

        var supporter = new Supporter
        {
            Name = name,
            Email = await ReadEmailAsync(dbContext, row, messages, cancellationToken),
            Phone = ReadPhone(row, messages),
            Url = ReadUrl(row, messages),
            OtherOffer = Truncate(row.Values.GetValueOrDefault(Column.OtherOffer), 2000, "Note", messages),
            Address = Truncate(SingleLine(row, Column.Address), 500, "Indirizzo", messages),
        };
        await AddTagsAsync(dbContext, supporter, row, Column.OfferTags, TagKind.OfferId, messages, cancellationToken);
        await AddTagsAsync(dbContext, supporter, row, Column.OtherTags, TagKind.OtherId, messages, cancellationToken);
        if (supporter.Address is not null)
        {
            geocodingFailures = await LocateAsync(services.GetRequiredService<IGeocodingService>(), supporter, messages,
                geocodingFailures, cancellationToken);
        }

        supporter.CreatedAt = DateTimeOffset.UtcNow;
        dbContext.Supporters.Add(supporter);
        await dbContext.SaveChangesAsync(cancellationToken);
        return (true, geocodingFailures);
    }

    private static async Task<string?> ReadEmailAsync(CapyDbContext dbContext, SheetRow row, List<string> messages, CancellationToken cancellationToken)
    {
        var email = SingleLine(row, Column.Email);
        if (email is null)
            return null;
        if (email.Length > 256 || !SupporterViewModel.IsValidEmail(email))
        {
            messages.Add($"Email «{Shorten(email)}» non valida: non importata.");
            return null;
        }

        var normalized = email.ToLower();
        var existing = await dbContext.Supporters
            .Where(s => s.Email != null && s.Email.ToLower() == normalized)
            .OrderBy(s => s.Id)
            .Select(s => s.Name)
            .FirstOrDefaultAsync(cancellationToken);
        if (existing is not null)
            messages.Add($"Email «{email}» già usata dal sostenitore «{existing}»: possibile duplicato.");
        return email;
    }

    private static string? ReadPhone(SheetRow row, List<string> messages)
    {
        var phone = SingleLine(row, Column.Phone);
        if (phone is null)
            return null;
        if (phone.Length > 50)
        {
            messages.Add($"Telefono «{Shorten(phone)}» troppo lungo (massimo 50 caratteri): non importato.");
            return null;
        }
        if (!SupporterViewModel.IsValidPhone(phone))
            messages.Add($"Telefono «{phone}» in un formato insolito: importato così com'è.");
        return phone;
    }

    private static string? ReadUrl(SheetRow row, List<string> messages)
    {
        var url = SingleLine(row, Column.Url);
        if (url is null)
            return null;
        if (url.Length <= 500 && SupporterViewModel.IsValidUrl(url))
            return url;

        // "www.esempio.it" è un indirizzo utilizzabile a cui manca solo il protocollo.
        var completed = "https://" + url;
        if (!url.Contains(':') && url.Contains('.') && completed.Length <= 500 && SupporterViewModel.IsValidUrl(completed))
        {
            messages.Add($"URL «{Shorten(url)}» senza protocollo: importato come «{Shorten(completed)}».");
            return completed;
        }
        messages.Add($"URL «{Shorten(url)}» non valido: non importato.");
        return null;
    }

    /// <summary>
    /// Assegna i tag della tipologia indicati nella cella. Quelli che non esistono vengono creati solo se la tipologia
    /// lo consente (<see cref="TagKind.FreeAdd"/>), come nel form di modifica.
    /// </summary>
    private static async Task AddTagsAsync(CapyDbContext dbContext, Supporter supporter, SheetRow row, Column column, int kindId,
        List<string> messages, CancellationToken cancellationToken)
    {
        var names = SupporterEditViewModel.ParseTagNames(row.Values.GetValueOrDefault(column));
        if (names.Count == 0)
            return;

        var kind = await dbContext.TagKinds.Include(k => k.Tags).FirstOrDefaultAsync(k => k.Id == kindId, cancellationToken);
        if (kind is null)
        {
            messages.Add($"La tipologia dei tag della colonna «{Headers[column]}» non esiste più: tag non assegnati.");
            return;
        }

        foreach (var name in names)
        {
            var tag = kind.Tags.FirstOrDefault(t => string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase));
            if (tag is null)
            {
                if (!kind.FreeAdd)
                {
                    messages.Add($"Tag «{Shorten(name)}» inesistente nella tipologia «{kind.Description}», che non consente di crearne: non assegnato.");
                    continue;
                }
                if (name.Length > SupporterEditViewModel.MaxTagNameLength)
                {
                    messages.Add($"Tag «{Shorten(name)}» troppo lungo (massimo {SupporterEditViewModel.MaxTagNameLength} caratteri): non assegnato.");
                    continue;
                }
                tag = new Tag { Name = name, TagKindId = kind.Id };
                kind.Tags.Add(tag);
            }
            supporter.Tags.Add(tag);
        }
    }

    /// <summary>
    /// Ricava posizione e regione dall'indirizzo. Se non è possibile il sostenitore resta senza posizione;
    /// fuori dall'Italia conserva la posizione ma non ha una regione.
    /// </summary>
    /// <returns>Numero aggiornato di geolocalizzazioni consecutive senza risposta.</returns>
    private static async Task<int> LocateAsync(IGeocodingService geocoder, Supporter supporter, List<string> messages,
        int failures, CancellationToken cancellationToken)
    {
        GeocodingResult? place = null;
        var answered = false;
        for (var attempt = 0; attempt < GeocodingAttempts && !answered && failures < MaxGeocodingFailures; attempt++)
        {
            try
            {
                place = await geocoder.GeocodeAsync(supporter.Address!, cancellationToken);
                answered = true;
            }
            catch (GeocodingUnavailableException)
            {
                // Si riprova; esauriti i tentativi la riga viene importata senza posizione.
            }
        }

        if (!answered)
        {
            messages.Add("Servizio di geolocalizzazione non disponibile: importato senza posizione né regione.");
            return failures + 1;
        }
        if (place is null)
        {
            messages.Add($"Indirizzo «{Shorten(supporter.Address!)}» non trovato: importato senza posizione né regione.");
            return 0;
        }

        supporter.Latitude = supporter.GeocodedLatitude = place.Latitude;
        supporter.Longitude = supporter.GeocodedLongitude = place.Longitude;
        if (OsmTypes.Normalize(place.OsmType) is { } osmType && place.OsmId > 0)
        {
            supporter.OsmType = osmType;
            supporter.OsmId = place.OsmId;
        }
        supporter.RegionId = ItalianRegions.Find(place.RegionCode, place.State)?.Id;
        if (supporter.RegionId is null)
            messages.Add($"Indirizzo fuori dall'Italia (trovato: «{Shorten(place.DisplayName)}»): importato senza regione.");
        return 0;
    }

    // ---------------------------------------------------------------- utilità

    /// <summary>Valore della cella con spazi e a capo ridotti a uno spazio.</summary>
    private static string? SingleLine(SheetRow row, Column column) =>
        row.Values.TryGetValue(column, out var value)
            ? string.Join(' ', value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            : null;

    private static string? Truncate(string? value, int maxLength, string field, List<string> messages)
    {
        if (value is null || value.Length <= maxLength)
            return value;
        messages.Add($"{field}: testo troppo lungo, troncato a {maxLength} caratteri.");
        return Cut(value, maxLength);
    }

    /// <summary>Valore abbreviato per i messaggi.</summary>
    private static string Shorten(string value) => value.Length <= 120 ? value : Cut(value, 120) + "…";

    // Non separa le coppie di surrogati (es. emoji).
    private static string Cut(string value, int length) =>
        value[..(char.IsHighSurrogate(value[length - 1]) ? length - 1 : length)].TrimEnd();
}
