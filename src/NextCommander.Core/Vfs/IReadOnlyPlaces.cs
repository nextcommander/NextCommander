namespace NextCommander.Core.Vfs;

/// <summary>
/// A provider some of whose places cannot be changed although it can write elsewhere (an archive provider: zip can be
/// changed, 7z / rar / tar / iso / split archives cannot).
/// </summary>
public interface IReadOnlyPlaces
{
    /// <summary>Why <paramref name="path"/> cannot be changed; null when it can. Answers without reading anything.</summary>
    string? ReadOnlyReason(VfsPath path);
}

public static class ReadOnlyPlaces
{
    /// <summary>Why nothing can be written at <paramref name="path"/>; null when it can (as far as the provider tells).</summary>
    public static string? ReasonFor(ProviderRegistry registry, VfsPath path)
    {
        IFileSystemProvider provider;
        try
        {
            provider = registry.Resolve(path);
        }
        catch (Exception ex) when (ex is NotSupportedException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
        if (provider is IReadOnlyPlaces places && places.ReadOnlyReason(path) is { } reason)
        {
            return reason;
        }
        return provider.Capabilities.HasFlag(ProviderCapabilities.Write) ? null : "This place is read-only.";
    }
}
