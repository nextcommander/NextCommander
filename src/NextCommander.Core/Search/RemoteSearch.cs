using System.Buffers;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using NextCommander.Core.Matching;
using NextCommander.Core.Vfs;

namespace NextCommander.Core.Search;

/// <summary>
/// A provider whose server can run the search itself (SFTP, SCP: <c>find</c> and <c>grep</c> on an exec channel), so
/// Find files neither lists every folder over the network nor downloads files to look into them.
/// </summary>
public interface IRemoteSearch
{
    /// <summary>False when the server is known to have no <c>find</c> (then the folders are walked).</summary>
    bool CanSearchOnServer(VfsPath root);

    /// <summary>
    /// The items below <paramref name="root"/> that may match <paramref name="options"/>, as the server finds them. The
    /// server narrows by what it can (name masks, excluded folders, depth, kind, size, dates, hidden folders, links, the
    /// text inside); every match is checked again here with every criterion, so the server only has to give a superset.
    /// A match whose <see cref="RemoteSearchMatch.ContentChecked"/> is false still has to be read for the text.
    /// <paramref name="progress"/> gets one report at the end (folders the server could not read, other errors).
    /// </summary>
    /// <exception cref="RemoteSearchUnavailableException">The server cannot run the search (no find, no exec channel):
    /// raised before the first match, the folders are walked instead.</exception>
    IAsyncEnumerable<RemoteSearchMatch> SearchAsync(VfsPath root, SearchOptions options, IProgress<RemoteSearchReport>? progress,
        CancellationToken cancellationToken);
}

/// <summary>An item the server found; <see cref="ContentChecked"/>: the server's grep already decided the text.</summary>
public sealed record RemoteSearchMatch(VfsEntry Entry, bool ContentChecked);

/// <summary>The end of a search on the server: folders it could not read ("Permission denied"), other error lines.</summary>
public sealed record RemoteSearchReport(int Denied, string? Error, IReadOnlyDictionary<string, ContentHit>? Hits = null);

/// <summary>The server cannot search (it has no find, or runs no commands): the folders are walked instead.</summary>
public sealed class RemoteSearchUnavailableException(string message, Exception? inner = null) : IOException(message, inner);

/// <summary>What the server's tools can do, asked once per server by <see cref="RemoteFind.ProbeCommand"/>.</summary>
public sealed record RemoteFindTools(bool HasFind, bool GnuFind, bool HasGrep, bool GrepSkipsBinary, bool GnuGrep)
{
    /// <summary>GNU find and grep (a usual Linux server).</summary>
    public static RemoteFindTools Gnu { get; } = new(true, true, true, true, true);

    /// <summary>BSD (macOS) or BusyBox: no <c>-printf</c>, each item described by stat.</summary>
    public static RemoteFindTools Portable { get; } = new(true, false, true, false, false);
}

/// <summary>
/// The command a search runs on the server; <see cref="ContentOnServer"/>: grep decides the text there, except for files
/// with one of <see cref="LocalContentExtensions"/> (Office documents, whose text is inside a zip), which are let through
/// and read here.
/// </summary>
public sealed record RemoteFindPlan(string Command, bool ContentOnServer, IReadOnlySet<string> LocalContentExtensions);

/// <summary>One item of the server's output.</summary>
public readonly record struct RemoteFindRecord(string Path, bool IsDirectory, bool IsLink, long Size, DateTime Modified);

