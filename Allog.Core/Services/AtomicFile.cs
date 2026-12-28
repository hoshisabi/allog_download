namespace Adventure_League_Log_Downloader.Services;

/// <summary>
/// Writes a file in one step: the content goes to a temporary file next to it, which replaces the target only once
/// it is complete. If writing fails or is cancelled, an existing file keeps its old content and no partial file is left.
/// </summary>
internal static class AtomicFile
{
    public static async Task WriteAsync(string path, Func<Stream, Task> write)
    {
        var temp = path + ".tmp";
        try
        {
            await using (var fs = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                await write(fs);
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(temp); }
            catch { /* report the original failure */ }
            throw;
        }
    }
}
