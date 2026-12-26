using System.Diagnostics;
using System.Globalization;
using System.Text;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NextCommander.App.ViewModels;
using NextCommander.Core.Config;
using NextCommander.Core.Vfs;
using static NextCommander.App.Tests.UiFixture;

namespace NextCommander.App.Tests;

/// <summary>
/// The panel in a very large local folder (100,000 files by default): timings and memory of the steps a user takes
/// there. Opt-in, no limits: <c>FM_PERF=1</c> runs it (<c>FM_PERF_FILES</c> another count); the folder is made once in
/// the temp folder and reused by later runs.
/// </summary>
[Collection("Performance")]
public sealed class LargeFolderBenchmarkTests(ITestOutputHelper output) : IDisposable
{
    private readonly UiFixture _fx = new();

    public void Dispose() => _fx.Dispose();

    private static readonly string[] s_words =
        ["report", "photo", "Invoice", "backup", "notes", "draft", "IMG", "song", "readme", "data", "Résumé", "final", "copy", "Ölçüm", "log"];

    private static readonly string[] s_extensions =
        ["txt", "jpg", "cs", "dat", "pdf", "png", "mp3", "docx", "zip", "json", "log", "TXT", "md", "xml", "html", "tar.gz", ""];

    /// <summary>The folder of <paramref name="count"/> files (varied names, extensions, sizes and dates), made once.</summary>
    private static string Folder(int count)
    {
        var folder = Path.Combine(Path.GetTempPath(), $"nc-perf-{count}");
        var ready = folder + ".ready";
        if (File.Exists(ready) && Directory.Exists(folder))
        {
            return folder;
        }
        if (Directory.Exists(folder))
        {
            Directory.Delete(folder, true);
        }
        Directory.CreateDirectory(folder);
        var start = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var random = new Random(42);
        var bytes = new byte[64];
        Parallel.For(0, count, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
        {
            var ext = s_extensions[i % s_extensions.Length];
            var name = $"{s_words[(i / 7) % s_words.Length]} {i % 997} - {i}{(ext.Length == 0 ? "" : "." + ext)}";
            var path = Path.Combine(folder, name);
            File.WriteAllBytes(path, bytes.AsSpan(0, i % 61).ToArray());
            File.SetLastWriteTimeUtc(path, start.AddMinutes((i * 7919L) % 3_000_000));
        });
        for (var i = 0; i < Math.Max(1, count / 1000); i++)
        {
            Directory.CreateDirectory(Path.Combine(folder, $"folder {random.Next(1000)} {i}"));
        }
        File.WriteAllText(ready, "ok");
        return folder;
    }