/// <summary>
/// Find files on a POSIX server: one <c>find</c> command built from <see cref="SearchOptions"/> and its output read.
/// <para>
/// The command narrows by what POSIX find does the same way as the program: <c>-iname</c> for simple name masks
/// (<c>*</c>, <c>?</c> and plain ASCII letters; anything else is left to the check here), <c>-prune</c> for excluded
/// folders ("| obj\") and, with "Do not enter hidden folders", for hidden ones (the folder itself still listed),
/// <c>-mindepth</c> / <c>-maxdepth</c>, <c>-L</c> for "Follow links", the kind, <c>-size</c> in bytes and
/// <c>-mmin</c> with a day to spare (the server's clock may differ: the exact dates are checked here). Links always pass
/// the size and date tests (the program describes a link by itself, find by its target under -L). Every item it prints is
/// checked again here by every criterion (attributes, regular expressions for names, the exact dates).
/// </para>
/// <para>
/// The text inside is searched by grep as a test of find (<c>-exec grep -q ... {} \;</c>; "not containing": grep's
/// status 1, so an unreadable file is never listed), which keeps each item's size and time in the same pass and works
/// with BusyBox too: <c>-F</c> for plain text, <c>-E</c> for a regular expression (translated: <c>\d</c>; <c>\w</c>,
/// <c>\s</c>, <c>\b</c> only with GNU grep; anything else, lookarounds, lazy quantifiers, escapes in brackets, and the
/// file is read here instead), <c>-i</c>, <c>-w</c>, <c>-I</c> for "Skip binary files" where grep has it. grep reads
/// plain bytes: the text is found as UTF-8, not in UTF-16 or ANSI files, and the case of non-ASCII letters follows the
/// server's locale. Office documents are let through and read here (their text is zipped).
/// </para>
/// Output: GNU find's <c>-printf '%Y/%y/%s/%T@/%p\0'</c>; elsewhere (BSD, BusyBox) a small shell loop over
/// <c>-exec sh -c ... {} +</c> with the stat of <see cref="PosixShell"/> (<c>d/size/mtime/type/path\0</c>). Every
/// record ends with a NUL, so names with spaces, quotes or line breaks come through. Every word the user typed is in
/// single quotes (<see cref="PosixShell.Quote"/>).
/// </summary>
public static class RemoteFind
{
    /// <summary>One round trip telling what the server has (lines: find, gnufind, grep, grepbinary, gnugrep).</summary>
    public const string ProbeCommand =
        "command -v find >/dev/null 2>&1 && echo find; " +
        "find / -maxdepth 0 -printf 'gnufind\\n' 2>/dev/null; " +
        "command -v grep >/dev/null 2>&1 && echo grep; " +
        "echo a | grep -q -I -e a 2>/dev/null && echo grepbinary; " +
        "grep --version 2>/dev/null | grep -q 'GNU grep' && echo gnugrep; " +
        "exit 0";

    /// <summary>The slack of the date tests on the server, whose clock may not be this computer's.</summary>
    public static TimeSpan DateSlack { get; } = TimeSpan.FromDays(1);

    public static RemoteFindTools ParseProbe(string output)
    {
        var lines = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToHashSet(StringComparer.Ordinal);
        return new RemoteFindTools(lines.Contains("find"), lines.Contains("gnufind"), lines.Contains("grep"), lines.Contains("grepbinary"),
            lines.Contains("gnugrep"));
    }

