namespace NextCommander.Core.Text;

/// <summary>
/// A seekable copy of a stream that cannot seek (a file in an archive or on a server): in memory up to a limit, beyond it
/// in a temp file deleted when the copy is closed (memory audit, 3 December 2026: a whole file was copied into memory to
/// be read twice, however big it was).
/// </summary>
public static class SpooledCopy
{
    /// <summary>The most kept in memory before the copy goes to a temp file.</summary>
    public const int DefaultMemoryLimit = 16 * 1024 * 1024;

    /// <summary>Copies <paramref name="source"/> to its end and returns the copy at position 0 (the caller disposes it).</summary>
    public static async Task<Stream> CopyAsync(Stream source, CancellationToken cancellationToken, int memoryLimit = DefaultMemoryLimit)
    {
        var memory = new MemoryStream();
        var buffer = new byte[81920];
        int read;
        while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (memory.Length + read > memoryLimit)
            {
                // too big for memory: what came so far and the rest into a temp file
                var file = new FileStream(Path.Combine(NextCommander.Core.Config.PrivateTemp.Root, "nc-spool-" + Guid.NewGuid().ToString("N") + ".tmp"),
                    FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
                try
                {
                    memory.Position = 0;
                    await memory.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
                    await memory.DisposeAsync().ConfigureAwait(false);
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    await source.CopyToAsync(file, cancellationToken).ConfigureAwait(false);
                    file.Position = 0;
                    return file;
                }
                catch
                {
                    await file.DisposeAsync().ConfigureAwait(false);
                    throw;
                }
            }
            memory.Write(buffer, 0, read);
        }
        memory.Position = 0;
        return memory;
    }
}
