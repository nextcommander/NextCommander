using System.Globalization;
using Avalonia.Controls;
using Avalonia.Platform.Storage;
using NextCommander.App.Views.Dialogs;
using NextCommander.Core.Config;
using NextCommander.Core.Formatting;
using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Services;

public sealed class DialogService : IDialogService
{
    public Window? Owner { get; set; }

    private Window RequireOwner() => Owner ?? throw new InvalidOperationException("Dialog owner window is not set.");

    /// <summary>
    /// The window a question is shown over: the window of the application on top of the main window (a progress window,
    /// a tool) when there is one, else the main window. A question owned by the main window could open behind a progress
    /// window, which is owned by the main window too (user's report, 21 November 2026: Retry / Skip behind the progress).
    /// </summary>
    private Window DialogOwner()
    {
        var owner = RequireOwner();
        for (var depth = 0; depth < 4; depth++)
        {
            var visible = owner.OwnedWindows.Where(w => w.IsVisible).ToList();
            if ((visible.LastOrDefault(w => w.IsActive) ?? visible.LastOrDefault(w => w is ProgressWindow)) is not { } top)
            {
                break;
            }
            owner = top;
        }
        return owner;
    }

    public async Task ShowMessageAsync(string title, string message)
    {
        var dialog = new ChoiceDialog<bool>(title, message, [("OK", true)], cancelValue: false);
        await dialog.ShowDialog(DialogOwner());
    }

    public async Task ShowAboutAsync(AboutInfo info)
    {
        var dialog = new AboutDialog(info);
        await dialog.ShowDialog(DialogOwner());
    }