    /// <summary>The command searching below <paramref name="root"/> (an absolute path on the server).</summary>
    public static RemoteFindPlan Plan(string root, SearchOptions options, RemoteFindTools tools, DateTime now)
    {
        root = root.Length > 1 ? root.TrimEnd('/') : root;
        if (root.Length == 0)
        {
            root = "/";
        }
        var words = new List<string> { "find" };
        if (options.FollowLinks)
        {
            words.Add("-L");
        }
        words.Add(PosixShell.Quote(root));
        words.Add("-mindepth 1");
        if (options.MaxDepth >= 0)
        {
            words.Add("-maxdepth " + (options.MaxDepth + 1).ToString(CultureInfo.InvariantCulture));
        }

        var mask = options.NameIsRegex ? null : WildcardMatcher.Parse(options.NameMask);
        if (mask is not null && mask.DirectoryExcludes.Count > 0 && mask.DirectoryExcludes.All(IsSimpleGlob))
        {
            // excluded subtrees: neither entered nor listed, as the walk does
            words.Add($"\\( -type d {Names(mask.DirectoryExcludes)} -prune \\) -o");
        }

        var tests = new List<string>();
        if (options.SkipHiddenDirectories)
        {
            // a hidden folder is still a result, only not entered
            tests.Add("\\( ! -type d -o ! -name '.*' -o -prune \\)");
        }
        var content = !string.IsNullOrEmpty(options.ContainingText);
        if (options.Kind == SearchItemKind.Files || content)
        {
            tests.Add("! -type d");
        }
        else if (options.Kind == SearchItemKind.Directories)
        {
            tests.Add("\\( -type d -o -type l \\)");
        }
        if (mask is not null && !mask.HasDirectoryIncludes && mask.FileIncludes.Count > 0
            && !mask.FileIncludes.Any(g => g is "*" or "*.*") && mask.FileIncludes.All(IsSimpleGlob))
        {
            // without folder patterns the file patterns apply to folders too ("*proj*" finds folders)
            tests.Add(Names(mask.FileIncludes));
        }
        var size = new List<string>();
        if (options.MinSize is > 0 and var min)
        {
            size.Add($"-size +{(min - 1).ToString(CultureInfo.InvariantCulture)}c");
        }
        if (options.MaxSize is >= 0 and var max)
        {
            size.Add($"-size -{(max + 1).ToString(CultureInfo.InvariantCulture)}c");
        }
        if (size.Count > 0)
        {
            tests.Add($"\\( -type d -o -type l -o {string.Join(' ', size)} \\)");
        }
        var dates = new List<string>();
        if (options.ModifiedAfter is { } after && (now - after + DateSlack).TotalMinutes is var newer && newer > 0)
        {
            dates.Add("-mmin -" + ((long)Math.Ceiling(newer) + 1).ToString(CultureInfo.InvariantCulture));
        }
        if (options.ModifiedBefore is { } before && (now - before - DateSlack).TotalMinutes is var older && older > 2)
        {
            dates.Add("-mmin +" + ((long)Math.Floor(older) - 1).ToString(CultureInfo.InvariantCulture));
        }
        if (dates.Count > 0)
        {
            tests.Add($"\\( -type l -o {string.Join(' ', dates)} \\)");
        }

        var contentOnServer = false;
        IReadOnlySet<string> localExtensions = new HashSet<string>();
        if (content && Grep(options, tools) is { } grep)
        {
            contentOnServer = true;
            if (options.OfficeDocuments)
            {
                // their text is zipped: let them through, read here
                localExtensions = OfficeText.Extensions;
                var office = string.Join(" -o ", OfficeText.Extensions.Order(StringComparer.Ordinal).Select(e => "-iname " + PosixShell.Quote("*." + e)));
                tests.Add($"\\( {office} -o {grep} \\)");
            }
            else
            {
                tests.Add(grep);
            }
        }

        var print = tools.GnuFind
            ? "-printf '%Y/%y/%s/%T@/%p\\0'"
            : "-exec sh -c " + PosixShell.Quote(
                "for f; do if [ -d \"$f\" ]; then d=1; else d=0; fi; printf '%s/' \"$d\"; " +
                $"{{ {PosixShell.StatFormat}; }} | tr -d '\\n'; printf '/%s\\000' \"$f\"; done") + " sh {} +";
        words.Add(tests.Count > 0 ? $"\\( {string.Join(' ', tests)} {print} \\)" : print);
        return new RemoteFindPlan(string.Join(' ', words), contentOnServer, localExtensions);
    }

    /// <summary>"( -iname 'a' -o -iname 'b' )".</summary>
    private static string Names(IReadOnlyList<string> globs) =>
        globs.Count == 1 ? "-iname " + PosixShell.Quote(globs[0])
            : "\\( " + string.Join(" -o ", globs.Select(g => "-iname " + PosixShell.Quote(g))) + " \\)";

    /// <summary>
    /// A mask find matches as the program does: only * and ? as wildcards and ASCII letters (-iname folds the case of
    /// other letters by the server's locale, if at all), no brackets or backslashes, which find reads as its own syntax.
    /// </summary>
    internal static bool IsSimpleGlob(string glob) =>
        glob.Length > 0 && glob.All(c => c is >= ' ' and < (char)127 and not ('[' or ']' or '\\'));

