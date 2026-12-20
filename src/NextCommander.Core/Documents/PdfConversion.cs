using System.Diagnostics;
using System.Text;

namespace NextCommander.Core.Documents;

/// <summary>Where Convert to PDF puts the PDFs.</summary>
public enum PdfTarget
{
    /// <summary>Into one folder (the other panel's).</summary>
    Folder,

    /// <summary>Beside each document.</summary>
    NextToEach,
}

/// <summary>What Convert to PDF does when the PDF's name is taken.</summary>
public enum PdfExisting
{
    Skip,
    Overwrite,

    /// <summary>"name (2).pdf" ...</summary>
    NewName,
}

/// <summary>How a run of LibreOffice ended.</summary>
/// <param name="ExitCode">The exit code (-1 when it timed out).</param>
/// <param name="Errors">What it wrote to its error output.</param>
/// <param name="TimedOut">Stopped after its time.</param>
public sealed record OfficeRun(int ExitCode, string Errors, bool TimedOut);

/// <summary>Runs soffice (the real program, or a fake one in tests).</summary>
public interface IOfficeRunner
{
    Task<OfficeRun> RunAsync(string program, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken);
}

/// <summary>
/// Convert to PDF (user's request, 20 December 2026): which documents LibreOffice turns into PDFs, the command line of a
/// conversion (a profile of its own, so a LibreOffice window that is open does not take the request) and the names of
/// the PDFs.
/// </summary>
public static class PdfConversion
{
    /// <summary>The extensions offered: what LibreOffice reads as a text, spreadsheet, presentation or drawing.</summary>
    public static IReadOnlySet<string> Extensions { get; } = new HashSet<string>(LibreOffice.Extensions.Concat(
    [
        "docx", "docm", "dotx", "dotm", "xlsx", "xlsm", "xltx", "xltm", "pptx", "pptm", "ppsx", "potx",
        "odt", "ott", "ods", "ots", "odp", "otp", "rtf", "txt", "csv", "tsv", "htm", "html", "xhtml",
    ]), StringComparer.OrdinalIgnoreCase);

    /// <summary>How many documents one soffice call converts at most.</summary>
    public const int BatchSize = 10;

    /// <summary>The time each document of a call may take.</summary>
    public static readonly TimeSpan TimeoutPerFile = TimeSpan.FromMinutes(2);

    /// <summary>The runner of real programs.</summary>
    public static IOfficeRunner ProcessRunner { get; } = new ProcessOfficeRunner();

    /// <summary>The document can be converted (by its extension; not a PDF).</summary>
    public static bool CanConvert(string name) =>
        Path.GetExtension(name) is { Length: > 1 } extension && Extensions.Contains(extension[1..]);

    /// <summary>The name of the PDF LibreOffice writes for <paramref name="name"/>: the name without its last extension + ".pdf".</summary>
    public static string OutputName(string name) => Path.GetFileNameWithoutExtension(name) + ".pdf";

    /// <summary>The folder of the conversions' own LibreOffice profile.</summary>
    public static string ProfileFolder => Path.Combine(Config.PrivateTemp.Root, "NextCommander-topdf", "profile");

    /// <summary>soffice's arguments converting <paramref name="files"/> into <paramref name="outputFolder"/>.</summary>
    public static IReadOnlyList<string> Arguments(string profileFolder, string outputFolder, IEnumerable<string> files) =>
    [
        "-env:UserInstallation=" + new Uri(Path.TrimEndingDirectorySeparator(profileFolder) + Path.DirectorySeparatorChar).AbsoluteUri,
        "--headless", "--invisible", "--norestore", "--nologo", "--nodefault", "--nolockcheck",
        "--convert-to", "pdf", "--outdir", outputFolder, .. files,
    ];

    /// <summary>
    /// Splits the documents into calls of at most <see cref="BatchSize"/> whose PDF names differ (LibreOffice would
    /// write "a.pdf" of a.doc and a.docx over each other), keeping their order.
    /// </summary>
    public static IReadOnlyList<IReadOnlyList<T>> Batches<T>(IEnumerable<T> items, Func<T, string> nameOf, int size = BatchSize)
    {
        var batches = new List<(List<T> Items, HashSet<string> Names)>();
        foreach (var item in items)
        {
            var output = OutputName(nameOf(item));
            var batch = batches.FirstOrDefault(b => b.Items.Count < size && !b.Names.Contains(output));
            if (batch.Items is null)
            {
                batch = ([], new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                batches.Add(batch);
            }
            batch.Items.Add(item);
            batch.Names.Add(output);
        }
        return [.. batches.Select(b => (IReadOnlyList<T>)b.Items)];
    }

    /// <summary>The reason a document gave no PDF, for the error message.</summary>
    public static string FailureText(OfficeRun run)
    {
        if (run.TimedOut)
        {
            return "LibreOffice did not convert the file in time.";
        }
        var reason = run.Errors.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .FirstOrDefault(l => !l.StartsWith("convert ", StringComparison.Ordinal) && !l.StartsWith("Warning", StringComparison.OrdinalIgnoreCase));
        return "LibreOffice could not convert the file" + (reason is { Length: > 0 } ? ": " + reason : ".");
    }

    private sealed class ProcessOfficeRunner : IOfficeRunner
    {
        public async Task<OfficeRun> RunAsync(string program, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken cancellationToken)
        {
            var start = new ProcessStartInfo(program)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (var argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }
            using var process = Process.Start(start) ?? throw new IOException("LibreOffice did not start.");
            process.StandardInput.Close();
            var output = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
            var errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(timeout);
            try
            {
                await process.WaitForExitAsync(limit.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    process.Kill(entireProcessTree: true);
                }
                catch (InvalidOperationException)
                {
                }
                cancellationToken.ThrowIfCancellationRequested();
                return new OfficeRun(-1, string.Empty, TimedOut: true);
            }
            await Task.WhenAll(output, errors).ConfigureAwait(false);
            return new OfficeRun(process.ExitCode, await errors.ConfigureAwait(false), TimedOut: false);
        }
    }
}