    public async Task<int> ChooseAsync(string title, string message, IReadOnlyList<string> buttons)
    {
        var dialog = new ChoiceDialog<int>(title, message, [.. buttons.Select((text, i) => (text, i))], cancelValue: -1);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task<bool> ConfirmAiSendAsync(string destination, string text)
    {
        var dialog = new AiSendDialog(destination, text);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task ShowAiAnswerAsync(string title, NextCommander.Core.Ai.AiAnswer answer) =>
        await new AiAnswerDialog(title, answer).ShowDialog(DialogOwner());

    public async Task<string?> ChooseAiCommandAsync(string command, string explanation, NextCommander.Core.Ai.AiAnswer answer, string useText)
    {
        var dialog = new AiCommandDialog(command, explanation, answer, useText);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task<IReadOnlyList<(string Name, string Comment)>?> ChooseCommentsAsync(IReadOnlyList<CommentSuggestion> suggestions, NextCommander.Core.Ai.AiAnswer answer)
    {
        var dialog = new CommentSuggestionsDialog(suggestions, answer);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public Task<bool> ConfirmAsync(string title, string message, string okText = "OK", ConfirmOptions? options = null) =>
        ConfirmCoreAsync(title, message, okText, options, CancellationToken.None);

    public Task<bool> ConfirmUntilAsync(string title, string message, string okText, CancellationToken closeWhen) =>
        ConfirmCoreAsync(title, message, okText, null, closeWhen);

    private async Task<bool> ConfirmCoreAsync(string title, string message, string okText, ConfirmOptions? options, CancellationToken closeWhen)
    {
        options ??= new ConfirmOptions();
        var dialog = new ChoiceDialog<bool>(title, message, [(okText, true), ("Cancel", false)], cancelValue: false, tone: options.Tone, icon: options.Icon,
            items: options.Items, moreItems: options.MoreItems, dangerDefault: options.Tone == DialogTone.Bad);
        dialog.CloseWhen(closeWhen);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task<string?> PromptAsync(string title, string message, string initialText, bool selectBaseName = false, PromptOptions? options = null)
    {
        var dialog = new InputDialog(title, message, initialText, selectBaseName, options);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task<CopyDialogResult?> ShowCopyDialogAsync(bool move, string description, string target, bool verifyDefault, IReadOnlyList<string> suggestions,
        CopyDialogOptions? options = null)
    {
        var dialog = new CopyDialog(move, description, target, verifyDefault, suggestions, options);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task<string?> PickSaveFileAsync(string title, string suggestedName)
    {
        var file = await RequireOwner().StorageProvider.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
        {
            Title = title,
            SuggestedFileName = suggestedName,
        });
        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickOpenFileAsync(string title)
    {
        var files = await RequireOwner().StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
        });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    }

    /// <summary>
    /// macOS: the applications in <see cref="Views.Dialogs.AppPickerDialog"/> (the system's dialog does not hand back an
    /// .app bundle; user's report and template, 3 December 2026), with Browse... for any other file; elsewhere the file dialog.
    /// </summary>
    public async Task<string?> PickProgramAsync(string title)
    {
        if (!OperatingSystem.IsMacOS())
        {
            return await PickOpenFileAsync(title);
        }
        var apps = await Task.Run(() => NextCommander.Platform.MacApplications.List(NextCommander.Platform.MacApplications.Folders));
        var dialog = new Views.Dialogs.AppPickerDialog(apps);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result switch
        {
            null => null,
            Views.Dialogs.AppPickerDialog.Browse => await PickOpenFileAsync(title) is { } file ? NextCommander.Platform.MacApplications.BundleOf(file) : null,
            var path => path,
        };
    }

    public async Task<ConflictResponse> AskConflictAsync(ConflictRequest request)
    {
        var culture = CultureInfo.CurrentCulture;
        static string Describe(VfsEntry e, CultureInfo c) =>
            string.Format(c, "{0} bytes ({1}), {2:g}", e.Size.ToString("N0", c), SizeFormatter.Human(e.Size), e.LastWriteTime);

        var message = string.Format(culture,
            "A file with the same name exists in the target:\n{0}\n\nNew:      {1}\nExisting:  {2}",
            request.Target.Path.ToDisplayString(), Describe(request.Source, culture), Describe(request.Target, culture));

        var renameSentinel = new ConflictResponse(ConflictAction.RenameTo);
        (string, ConflictResponse)[] choices =
        [
            ("Overwrite", new ConflictResponse(ConflictAction.Overwrite)),
            ("Overwrite all", new ConflictResponse(ConflictAction.Overwrite, ApplyToAll: true)),
            ("Overwrite older", new ConflictResponse(ConflictAction.OverwriteOlder, ApplyToAll: true)),
            ("Skip", new ConflictResponse(ConflictAction.Skip)),
            ("Skip all", new ConflictResponse(ConflictAction.Skip, ApplyToAll: true)),
            ("Auto-rename", new ConflictResponse(ConflictAction.AutoRename)),
            ("New name...", renameSentinel),
            ("Cancel", new ConflictResponse(ConflictAction.Cancel)),
        ];
        var cancel = choices[^1].Item2;
        var dialog = new ChoiceDialog<ConflictResponse>("File already exists", message, choices, cancel, defaultIndex: 0, width: 860, tone: DialogTone.Warn);
        await dialog.ShowDialog(DialogOwner());

        if (ReferenceEquals(dialog.Result, renameSentinel))
        {
            var name = await PromptAsync("New name", "New name for the copied file:", request.Source.Name, selectBaseName: true);
            return string.IsNullOrWhiteSpace(name)
                ? new ConflictResponse(ConflictAction.Skip)
                : new ConflictResponse(ConflictAction.RenameTo, NewName: name.Trim());
        }
        return dialog.Result;
    }

    public async Task<ErrorAction> AskErrorAsync(JobError error)
    {
        // the error explained (user's template, 21 November 2026): the program holding the file, the program's own log,
        // the log setting and the file's properties
        var main = RequireOwner() as Views.MainWindow;
        var vm = main?.DataContext as ViewModels.MainWindowViewModel;
        var request = new JobErrorRequest(error)
        {
            LockedBy = OperatingSystem.IsWindows() ? NextCommander.Platform.Windows.FileLocks.WhoLocks : null,
            OwnLogFolder = App.LogDirectory,
            OpenLogSetting = main is null || vm is null ? null : () =>
            {
                _ = vm.ExecuteAsync("nc_Config");
                Avalonia.Threading.Dispatcher.UIThread.Post(() => main.Settings?.SelectPage("Log file"), Avalonia.Threading.DispatcherPriority.Background);
                return Task.CompletedTask;
            },
            ShowProperties = vm is null ? null : async path =>
            {
                var local = VfsPath.Local(path);
                if (await vm.Tools.Registry.Resolve(local).GetEntryAsync(local, CancellationToken.None) is { } entry)
                {
                    await ShowPropertiesAsync(entry, null);
                }
            },
        };
        var dialog = new JobErrorDialog(request);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task TrackJobAsync(FileJob job, Task running)
    {
        // Quick jobs finish before the window would appear.
        using (var delay = new CancellationTokenSource())
        {
            var finished = await Task.WhenAny(running, Task.Delay(400, delay.Token)) == running;
            delay.Cancel(); // stops the timer when the job finished first
            if (finished)
            {
                return;
            }
        }
        var owner = RequireOwner();
        var vm = owner.DataContext as ViewModels.MainWindowViewModel;
        var options = new ProgressOptions(
            vm?.Settings.CloseProgressWhenDone ?? true,
            close =>
            {
                if (vm is not null)
                {
                    vm.Settings.CloseProgressWhenDone = close;
                    vm.SaveSettings();
                }
            },
            job is CopyMoveJob copy && vm is not null ? () => vm.ActivePanel.NavigateAsync(copy.TargetDirectory) : null);
        var window = new ProgressWindow(job, options);
        // a question already open (an error before the window came) stays on top of it
        var asking = owner.OwnedWindows.Where(w => w.IsVisible && w.IsActive).ToList();
        window.Show(owner);
        foreach (var question in asking)
        {
            question.Activate();
        }
        var closed = false;
        window.Closed += (_, _) => closed = true; // closed while running: the job goes on in the background
        try
        {
            await running;
        }
        finally
        {
            // "Close when done" off: the window stays with the summary (Open destination, the failed files)
            if (!closed && (window.CloseWhenDone || window.IsMini))
            {
                window.Close();
            }
            else if (!closed)
            {
                window.ShowFinished();
            }
        }
    }

    private Views.Search.FindFilesWindow? _findFiles;

    public async Task<PackDialogResult?> ShowPackDialogAsync(string description, string target, NextCommander.Vfs.Archive.PackFormat format, PackDialogInput? input = null)
    {
        var dialog = new PackDialog(description, target, format, input);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task<string?> PromptPasswordAsync(string title, string message)
    {
        var dialog = new PasswordDialog(title, message);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public void ShowMultiRename(IReadOnlyList<VfsEntry> entries, ToolContext context, Func<Task> refresh) =>
        ShowTool(new Views.Tools.MultiRenameWindow(entries, context, refresh));

    /// <summary>Synchronize directories as a page (tab) of the main window.</summary>
    public void ShowSyncDirs(VfsPath left, VfsPath right, ToolContext context, bool byContent = false)
    {
        if (RequireOwner() is Views.MainWindow main)
        {
            var view = new Views.Tools.SyncDirsView(left, right, context);
            if (byContent)
            {
                view.CompareByContentOnce();
            }
            main.ShowSync(view);
        }
    }

    /// <summary>Duplicate files as a page (tab) of the main window; "Go to file" and "Feed to panel" show the files page.</summary>
    public void ShowDuplicates(DuplicatesRequest request)
    {
        if (RequireOwner() is not Views.MainWindow main)
        {
            return;
        }
        var shown = request with
        {
            GoToFile = async entry =>
            {
                main.SelectPage(Views.WorkspacePage.Files);
                await request.GoToFile(entry);
            },
            FeedToPanel = async (title, entries) =>
            {
                main.SelectPage(Views.WorkspacePage.Files);
                await request.FeedToPanel(title, entries);
            },
        };
        main.ShowDuplicates(new Views.Tools.DuplicatesView(shown));
    }


    public void ShowCompare(VfsEntry left, VfsEntry right, ToolContext context) => ShowTool(new Views.Tools.CompareWindow(left, right, context));

    public void ShowVerifyChecksums(VerifyChecksumsRequest request) => ShowTool(new VerifyChecksumsWindow(request));

    public async Task ShowWelcomeTourAsync(IReadOnlyList<WelcomeTourStep> steps) =>
        await new WelcomeTourWindow(steps).ShowDialog(DialogOwner());

    public Task ShowInstallPackageAsync(Views.Dialogs.InstallPackageRequest request) =>
        new Views.Dialogs.InstallPackageWindow(request).ShowDialog(DialogOwner());

    public async Task ShowInstallAppAsync(Views.Dialogs.InstallAppRequest request)
    {
        var window = new Views.Dialogs.InstallAppWindow(request);
        await window.ShowDialog(DialogOwner());
        if (window.Finished is { } finished)
        {
            await finished;
        }
    }

    public async Task<AttributeChange?> ShowAttributesDialogAsync(IReadOnlyList<VfsEntry> entries)
    {
        var dialog = new AttributesDialog(entries);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task<(PermissionChange? Change, bool ParentWanted)> ShowAclPermissionsAsync(VfsEntry entry, FilePermissions current)
    {
        var window = new AclPermissionsWindow(entry, current);
        await window.ShowDialog(DialogOwner());
        return (window.Result, window.ParentRequested);
    }

    public async Task<PermissionChange?> ShowPermissionsDialogAsync(IReadOnlyList<VfsEntry> entries, IReadOnlyList<FilePermissions> current)
    {
        var dialog = new PermissionsDialog(entries, current);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task<TimeSpan?> ShowShareLinkDialogAsync(ShareLinkRequest request)
    {
        var dialog = new ShareLinkDialog(request);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task<ConvertToPdfChoice?> AskConvertToPdfAsync(ConvertToPdfRequest request)
    {
        var dialog = new ConvertToPdfDialog(request);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task<PdfPagesChoice?> ChoosePdfPagesAsync(PdfPagesRequest request)
    {
        var dialog = new PdfPagesDialog(request);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task<NextCommander.Core.Tools.CreateChecksumsJob?> ShowChecksumDialogAsync(ChecksumDialogRequest request)
    {
        var dialog = new ChecksumDialog(request);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task<(string Password, bool Save)?> PromptLoginAsync(RemoteConnection connection, bool retry)
    {
        var dialog = new LoginDialog(connection, retry);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task<bool> ConfirmFingerprintAsync(string host, string fingerprint, string description, bool changed, CancellationToken closeWhen = default)
    {
        var dialog = new FingerprintDialog(host, fingerprint, description, changed);
        dialog.CloseWhen(closeWhen);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task<NextCommander.App.Views.Connections.ConnectionManagerResult?> ShowConnectionManagerAsync(NextCommander.App.Views.Connections.ConnectionManagerRequest request)
    {
        // in place of the active file panel (not a window of its own)
        var view = new NextCommander.App.Views.Connections.ConnectionManagerView(request);
        return RequireOwner() is NextCommander.App.Views.MainWindow main ? await main.ShowConnectionManagerAsync(view) : null;
    }

    public async Task<(string? Current, string? New)?> ShowMasterPasswordDialogAsync(bool hasMaster)
    {
        var dialog = new MasterPasswordDialog(hasMaster);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task EditColumnSetsAsync(List<NextCommander.Core.Columns.ColumnSet> sets, IReadOnlyList<NextCommander.Core.Columns.ColumnField> fields, Action? applied = null)
    {
        var dialog = new ColumnSetDialog(sets, fields, applied);
        await dialog.ShowDialog(DialogOwner());
    }

    public async Task ShowCommandBrowserAsync(CommandBrowserRequest request)
    {
        var owner = RequireOwner();
        if (owner is Views.MainWindow main)
        {
            request = request with { Categories = main.CommandCategories(), FunctionKeys = main.FunctionKeyCommands() };
        }
        var dialog = new CommandBrowserWindow(request);
        await dialog.ShowDialog(owner);
    }

    public async Task ShowFolderHistoryAsync(FolderHistoryRequest request)
    {
        var dialog = new FolderHistoryDialog(request);
        await dialog.ShowDialog(DialogOwner());
    }

    public async Task ShowFrequentFoldersAsync(FrequentFoldersRequest request)
    {
        var dialog = new FrequentFoldersDialog(request);
        await dialog.ShowDialog(DialogOwner());
    }

    public async Task<bool> ShowMergeAsync(VfsEntry output, Views.Tools.MergeSources? sources, ToolContext context)
    {
        var window = new Views.Tools.MergeWindow(output, sources, context);
        await window.ShowDialog(DialogOwner());
        return window.Resolved;
    }

    public async Task ShowMacrosAsync(MacrosRequest request)
    {
        var dialog = new MacrosDialog(request);
        await dialog.ShowDialog(DialogOwner());
    }

    public async Task ShowSystemInfoAsync(SystemInfo info, Func<Task> openSettingsFolder)
    {
        var dialog = new SystemInfoDialog(info, openSettingsFolder);
        await dialog.ShowDialog(DialogOwner());
    }

    public async Task ShowPluginsAsync(PluginsRequest request)
    {
        var dialog = new PluginsDialog(request);
        await dialog.ShowDialog(DialogOwner());
    }

    public async Task<RestoreChoice?> ShowRestoreBackupsAsync(RestoreBackupsRequest request)
    {
        var window = new RestoreBackupsWindow(request);
        await window.ShowDialog(RequireOwner());
        return window.Result;
    }

    public async Task ShowSettingsAsync(AppSettings settings, Action changed, IReadOnlyList<(string Text, Func<Task> Action)> extraActions, string? search = null)
    {
        var owner = RequireOwner();
        if (owner is Views.MainWindow main)
        {
            // in place of the panels, like the maximized internal terminal
            var view = new SettingsView(settings, changed, extraActions);
            if (search is not null)
            {
                view.AttachedToVisualTree += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => view.Show(search));
            }
            await main.ShowSettingsAsync(view);
            return;
        }
        var window = new SettingsWindow(settings, changed, extraActions);
        if (search is not null)
        {
            window.Opened += (_, _) => window.Search(search);
        }
        await window.ShowDialog(owner);
    }

    public async Task ShowPropertiesAsync(VfsEntry entry, Func<Task<SpaceInfo>>? measure)
    {
        var dialog = new PropertiesDialog(entry, measure);
        await dialog.ShowDialog(DialogOwner());
    }

    public async Task<string?> EditCommentAsync(string name, string? current)
    {
        var dialog = new CommentDialog(name, current);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    private Views.Tools.TransferManagerWindow? _transfers;

    private Views.Tools.CopyQueueWindow? _copyQueue;

    public void ShowCopyQueue(JobQueue jobs, Func<Task> addSelection, Func<string, Task>? openFolder = null)
    {
        if (_copyQueue is { } open)
        {
            open.Activate();
            return;
        }
        _copyQueue = new Views.Tools.CopyQueueWindow(jobs, addSelection, openFolder);
        _copyQueue.Closed += (_, _) => _copyQueue = null;
        if (Owner is { } owner)
        {
            _copyQueue.Show(owner);
        }
        else
        {
            _copyQueue.Show();
        }
    }

    private Views.Connections.SshTunnelsWindow? _tunnels;

    private Views.Tools.NetworkToolsWindow? _networkTools;

    public void ShowNetworkTools(Views.Tools.NetworkToolsRequest request)
    {
        if (_networkTools is { } open)
        {
            open.Activate();
            return;
        }
        _networkTools = new Views.Tools.NetworkToolsWindow(request);
        _networkTools.Closed += (_, _) => _networkTools = null;
        if (Owner is { } owner)
        {
            _networkTools.Show(owner);
        }
        else
        {
            _networkTools.Show();
        }
    }

    private Views.Connections.SshKeysWindow? _sshKeys;

    public void ShowSshKeys(Views.Connections.SshKeysRequest request)
    {
        if (_sshKeys is { } open)
        {
            open.Activate();
            return;
        }
        _sshKeys = new Views.Connections.SshKeysWindow(request);
        _sshKeys.Closed += (_, _) => _sshKeys = null;
        if (Owner is { } owner)
        {
            _sshKeys.Show(owner);
        }
        else
        {
            _sshKeys.Show();
        }
    }

    public void ShowSshTunnels(AppSettings settings, TunnelService tunnels, Action save)
    {
        if (_tunnels is { } open)
        {
            open.Activate();
            return;
        }
        _tunnels = new Views.Connections.SshTunnelsWindow(settings, tunnels, save);
        _tunnels.Closed += (_, _) => _tunnels = null;
        if (Owner is { } owner)
        {
            _tunnels.Show(owner);
        }
        else
        {
            _tunnels.Show();
        }
    }

    public void ShowTransferManager(JobQueue jobs)
    {
        if (_transfers is { } open)
        {
            open.Activate();
            return;
        }
        _transfers = new Views.Tools.TransferManagerWindow(jobs);
        _transfers.Closed += (_, _) => _transfers = null;
        ShowTool(_transfers);
    }

    public void ShowLister(ListerRequest request) => ShowTool(new Views.Lister.ListerWindow(request));

    public void ShowEditor(VfsEntry entry, ToolContext context) => ShowTool(new Views.Editor.EditorWindow(entry, context));

    public void ShowFindFiles(FindFilesRequest request)
    {
        if (_findFiles is { } open)
        {
            if (request.Preset is not null)
            {
                open.Apply(request.Preset);
                if (request.AutoStart)
                {
                    _ = open.StartAsync();
                }
            }
            open.Activate();
            return;
        }
        var window = new Views.Search.FindFilesWindow(request);
        window.Closed += (_, _) => _findFiles = null;
        _findFiles = window;
        ShowTool(window);
    }

    /// <summary>Non-modal tool window; without a main window (standalone --lister/--edit) it stands alone.</summary>
    private void ShowTool(Window window)
    {
        if (Owner is { } owner)
        {
            window.Show(owner);
        }
        else
        {
            window.Show();
        }
    }

    public async Task<QuickListResult?> ShowQuickListAsync(string title, IReadOnlyList<QuickListItem> items, IReadOnlyList<string>? actions = null)
    {
        var dialog = new QuickListDialog(title, items, actions);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task<QuickListResult?> SearchQuickListAsync(string title, IReadOnlyList<QuickListItem> items,
        Func<string, CancellationToken, Task<IReadOnlyList<QuickListItem>>> search, IReadOnlyList<string>? actions = null)
    {
        var dialog = new QuickListDialog(title, items, actions, search);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task<Views.Dialogs.AddToPoolAnswer?> ChooseAddToPoolAsync(Views.Dialogs.AddToPoolRequest request)
    {
        var dialog = new Views.Dialogs.AddToPoolDialog(request);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task<UndoStep?> ShowUndoHistoryAsync(Views.Dialogs.UndoHistoryRequest request)
    {
        var dialog = new Views.Dialogs.UndoHistoryDialog(request);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task<string?> CaptureHotkeyAsync(string commandName)
    {
        var dialog = new HotkeyCaptureDialog(commandName);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task<NextCommander.Core.Config.ButtonDefinition?> EditButtonAsync(NextCommander.Core.Config.ButtonDefinition? existing)
    {
        var dialog = new ButtonEditDialog(existing, () => PickProgramAsync("Choose program"), (b, size) => Controls.ButtonBarControl.CreateIcon(b, size, null));
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task<ButtonBarEdit?> EditButtonBarAsync(string title, IReadOnlyList<NextCommander.Core.Config.ButtonDefinition> buttons, int iconSize, bool vertical,
        Func<NextCommander.Core.Config.ButtonDefinition, int, Control?> icon)
    {
        var dialog = new ButtonBarEditorDialog(title, buttons, iconSize, vertical, icon, PickProgramAsync);
        await dialog.ShowDialog(DialogOwner());
        return dialog.Result;
    }

    public async Task<bool> EditHotlistAsync(List<NextCommander.Core.Config.HotlistEntry> hotlist, string? activeFolder = null, string? otherFolder = null)
    {
        var owner = RequireOwner();
        var dialog = new HotlistEditorDialog(hotlist, activeFolder, otherFolder, (owner.DataContext as ViewModels.MainWindowViewModel)?.Settings.ShowMenuIcons ?? true);
        await dialog.ShowDialog(owner);
        return dialog.Saved;
    }

    public async Task<VfsPath?> ShowTreeAsync(ViewModels.PanelViewModel panel)
    {
        if (panel.CurrentPath is not { } path)
        {
            return null;
        }
        var vm = RequireOwner().DataContext as ViewModels.MainWindowViewModel;
        var dialog = new TreeDialog { Commands = vm is null ? null : vm.TreeCommandAsync, Drives = vm is null ? null : vm.FixedDriveRoots };
        var shown = dialog.ShowDialog(DialogOwner());
        await dialog.InitializeAsync(path, p => panel.ListSubdirectoriesAsync(p, max: 5000));
        await shown;
        return dialog.Result;
    }
}