    /// <summary>The grep test of find for the text; null when grep cannot decide it as the program would (read here).</summary>
    internal static string? Grep(SearchOptions options, RemoteFindTools tools)
    {
        var text = options.ContainingText;
        if (!tools.HasGrep || string.IsNullOrEmpty(text) || text.Contains('\n') || text.Contains('\r') || text.Contains('\0'))
        {
            return null;
        }
        if (options.SkipBinary && (options.NotContaining || !tools.GrepSkipsBinary))
        {
            // "not containing" with grep -I would list the binary files, which the program leaves out
            return null;
        }
        string pattern;
        var flags = new List<string> { "-q", "-s" };
        if (options.ContentIsRegex)
        {
            if (ServerRegex(text, tools.GnuGrep) is not { } translated)
            {
                return null;
            }
            pattern = translated;
            flags.Add("-E");
        }
        else
        {
            pattern = text;
            flags.Add("-F");
        }
        if (!options.CaseSensitive)
        {
            flags.Add("-i");
        }
        if (options.WholeWords)
        {
            flags.Add("-w");
        }
        if (options.SkipBinary)
        {
            flags.Add("-I");
        }
        if (!options.NotContaining && tools.GnuGrep)
        {
            // GNU grep: the first matching line with its number, after the file's name and a NUL, written to the
            // error output (read at the end, see Report), so the result list shows it without the file being read here
            flags.Remove("-q");
            flags.AddRange(["-H", "-Z", "-n", "-m", "1"]);
            return $"-exec sh -c 'grep \"$@\" >&2' sh {string.Join(' ', flags)} -e {PosixShell.Quote(pattern)} {{}} \\;";
        }
        var arguments = $"{string.Join(' ', flags)} -e {PosixShell.Quote(pattern)}";
        return options.NotContaining
            // status 1 = read and not found (2 = unreadable: never listed, as here)
            ? $"-exec sh -c 'grep \"$@\"; [ $? -eq 1 ]' sh {arguments} {{}} \\;"
            : $"-exec grep {arguments} {{}} \\;";
    }

    /// <summary>
    /// A .NET regular expression as an extended one for grep -E; null when it uses what ERE has not (lookarounds, lazy
    /// quantifiers, escapes in brackets, other escapes than \d / \D, and \w \W \s \S \b \B only with GNU grep).
    /// </summary>
    internal static string? ServerRegex(string pattern, bool gnuGrep)
    {
        var sb = new StringBuilder(pattern.Length + 8);
        var inClass = false;
        for (var i = 0; i < pattern.Length; i++)
        {
            var c = pattern[i];
            if (inClass)
            {
                if (c == '\\')
                {
                    return null;
                }
                if (c == ']')
                {
                    inClass = false;
                }
                sb.Append(c);
                continue;
            }
            switch (c)
            {
                case '\\':
                    if (i + 1 >= pattern.Length)
                    {
                        return null;
                    }
                    var next = pattern[++i];
                    if (next == 'd')
                    {
                        sb.Append("[0-9]");
                    }
                    else if (next == 'D')
                    {
                        sb.Append("[^0-9]");
                    }
                    else if (char.IsAsciiLetterOrDigit(next))
                    {
                        if (!gnuGrep || next is not ('w' or 'W' or 's' or 'S' or 'b' or 'B'))
                        {
                            return null;
                        }
                        sb.Append('\\').Append(next);
                    }
                    else
                    {
                        sb.Append('\\').Append(next);
                    }
                    break;
                case '[':
                    inClass = true;
                    sb.Append(c);
                    if (i + 1 < pattern.Length && pattern[i + 1] == '^')
                    {
                        sb.Append(pattern[++i]);
                    }
                    if (i + 1 < pattern.Length && pattern[i + 1] == ']')
                    {
                        sb.Append(pattern[++i]); // a ']' first in a class is a letter
                    }
                    break;
                case '(' when i + 1 < pattern.Length && pattern[i + 1] == '?':
                    return null;
                case '?' or '+' or '*' or '}' when i + 1 < pattern.Length && pattern[i + 1] is '?' or '+':
                    return null; // lazy or possessive
                default:
                    sb.Append(c);
                    break;
            }
        }
        return inClass ? null : sb.ToString();
    }

