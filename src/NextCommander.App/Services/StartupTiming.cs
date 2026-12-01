using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace NextCommander.App.Services;

/// <summary>
/// The time of each step of the start, measured only when FM_STARTUP_TIMING=&lt;file&gt; is set: the steps since the
/// process started are written to that file when the panels are ready (<see cref="Finish"/>).
/// </summary>
internal static class StartupTiming
{
    private static readonly string? s_file = Environment.GetEnvironmentVariable("FM_STARTUP_TIMING");
    private static readonly StringBuilder s_lines = new();
    private static long s_last = Stopwatch.GetTimestamp();
    private static bool s_finished;

    public static bool On => !string.IsNullOrEmpty(s_file) && !s_finished;

    /// <summary>A step ended: its time and the time since the process started.</summary>
    public static void Mark(string step)
    {
        if (!On)
        {
            return;
        }
        var now = Stopwatch.GetTimestamp();
        var sinceStart = DateTime.Now - Process.GetCurrentProcess().StartTime;
        s_lines.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"{sinceStart.TotalMilliseconds,7:0} ms  {Stopwatch.GetElapsedTime(s_last, now).TotalMilliseconds,6:0} ms  {step}"));
        s_last = now;
    }

    /// <summary>The start is over: the steps are written.</summary>
    public static void Finish(string step)
    {
        if (!On)
        {
            return;
        }
        Mark(step);
        s_finished = true;
        try
        {
            File.WriteAllText(s_file!, "  since start   step\n" + s_lines);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // only a measurement
        }
    }
}