    [AvaloniaFact]
    public async Task Large_folder_benchmark()
    {
        if (Environment.GetEnvironmentVariable("FM_PERF") != "1")
        {
            Assert.Skip("Set FM_PERF=1 to measure a folder of 100,000 files (FM_PERF_FILES another count).");
        }
        var count = int.TryParse(Environment.GetEnvironmentVariable("FM_PERF_FILES"), out var n) && n > 0 ? n : 100_000;
        var made = Stopwatch.StartNew();
        var folder = Folder(count);
        var madeMs = made.ElapsedMilliseconds;

        _fx.Configure = s => s.AutoRefresh = true;
        var (w, vm) = await _fx.OpenAsync();
        w.Width = 1400;
        w.Height = 900;
        Dispatcher.UIThread.RunJobs();
        var panel = vm.Left;
        var path = VfsPath.Local(folder);
        var rows = new List<(string Step, double First, double Median)>();

        double Ms(Stopwatch sw) => sw.Elapsed.TotalMilliseconds;

        // each step run a few times: the first time and the median of all
        void Time(string step, Action action, int repeat = 3, Action? between = null)
        {
            var times = new List<double>();
            for (var i = 0; i < repeat; i++)
            {
                between?.Invoke();
                var sw = Stopwatch.StartNew();
                action();
                Dispatcher.UIThread.RunJobs();
                times.Add(Ms(sw));
            }
            rows.Add((step, times[0], times.Order().ElementAt(times.Count / 2)));
        }

        async Task TimeAsync(string step, Func<Task> action, int repeat = 3, Func<Task>? between = null)
        {
            var times = new List<double>();
            for (var i = 0; i < repeat; i++)
            {
                if (between is not null)
                {
                    await between();
                }
                var sw = Stopwatch.StartNew();
                await action();
                Dispatcher.UIThread.RunJobs();
                times.Add(Ms(sw));
            }
            rows.Add((step, times[0], times.Order().ElementAt(times.Count / 2)));
        }

        T View<T>() where T : Control => w.GetVisualDescendants().OfType<Views.FilePanelView>().First(p => ReferenceEquals(p.DataContext, panel))
            .GetVisualDescendants().OfType<T>().First(v => v.IsEffectivelyVisible);

        void Frame(Control view)
        {
            view.InvalidateVisual();
            w.CaptureRenderedFrame();
        }

        var provider = new NextCommander.Vfs.Local.LocalFileSystemProvider();
        await TimeAsync("list (LocalFileSystemProvider)", async () => Assert.True((await provider.ListAsync(path, CancellationToken.None)).Count >= count));

        var home = VfsPath.Local(_fx.L());
        GC.Collect();
        GC.WaitForPendingFinalizers();
        var memoryBefore = GC.GetTotalMemory(true);
        await TimeAsync("navigate until shown (full view, one frame)", async () =>
        {
            Assert.True(await panel.NavigateAsync(path));
            Dispatcher.UIThread.RunJobs();
            w.CaptureRenderedFrame();
        }, between: async () =>
        {
            await panel.NavigateAsync(home);
            Dispatcher.UIThread.RunJobs();
        });
        await SettleAsync(4);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        var memoryAfter = GC.GetTotalMemory(true);
        Assert.True(panel.Items.Count > count);

        foreach (var column in new[] { SortColumn.Name, SortColumn.Extension, SortColumn.Size, SortColumn.Date })
        {
            // the first SetSort chooses the column, the second reverses it
            Time($"sort by {column}", () => panel.SetSort(column), repeat: 1, between: () => { });
            Time($"sort by {column}, reversed", () => panel.SetSort(column), repeat: 1);
        }
        panel.SetSort(SortColumn.Name);
        if (panel.SortDescending)
        {
            panel.SetSort(SortColumn.Name);
        }
        Time("reverse sort (name)", panel.ReverseSort, repeat: 4);
        Time("rebuild (Reapply)", panel.Reapply);

        Time("quick filter: 3 letters typed", () =>
        {
            panel.Filter = "r";
            panel.Filter = "re";
            panel.Filter = "rep";
        }, between: () => panel.Filter = null);
        Time("quick filter: cleared", () => panel.Filter = null, between: () => panel.Filter = "rep");

        Time("select all", () => panel.MarkAll(true), between: () => panel.MarkAll(false));
        Time("invert selection", panel.InvertMarks);
        Time("select by pattern *.txt", () => panel.MarkByPattern("*.txt", true), between: () => panel.MarkAll(false));
        Time("unselect all", () => panel.MarkAll(false), between: () => panel.MarkAll(true));
        Time("sort by size with 1/3 marked", () => panel.SetSort(SortColumn.Size), between: () => panel.MarkByPattern("*.txt", true));
        panel.MarkAll(false);
        panel.SetSort(SortColumn.Name);

        var full = View<Controls.DetailListControl>();
        Time("full view: one frame", () => Frame(full), repeat: 5);
        Time("cursor to the end (End key + frame)", () =>
        {
            Press(w, Key.End);
            w.CaptureRenderedFrame();
        }, between: () =>
        {
            Press(w, Key.Home);
            w.CaptureRenderedFrame();
        });
        Time("cursor down 50 rows (keys + frame)", () =>
        {
            for (var i = 0; i < 50; i++)
            {
                Press(w, Key.Down);
            }
            w.CaptureRenderedFrame();
        });

        Time("switch to brief view (+ frame)", () =>
        {
            panel.ViewMode = PanelViewMode.Brief;
            Dispatcher.UIThread.RunJobs();
            w.CaptureRenderedFrame();
        }, repeat: 1);
        var brief = View<Controls.BriefListControl>();
        Time("brief view: one frame", () => Frame(brief), repeat: 5);
        Time("switch to thumbnails (+ frame)", () =>
        {
            panel.ViewMode = PanelViewMode.Thumbnails;
            Dispatcher.UIThread.RunJobs();
            w.CaptureRenderedFrame();
        }, repeat: 1);
        var thumbnails = View<Controls.ThumbnailListControl>();
        Time("thumbnail view: one frame", () => Frame(thumbnails), repeat: 5);
        Time("switch to full view (+ frame)", () =>
        {
            panel.ViewMode = PanelViewMode.Full;
            Dispatcher.UIThread.RunJobs();
            w.CaptureRenderedFrame();
        }, repeat: 1);

        Time("group by extension", () => panel.SetGrouping(GroupKeys.Extension), between: () => panel.SetGrouping(null));
        Time("group by extension: one frame", () => Frame(View<Controls.DetailListControl>()), repeat: 5);
        Time("ungroup", () => panel.SetGrouping(null), between: () => panel.SetGrouping(GroupKeys.Extension));

        await TimeAsync("refresh (Ctrl+R)", panel.RefreshAsync);

        // a file that appears: from writing it to its row in the list (the watcher's own delay included)
        var added = 0;
        await TimeAsync("a new file shown (watcher → refresh)", async () =>
        {
            var name = $"zz new {added++}.txt";
            File.WriteAllText(Path.Combine(folder, name), "new");
            var sw = Stopwatch.StartNew();
            while (!panel.Items.Any(i => i.FullName == name) && sw.ElapsedMilliseconds < 20_000)
            {
                await Task.Delay(5);
                Dispatcher.UIThread.RunJobs();
            }
            Assert.Contains(panel.Items, i => i.FullName == name);
        });
        for (var i = 0; i < added; i++)
        {
            File.Delete(Path.Combine(folder, $"zz new {i}.txt"));
        }

        await panel.NavigateAsync(home);
        await SettleAsync(4);

        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"{count:N0} files ({(madeMs > 1000 ? $"made in {madeMs} ms" : "reused")}), window {w.ClientSize}");
        text.AppendLine(CultureInfo.InvariantCulture, $"{"step",-46} {"first ms",10} {"median ms",10}");
        foreach (var (step, first, median) in rows)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"{step,-46} {first,10:0.0} {median,10:0.0}");
        }
        text.AppendLine(CultureInfo.InvariantCulture, $"managed memory of the loaded panel: {(memoryAfter - memoryBefore) / 1024.0 / 1024.0:0.0} MB "
            + $"({(memoryAfter - memoryBefore) / (double)count:0} bytes per file)");
        output.WriteLine(text.ToString());
        if (Environment.GetEnvironmentVariable("FM_PERF_OUT") is { Length: > 0 } file)
        {
            File.WriteAllText(file, text.ToString());
        }
    }
}