    /// <summary>One record of the output (without its NUL); null when it cannot be read.</summary>
    public static RemoteFindRecord? ParseRecord(string record, bool gnu)
    {
        var parts = record.Split('/', 5);
        if (parts.Length < 5 || parts[4].Length < 2 || parts[4][0] != '/'
            || !long.TryParse(parts[gnu ? 2 : 1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var size))
        {
            return null;
        }
        var time = parts[gnu ? 3 : 2];
        var dot = time.IndexOf('.');
        if (!long.TryParse(dot < 0 ? time : time[..dot], NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds))
        {
            return null;
        }
        var modified = DateTimeOffset.FromUnixTimeSeconds(seconds);
        if (dot >= 0 && dot + 1 < time.Length)
        {
            var fraction = time[(dot + 1)..];
            if (fraction.Length > 7)
            {
                fraction = fraction[..7];
            }
            if (long.TryParse(fraction.PadRight(7, '0'), NumberStyles.None, CultureInfo.InvariantCulture, out var ticks))
            {
                modified = modified.AddTicks(ticks);
            }
        }
        bool isDirectory, isLink;
        if (gnu)
        {
            isDirectory = parts[0] == "d";
            isLink = parts[1] == "l";
        }
        else
        {
            isDirectory = parts[0] == "1";
            isLink = parts[3].Contains("link", StringComparison.OrdinalIgnoreCase);
        }
        return new RemoteFindRecord(parts[4], isDirectory, isLink, isDirectory ? 0 : size, modified.LocalDateTime);
    }

    /// <summary>The entry of a record (as the providers' listings make it: hidden = a name starting with a dot).</summary>
    public static VfsEntry? ToEntry(VfsPath root, RemoteFindRecord record)
    {
        var path = record.Path.Length > 1 ? record.Path.TrimEnd('/') : record.Path;
        var name = path[(path.LastIndexOf('/') + 1)..];
        if (name.Length == 0)
        {
            return null;
        }
        return new VfsEntry
        {
            Name = name,
            Path = VfsPath.Create(root.Scheme, root.Authority, path),
            IsDirectory = record.IsDirectory,
            IsLink = record.IsLink,
            Size = record.Size,
            LastWriteTime = record.Modified,
            Attributes = name.StartsWith('.') ? EntryAttributes.Hidden : EntryAttributes.None,
        };
    }

    /// <summary>The NUL-ended records of a stream as they come (UTF-8; a last record without its NUL is left out).</summary>
    public static async IAsyncEnumerable<string> ReadRecordsAsync(Stream output, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(64 * 1024);
        var pending = new ArrayBufferWriter<byte>();
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var read = await output.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read <= 0)
                {
                    yield break;
                }
                var start = 0;
                for (var i = 0; i < read; i++)
                {
                    if (buffer[i] != 0)
                    {
                        continue;
                    }
                    string record;
                    if (pending.WrittenCount > 0)
                    {
                        pending.Write(buffer.AsSpan(start, i - start));
                        record = Encoding.UTF8.GetString(pending.WrittenSpan);
                        pending.Clear();
                    }
                    else
                    {
                        record = Encoding.UTF8.GetString(buffer, start, i - start);
                    }
                    start = i + 1;
                    if (record.Length > 0)
                    {
                        yield return record;
                    }
                }
                pending.Write(buffer.AsSpan(start, read - start));
            }
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    /// <summary>The error output: lines of folders the server could not read (counted), the first other lines.</summary>
    /// <summary>The longest line text of a server's hit kept.</summary>
    private const int MaxHitText = 200;

    public static RemoteSearchReport Report(string error)
    {
        var denied = 0;
        var other = new List<string>();
        Dictionary<string, ContentHit>? hits = null;
        foreach (var raw in error.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            // a hit of GNU grep -H -Z -n: "path\0number:line"
            if (raw.IndexOf('\0') is var nul and > 0)
            {
                var rest = raw[(nul + 1)..];
                var colon = rest.IndexOf(':');
                if (colon > 0 && int.TryParse(rest.AsSpan(0, colon), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var number))
                {
                    var text = rest[(colon + 1)..].TrimEnd('\r').Trim();
                    hits ??= new Dictionary<string, ContentHit>(StringComparer.Ordinal);
                    hits.TryAdd(raw[..nul], new ContentHit(number, text.Length > MaxHitText ? text[..MaxHitText] + "…" : text));
                }
                continue;
            }
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("Binary file ", StringComparison.Ordinal) && line.EndsWith(" matches", StringComparison.Ordinal))
            {
                continue;
            }
            if (line.Contains("Permission denied", StringComparison.OrdinalIgnoreCase) || line.Contains("Operation not permitted", StringComparison.OrdinalIgnoreCase))
            {
                denied++;
            }
            else if (other.Count < 3)
            {
                other.Add(line);
            }
        }
        return new RemoteSearchReport(denied, other.Count == 0 ? null : string.Join(" ", other), hits);
    }
}
