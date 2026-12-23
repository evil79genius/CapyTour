using CapyData.Models;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using System;
using System.ComponentModel.DataAnnotations;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Services;

/// <summary>Configurazione della home personalizzabile (sezione "HomePage").</summary>
public class HomePageOptions
{
    public const string SectionName = "HomePage";

    /// <summary>
    /// File HTML con il contenuto della home. Se relativo, è riferito alla cartella dell'applicazione.
    /// L'applicazione deve poter scrivere nella cartella che lo contiene, che viene creata se manca.
    /// </summary>
    [Required]
    public string FilePath { get; set; } = "";
}

/// <summary>
/// Lettura e scrittura del contenuto della home, conservato in <see cref="HomePageOptions.FilePath"/>.
/// Va registrato come singleton: è l'unico a modificare il file e ne mantiene il contenuto in memoria,
/// quindi le modifiche fatte al file dall'esterno si vedono solo al riavvio dell'applicazione.
/// </summary>
public partial class HomePageStore(IOptions<HomePageOptions> options, IHostEnvironment environment, HomePageImages images)
{
    /// <summary>Contenuto usato quando il file non esiste.</summary>
    private const string DefaultHtml = "<h1>Calendario eventi</h1>\n\n{{calendar}}";

    /// <summary>
    /// HTML che prende il posto del tag <c>{{calendar}}</c>. Gli eventi li carica public-calendar.js,
    /// che trova questi elementi tramite i loro id.
    /// </summary>
    private static readonly string CalendarHtml = $"""
        <div class="d-flex flex-wrap align-items-center gap-2 mb-2">
            <div class="btn-group" role="group" aria-label="Spostamento nel calendario">
                <button type="button" class="btn btn-outline-secondary" id="calendar-prev" aria-label="Mese precedente">‹</button>
                <button type="button" class="btn btn-outline-secondary" id="calendar-today">Oggi</button>
                <button type="button" class="btn btn-outline-secondary" id="calendar-next" aria-label="Mese successivo">›</button>
            </div>
            <h2 class="h5 mb-0" id="calendar-title" aria-live="polite"></h2>
            <select class="form-select w-auto ms-md-auto" id="calendar-region" aria-label="Filtra per regione" autocomplete="off">
                <option value="">tutte le regioni</option>
                {string.Concat(ItalianRegions.All.OrderBy(r => r.Name).Select(r =>
                    $"<option value=\"{r.Id}\">{WebUtility.HtmlEncode(r.Name)}</option>"))}
            </select>
        </div>

        <div id="calendar-status" class="small text-muted mb-2" role="status" aria-live="polite">Caricamento…</div>
        <div id="calendar" class="visits-calendar vc-view-month"></div>
        """;

    private readonly string filePath = Path.GetFullPath(options.Value.FilePath, environment.ContentRootPath);

    /// <summary>
    /// Serializza il caricamento e i salvataggi: una lettura iniziata prima di un salvataggio
    /// non deve rimettere in cache il contenuto vecchio.
    /// </summary>
    private readonly SemaphoreSlim fileLock = new(1, 1);

    /// <summary>Contenuto della home, <c>null</c> finché non viene letto la prima volta.</summary>
    private volatile string? cachedHtml;

    /// <summary>HTML della home così come è stato salvato, con l'eventuale tag <c>{{calendar}}</c>.</summary>
    public async Task<string> ReadAsync(CancellationToken cancellationToken)
    {
        if (cachedHtml is { } html)
            return html;

        await fileLock.WaitAsync(cancellationToken);
        try
        {
            return cachedHtml ??= await LoadAsync(cancellationToken);
        }
        finally
        {
            fileLock.Release();
        }
    }

    private async Task<string> LoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            return await File.ReadAllTextAsync(filePath, cancellationToken);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return DefaultHtml;
        }
    }

    /// <summary>
    /// Sovrascrive il contenuto della home, salvando come file le immagini incorporate ed eliminando
    /// quelle non più usate. La cache si aggiorna solo a scrittura riuscita.
    /// </summary>
    /// <exception cref="InvalidDataException">Un'immagine non è valida o è di un formato non ammesso.</exception>
    public async Task SaveAsync(string html, CancellationToken cancellationToken)
    {
        await fileLock.WaitAsync(cancellationToken);
        try
        {
            html = await images.ExtractAsync(html, cancellationToken);
            Directory.CreateDirectory(Path.GetDirectoryName(filePath)!);
            await AtomicFile.WriteAsync(filePath, Encoding.UTF8.GetBytes(html), cancellationToken);
            cachedHtml = html;
            images.DeleteUnreferenced(html);
        }
        finally
        {
            fileLock.Release();
        }
    }

    /// <summary>
    /// Sostituisce il tag <c>{{calendar}}</c> con il calendario. Solo il primo: gli elementi del calendario hanno un id,
    /// quindi può comparire una volta sola.
    /// </summary>
    public static string InsertCalendar(string html) => CalendarTag().Replace(html, _ => CalendarHtml, 1);

    /// <summary>
    /// Il tag, insieme al paragrafo che l'editor gli crea attorno quando è da solo su una riga:
    /// un &lt;p&gt; non può contenere i &lt;div&gt; del calendario.
    /// </summary>
    [GeneratedRegex(@"<p(?:\s[^>]*)?>(?:\s|&nbsp;)*\{\{calendar\}\}(?:\s|&nbsp;)*</p>|\{\{calendar\}\}", RegexOptions.IgnoreCase)]
    private static partial Regex CalendarTag();
}
