using System.Globalization;
using NextCommander.App.Services;
using NextCommander.Core.Operations;
using NextCommander.Platform;

namespace NextCommander.App.ViewModels;

/// <summary>
/// nc_ExternalTools (user's request, 19 December 2026): the programs some features need (<see cref="ExternalTools"/>),
/// which are installed, and installing one through the system's package manager as a job (its progress window, its
/// notification).
/// </summary>
public partial class MainWindowViewModel
{
    private async Task ExternalToolsAsync()
    {
        while (true)
        {
            var items = ExternalTools.All
                .Select(t => new QuickListItem(t.Name,
                    Core.Localization.Localizer.T(t.Purpose) + " · " + Core.Localization.Localizer.T(ExternalTools.Find(t) is null ? "Not installed" : "Installed"), t))
                .ToList();
            var chosen = await _dialogs.ShowQuickListAsync("Extra programs", items);
            if (chosen?.Item.Value is not ExternalTool tool)
            {
                return;
            }
            if (ExternalTools.Find(tool) is { } there)
            {
                await _dialogs.ShowMessageAsync(tool.Name, string.Format(CultureInfo.CurrentCulture, "{0} is installed: {1}", tool.Name, there));
                continue;
            }
            if (ExternalTools.InstallCommand(tool) is not { } command)
            {
                await _dialogs.ShowMessageAsync(tool.Name, string.Format(CultureInfo.CurrentCulture,
                    "{0} cannot be installed from here: no package manager for it was found.", tool.Name));
                continue;
            }
            var commandText = Path.GetFileName(command.Program) + " " + string.Join(' ', command.Arguments.Select(a => a.Contains(' ', StringComparison.Ordinal) ? $"\"{a}\"" : a));
            if (!await _dialogs.ConfirmAsync(tool.Name, string.Format(CultureInfo.CurrentCulture,
                    "Install {0}? This runs:\n\n{1}", tool.Name, commandText)))
            {
                continue;
            }
            var job = new InstallToolJob(tool);
            await RunJobAsync(job, queue: false, null, []);
            if (job.State == JobState.Completed)
            {
                await _dialogs.ShowMessageAsync(tool.Name, string.Format(CultureInfo.CurrentCulture,
                    "{0} is installed. A feature that looked for it at the start finds it after NextCommander is started again.", tool.Name));
            }
        }
    }

    /// <summary>Installing one program as a job: the package manager's lines as its current item.</summary>
    private sealed class InstallToolJob(ExternalTool tool) : FileJob("Install " + tool.Name)
    {
        /// <summary>The program installed (the session restore keeps its id).</summary>
        public ExternalTool Tool => tool;

        protected override async Task ExecuteAsync(CancellationToken ct)
        {
            Progress.SetTotals(0, 1);
            Progress.BeginItem(tool.Name, 0);
            await ExternalTools.InstallAsync(tool, line =>
            {
                if (!string.IsNullOrWhiteSpace(line))
                {
                    Progress.BeginItem(line.Trim(), 0);
                }
            }, ct).ConfigureAwait(false);
            Progress.CompleteFile();
        }
    }
}
