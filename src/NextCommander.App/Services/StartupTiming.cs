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
    private static long s_jitted;
    private static TimeSpan s_jitTime;

    public static bool On => !string.IsNullOrEmpty(s_file) && !s_finished;

    /// <summary>FM_STARTUP_TIMING_CLOSE=1 with FM_STARTUP_TIMING: the main window closes after the measurement (repeated starts).</summary>
    public static bool CloseWhenMeasured { get; } = !string.IsNullOrEmpty(s_file) && Environment.GetEnvironmentVariable("FM_STARTUP_TIMING_CLOSE") == "1";

    /// <summary>A step ended: its time and the time since the process started.</summary>
    public static void Mark(string step)
    {
        if (!On)
        {
            return;
        }
        var now = Stopwatch.GetTimestamp();
        var sinceStart = DateTime.Now - Process.GetCurrentProcess().StartTime;
        // the methods compiled at run time so far and their time: what ReadyToRun left to the JIT
        var jitted = System.Runtime.JitInfo.GetCompiledMethodCount();
        var jitTime = System.Runtime.JitInfo.GetCompilationTime();
        s_lines.AppendLine(string.Create(CultureInfo.InvariantCulture,
            $"{sinceStart.TotalMilliseconds,7:0} ms  {Stopwatch.GetElapsedTime(s_last, now).TotalMilliseconds,6:0} ms  {jitted - s_jitted,5} jit {(jitTime - s_jitTime).TotalMilliseconds,4:0} ms  {step}"));
        s_jitted = jitted;
        s_jitTime = jitTime;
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
            File.WriteAllText(s_file!, "  since start   step   compiled at run time\n" + s_lines);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // only a measurement
        }
    }
}
