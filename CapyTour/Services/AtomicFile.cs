using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace CapyTour.Services;

public static class AtomicFile
{
    /// <summary>
    /// Scrive o sovrascrive un file passando da uno temporaneo poi rinominato, così un'interruzione
    /// a metà scrittura non lascia un file incompleto. Non adatto a scritture concorrenti dello stesso file.
    /// </summary>
    public static async Task WriteAsync(string path, byte[] content, CancellationToken cancellationToken)
    {
        var temporaryPath = path + ".tmp";
        try
        {
            await File.WriteAllBytesAsync(temporaryPath, content, cancellationToken);
            File.Move(temporaryPath, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporaryPath);
        }
    }
}
