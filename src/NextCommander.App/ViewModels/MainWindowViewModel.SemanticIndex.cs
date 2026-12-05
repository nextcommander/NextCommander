using NextCommander.Core.Search;

namespace NextCommander.App.ViewModels;

/// <summary>
/// The search by meaning's background index (user's request, 5 December 2026): while the AI features and the setting are
/// on, the chosen folders are indexed a minute after the start and again every 15 minutes, by a service on this computer.
/// </summary>
public sealed partial class MainWindowViewModel
{
    private CancellationTokenSource? _semanticCts;
    private string? _semanticConfiguration;

    /// <summary>How long after the start (or a change of the settings) the first round begins (tests: zero).</summary>
    public TimeSpan SemanticStartDelay { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>The pause between two rounds.</summary>
    public TimeSpan SemanticInterval { get; set; } = TimeSpan.FromMinutes(15);

    /// <summary>The running loop (tests wait for it).</summary>
    public Task? SemanticIndexing { get; private set; }

    /// <summary>The folders of the background index.</summary>
    public IReadOnlyList<string> SemanticRoots => SemanticIndexer.Roots(_settings.AiSemanticFolders);

    /// <summary>Starts, restarts (other folders or service) or stops the background index as the settings say.</summary>
    public void ApplySemanticIndexing()
    {
        var configuration = _settings.AiEnabled && _settings.AiSemanticBackground
            ? string.Join("|", SemanticRoots) + "#" + _settings.AiEmbeddingService + "#" + _settings.AiEmbeddingUrl + "#" + _settings.AiEmbeddingModel
            : null;
        if (configuration == _semanticConfiguration)
        {
            return;
        }
        _semanticConfiguration = configuration;
        _semanticCts?.Cancel();
        _semanticCts = null;
        if (configuration is null)
        {
            return;
        }
        var cts = new CancellationTokenSource();
        _semanticCts = cts;
        SemanticIndexing = SemanticLoopAsync(cts.Token);
    }

    /// <summary>Stops the background index (on exit).</summary>
    public void StopSemanticIndexing()
    {
        _semanticCts?.Cancel();
        _semanticCts = null;
        _semanticConfiguration = null;
    }

    private async Task SemanticLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(SemanticStartDelay, cancellationToken);
            while (!cancellationToken.IsCancellationRequested)
            {
                await Ai.IndexInBackgroundAsync(SemanticRoots, FileIndexes.Local,
                    (entry, token) => SemanticIndex.ReadTextAsync(_registry.Resolve(entry.Path), entry, token), cancellationToken);
                await Task.Delay(SemanticInterval, cancellationToken);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }
}
