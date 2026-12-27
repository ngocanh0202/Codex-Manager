using System.Text;

namespace Cxm.Core.Storage;

/// <summary>Replaces files so that readers and crashes only ever see the old or the new content.</summary>
internal static class AtomicFile
{
    public static void WriteText(string path, string content) => Write(path, Encoding.UTF8.GetBytes(content));

    public static void Copy(string source, string destination) => Write(destination, File.ReadAllBytes(source));

    public static void Write(string path, byte[] content)
    {
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(content);
                stream.Flush(flushToDisk: true);
            }
            Replace(temporary, path);
        }
        finally { File.Delete(temporary); }
    }

    // Codex or an antivirus may hold the file for an instant.
    private static void Replace(string source, string destination)
    {
        for (var attempt = 1; ; attempt++)
        {
            try { File.Move(source, destination, overwrite: true); return; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException && attempt < 10) { Thread.Sleep(50); }
        }
    }
}
