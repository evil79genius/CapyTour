using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Services;

/// <summary>
/// Immagini della home, conservate in <c>wwwroot/img</c>. L'editor le invia incorporate nell'HTML (data URI):
/// al salvataggio diventano file, e quelli non più usati vengono eliminati.
/// Usato solo da <see cref="HomePageStore"/>, che ne serializza le chiamate.
/// </summary>
public partial class HomePageImages(IWebHostEnvironment environment, ILogger<HomePageImages> logger)
{
    private readonly string folder = Path.Combine(environment.WebRootPath, "img");

    /// <summary>Salva come file le immagini incorporate nell'HTML e restituisce l'HTML che punta a quei file.</summary>
    /// <exception cref="InvalidDataException">Un'immagine non è valida o è di un formato non ammesso.</exception>
    public async Task<string> ExtractAsync(string html, CancellationToken cancellationToken)
    {
        // Il nome deriva dal contenuto: la stessa immagine usata più volte occupa un solo file.
        var images = new Dictionary<string, byte[]>();
        html = EmbeddedImage().Replace(html, match =>
        {
            var content = Decode(match.Groups["data"].Value);
            var name = Convert.ToHexStringLower(SHA256.HashData(content))[..32] + GetExtension(content);
            images[name] = content;
            return "/img/" + name;
        });

        if (images.Count > 0)
            Directory.CreateDirectory(folder);
        foreach (var (name, content) in images)
        {
            var path = Path.Combine(folder, name);
            if (!File.Exists(path))
                await AtomicFile.WriteAsync(path, content, cancellationToken);
        }
        return html;
    }

    /// <summary>
    /// Elimina le immagini non presenti nell'HTML. Riguarda solo i file con un nome assegnato da <see cref="ExtractAsync"/>;
    /// un file che non si riesce a eliminare viene ritentato al salvataggio successivo.
    /// </summary>
    public void DeleteUnreferenced(string html)
    {
        if (!Directory.Exists(folder))
            return;

        foreach (var path in Directory.EnumerateFiles(folder))
        {
            var name = Path.GetFileName(path);
            if (!ImageName().IsMatch(name) || html.Contains(name, StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(ex, "Impossibile eliminare l'immagine non più usata {Path}.", path);
            }
        }
    }

    private static byte[] Decode(string base64)
    {
        try
        {
            return Convert.FromBase64String(base64);
        }
        catch (FormatException ex)
        {
            throw new InvalidDataException("Un'immagine non è valida.", ex);
        }
    }

    /// <summary>
    /// Estensione in base al contenuto effettivo, senza fidarsi del tipo dichiarato.
    /// SVG è escluso di proposito: può contenere script.
    /// </summary>
    private static string GetExtension(ReadOnlySpan<byte> content)
    {
        if (content.StartsWith((ReadOnlySpan<byte>)[0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]))
            return ".png";
        if (content.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF]))
            return ".jpg";
        if (content.StartsWith("GIF87a"u8) || content.StartsWith("GIF89a"u8))
            return ".gif";
        if (content.Length >= 12 && content.StartsWith("RIFF"u8) && content[8..].StartsWith("WEBP"u8))
            return ".webp";
        throw new InvalidDataException("Formato di immagine non ammesso: usare PNG, JPEG, GIF o WebP.");
    }

    [GeneratedRegex("""(?<=\ssrc=")data:image/[^;,"]+;base64,(?<data>[^"]*)(?=")""", RegexOptions.IgnoreCase)]
    private static partial Regex EmbeddedImage();

    [GeneratedRegex(@"^[0-9a-f]{32}\.(png|jpg|gif|webp)$")]
    private static partial Regex ImageName();
}
