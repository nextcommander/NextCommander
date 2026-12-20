using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using NextCommander.App.Services;
using NextCommander.App.ViewModels;
using NextCommander.App.Views;
using NextCommander.Core.Commands;
using NextCommander.Core.Config;
using NextCommander.Core.Operations;
using NextCommander.Core.Vfs;
using NextCommander.Platform;
using NextCommander.Vfs.Local;

namespace NextCommander.App.Tests;

/// <summary>Temp folder tree + a real MainWindow driven headlessly.</summary>
internal sealed class UiFixture : IDisposable
{
    public UiFixture()
    {
        Root = Path.Combine(Path.GetTempPath(), "fm-ui-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(Path.Combine(Root, "left", "sub"));
        Directory.CreateDirectory(Path.Combine(Root, "right"));
        File.WriteAllText(Path.Combine(Root, "left", "a.txt"), "A");
        File.WriteAllText(Path.Combine(Root, "left", "b.log"), "BB");
        File.WriteAllText(Path.Combine(Root, "left", "file10.txt"), "10");
        File.WriteAllText(Path.Combine(Root, "left", "file2.txt"), "2");
        File.WriteAllText(Path.Combine(Root, "left", "sub", "inner.txt"), "I");
    }

    public string Root { get; }

    public FakeDialogs Dialogs { get; } = new();

    public NextCommander.Vfs.Archive.ArchiveFileSystemProvider Archives { get; } = new();

    public string L(params string[] parts) => Path.Combine([Root, "left", .. parts]);

    public string R(params string[] parts) => Path.Combine([Root, "right", .. parts]);

    /// <summary>Changes the settings <see cref="OpenAsync"/> starts the window with (a former session's tabs ...).</summary>
    public Action<AppSettings>? Configure { get; set; }

    public async Task<(MainWindow Window, MainWindowViewModel Vm)> OpenAsync(params IFileSystemProvider[] extraProviders)
    {
        var settings = new AppSettings { CheckUpdatesOnStart = false }; // no request to GitHub from every test window
        settings.Left.Path = L();
        settings.Right.Path = R();
        Configure?.Invoke(settings);
        var registry = new ProviderRegistry([new LocalFileSystemProvider(), Archives, .. extraProviders]);
        Archives.Registry = registry;
        Archives.PasswordPrompt = (name, retry) => Dialogs.PromptPasswordAsync("Password", name);
        var vm = new MainWindowViewModel(registry, PlatformServiceFactory.Create(), settings,
            new SettingsStore(Path.Combine(Root, "settings")), Dialogs, new JobQueue(), new CommandRegistry());
        vm.LocalSnapshotsElevationOverride = _ => Task.FromResult(false); // never the administrator's dialog from a test
        var window = new MainWindow { DataContext = vm, Width = 1100, Height = 600 };
        _windows.Add(window);
        window.Show();
        await vm.InitializeAsync();
        Dispatcher.UIThread.RunJobs();
        return (window, vm);
    }

    public static void Press(Window w, Key key, RawInputModifiers mods = RawInputModifiers.None)
    {
        w.KeyPress(key, mods, PhysicalKey.None, null);
        w.KeyRelease(key, mods, PhysicalKey.None, null);
        Dispatcher.UIThread.RunJobs();
    }

    public static async Task SettleAsync(int rounds = 20)
    {
        for (var i = 0; i < rounds; i++)
        {
            await Task.Delay(25);
            Dispatcher.UIThread.RunJobs();
        }
    }

    public static async Task WaitUntilAsync(Func<bool> condition, int timeoutMs = 5000)
    {
        var start = Environment.TickCount64;
        while (!condition() && Environment.TickCount64 - start < timeoutMs)
        {
            await SettleAsync(2);
        }
    }

    private readonly List<Window> _windows = [];

    /// <summary>Closes the window when the test ends.</summary>
    public T Track<T>(T window)
        where T : Window
    {
        _windows.Add(window);
        return window;
    }

    public void Dispose()
    {
        // Headless tests share one UI thread: leftover windows would keep watching and rendering. A test that opened
        // none (a plain [Fact] of a class with a fixture) must not touch the dispatcher: from a pool thread it could
        // start it on the wrong thread, and a later test then fails in 1 ms (CLAUDE.md, "Plain [Fact] and Avalonia").
        if (_windows.Count > 0)
        {
            Dispatcher.UIThread.Invoke(() =>
            {
                foreach (var window in _windows)
                {
                    window.Close();
                }
            });
        }
        Archives.DisposeAsync().AsTask().GetAwaiter().GetResult();
        try
        {
            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
        }
    }
}

internal sealed class FakeDialogs : IDialogService
{
    public string? NextPrompt { get; set; }

    public string? LastCopyTarget { get; private set; }

    /// <summary>Target typed into the next copy dialog (null = keep the suggestion).</summary>
    public string? NextCopyTarget { get; set; }

    public IReadOnlyList<string> LastSuggestions { get; private set; } = [];

    public List<string> Messages { get; } = [];

    public Task ShowMessageAsync(string title, string message)
    {
        Messages.Add(message);
        return Task.CompletedTask;
    }

    public NextCommander.App.Views.Dialogs.AboutInfo? LastAbout { get; private set; }

    public Task ShowAboutAsync(NextCommander.App.Views.Dialogs.AboutInfo info)
    {
        LastAbout = info;
        return Task.CompletedTask;
    }

    /// <summary>Answer of <see cref="ConfirmAsync"/> (default yes).</summary>
    public bool ConfirmAnswer { get; set; } = true;

    public int Confirmations { get; private set; }

    /// <summary>The messages of the confirmations asked.</summary>
    public List<string> ConfirmMessages { get; } = [];

    /// <summary>ChooseAsync: the buttons offered and the index answered (default -1: closed).</summary>
    public List<IReadOnlyList<string>> Choices { get; } = [];

    public int ChooseAnswer { get; set; } = -1;

    public Task<int> ChooseAsync(string title, string message, IReadOnlyList<string> buttons)
    {
        Choices.Add(buttons);
        Messages.Add(message);
        return Task.FromResult(ChooseAnswer);
    }

    /// <summary>The AI requests shown before sending (text) and the answers shown.</summary>
    public List<string> AiSent { get; } = [];

    public bool AiSendAnswer { get; set; } = true;

    public List<NextCommander.Core.Ai.AiAnswer> AiAnswers { get; } = [];

    public Task<bool> ConfirmAiSendAsync(string destination, string text)
    {
        AiSent.Add(text);
        return Task.FromResult(AiSendAnswer);
    }

    /// <summary>ChooseAiCommandAsync: the commands offered (command, explanation, button) and the answer (default: the command as offered).</summary>
    public List<(string Command, string Explanation, string UseText)> AiCommands { get; } = [];

    public Func<string, string?> AiCommandAnswer { get; set; } = command => command;

    public Task<string?> ChooseAiCommandAsync(string command, string explanation, NextCommander.Core.Ai.AiAnswer answer, string useText)
    {
        AiCommands.Add((command, explanation, useText));
        return Task.FromResult(AiCommandAnswer(command));
    }

    /// <summary>ChooseCommentsAsync: the suggestions shown, and the answer (default: every suggestion as it is).</summary>
    public List<IReadOnlyList<NextCommander.App.Views.Dialogs.CommentSuggestion>> CommentSuggestions { get; } = [];

    public Func<IReadOnlyList<NextCommander.App.Views.Dialogs.CommentSuggestion>, IReadOnlyList<(string Name, string Comment)>?> CommentAnswer { get; set; } =
        suggestions => [.. suggestions.Select(s => (s.Name, s.Suggested))];

    public Task<IReadOnlyList<(string Name, string Comment)>?> ChooseCommentsAsync(IReadOnlyList<NextCommander.App.Views.Dialogs.CommentSuggestion> suggestions, NextCommander.Core.Ai.AiAnswer answer)
    {
        CommentSuggestions.Add(suggestions);
        return Task.FromResult(CommentAnswer(suggestions));
    }

    /// <summary>ChooseAddToPoolAsync: the last request, and the answer (default: the first pool offered).</summary>
    public NextCommander.App.Views.Dialogs.AddToPoolRequest? LastAddToPool { get; private set; }

    public Func<NextCommander.App.Views.Dialogs.AddToPoolRequest, NextCommander.App.Views.Dialogs.AddToPoolAnswer?> AddToPoolHandler { get; set; } =
        request => request.Pools.Count == 0 ? null : new(request.Pools[0].Name, false);

    public Task<NextCommander.App.Views.Dialogs.AddToPoolAnswer?> ChooseAddToPoolAsync(NextCommander.App.Views.Dialogs.AddToPoolRequest request)
    {
        LastAddToPool = request;
        return Task.FromResult(AddToPoolHandler(request));
    }

    /// <summary>ShowUndoHistoryAsync: the last request, and the answer (default: closed).</summary>
    public NextCommander.App.Views.Dialogs.UndoHistoryRequest? LastUndoHistory { get; private set; }

    public Func<NextCommander.App.Views.Dialogs.UndoHistoryRequest, NextCommander.App.Services.UndoStep?> UndoHistoryHandler { get; set; } = _ => null;

    public Task<NextCommander.App.Services.UndoStep?> ShowUndoHistoryAsync(NextCommander.App.Views.Dialogs.UndoHistoryRequest request)
    {
        LastUndoHistory = request;
        return Task.FromResult(UndoHistoryHandler(request));
    }

    public Task ShowAiAnswerAsync(string title, NextCommander.Core.Ai.AiAnswer answer)
    {
        AiAnswers.Add(answer);
        return Task.CompletedTask;
    }

    public Task<bool> ConfirmUntilAsync(string title, string message, string okText, CancellationToken closeWhen) => ConfirmAsync(title, message, okText);

    public Task<bool> ConfirmAsync(string title, string message, string okText = "OK", NextCommander.App.Views.Dialogs.ConfirmOptions? options = null)
    {
        Confirmations++;
        ConfirmMessages.Add(message);
        LastConfirmOptions = options;
        CheckIcon(options?.Icon);
        return Task.FromResult(ConfirmAnswer);
    }

    /// <summary>
    /// An icon of the dialogs' look is path data: the real dialog parses it (a command's name instead of a path made
    /// nc_PdfDeletePages fail in the program while the tests passed; user's report, 20 December 2026).
    /// </summary>
    private static void CheckIcon(string? icon)
    {
        if (icon is not null)
        {
            Avalonia.Media.StreamGeometry.Parse(icon);
        }
    }

    /// <summary>The look asked for by the last confirmation.</summary>
    public NextCommander.App.Views.Dialogs.ConfirmOptions? LastConfirmOptions { get; private set; }

    /// <summary>The look asked for by the last text input.</summary>
    public NextCommander.App.Views.Dialogs.PromptOptions? LastPromptOptions { get; private set; }

    public bool? LastSelectBaseName { get; private set; }

    public Task<string?> PromptAsync(string title, string message, string initialText, bool selectBaseName = false, NextCommander.App.Views.Dialogs.PromptOptions? options = null)
    {
        LastSelectBaseName = selectBaseName;
        LastPromptOptions = options;
        CheckIcon(options?.Icon);
        CheckIcon(options?.FieldIcon);
        var result = NextPrompt;
        NextPrompt = null;
        return Task.FromResult(result);
    }

    /// <summary>The extras given to the last copy dialog.</summary>
    public Views.Dialogs.CopyDialogOptions? LastCopyOptions { get; private set; }

    /// <summary>Changes the answer of the next copy dialog (the advanced options).</summary>
    public Func<CopyDialogResult, CopyDialogResult>? NextCopyAnswer { get; set; }

    public int CopyQueueShown { get; private set; }

    public void ShowCopyQueue(JobQueue jobs, Func<Task> addSelection, Func<string, Task>? openFolder = null) => CopyQueueShown++;

    public int SshTunnelsShown { get; private set; }

    public void ShowSshTunnels(AppSettings settings, TunnelService tunnels, Action save) => SshTunnelsShown++;

    public List<Views.Connections.SshKeysRequest> SshKeysShown { get; } = [];

    public void ShowSshKeys(Views.Connections.SshKeysRequest request) => SshKeysShown.Add(request);

    public List<string?> NetworkToolsShown { get; } = [];

    public void ShowNetworkTools(Views.Tools.NetworkToolsRequest request) => NetworkToolsShown.Add(request.Host);

    /// <summary>How many copy / move dialogs were shown.</summary>
    public int CopyDialogsShown { get; private set; }

    public Task<CopyDialogResult?> ShowCopyDialogAsync(bool move, string description, string target, bool verifyDefault, IReadOnlyList<string> suggestions,
        Views.Dialogs.CopyDialogOptions? options = null)
    {
        CopyDialogsShown++;
        LastCopyOptions = options;
        LastCopyTarget = target;
        LastSuggestions = suggestions;
        var chosen = NextCopyTarget ?? target;
        NextCopyTarget = null;
        var answer = new CopyDialogResult(chosen, ConflictPolicy.Overwrite, false, null, false);
        if (NextCopyAnswer is { } change)
        {
            answer = change(answer);
            NextCopyAnswer = null;
        }
        return Task.FromResult<CopyDialogResult?>(answer);
    }

    /// <summary>Answer of the next save file dialog (null: cancelled).</summary>
    public string? NextSaveFile { get; set; }

    /// <summary>Answer of the next open file dialog (null: cancelled).</summary>
    public string? NextOpenFile { get; set; }

    public Task<string?> PickSaveFileAsync(string title, string suggestedName)
    {
        var answer = NextSaveFile;
        NextSaveFile = null;
        return Task.FromResult(answer);
    }

    public Task<string?> PickOpenFileAsync(string title)
    {
        var answer = NextOpenFile;
        NextOpenFile = null;
        return Task.FromResult(answer);
    }

    public Task<ConflictResponse> AskConflictAsync(ConflictRequest request) => Task.FromResult(new ConflictResponse(ConflictAction.Skip));

    public Task<ErrorAction> AskErrorAsync(JobError error) => Task.FromResult(ErrorAction.Cancel);

    public Task TrackJobAsync(FileJob job, Task running) => running;

    /// <summary>The answer of the permissions dialog (null: cancelled); it gets the entries and their permissions.</summary>
    public Func<IReadOnlyList<VfsEntry>, IReadOnlyList<FilePermissions>, PermissionChange?>? PermissionsHandler { get; set; }

    /// <summary>Copy share link: the request shown; the handler answers in place of the window (null: closed).</summary>
    public Views.Dialogs.ShareLinkRequest? LastShareLink { get; private set; }

    public Func<Views.Dialogs.ShareLinkRequest, Task<TimeSpan?>>? ShareLinkHandler { get; set; }

    public Task<TimeSpan?> ShowShareLinkDialogAsync(Views.Dialogs.ShareLinkRequest request)
    {
        LastShareLink = request;
        return ShareLinkHandler?.Invoke(request) ?? Task.FromResult<TimeSpan?>(null);
    }

    /// <summary>Convert to PDF...: the request shown; the handler answers (default: the request's own choices).</summary>
    public Views.Dialogs.ConvertToPdfRequest? LastConvertToPdf { get; private set; }

    public Func<Views.Dialogs.ConvertToPdfRequest, Views.Dialogs.ConvertToPdfChoice?>? ConvertToPdfHandler { get; set; }

    public Task<Views.Dialogs.ConvertToPdfChoice?> AskConvertToPdfAsync(Views.Dialogs.ConvertToPdfRequest request)
    {
        LastConvertToPdf = request;
        return Task.FromResult(ConvertToPdfHandler is { } handler ? handler(request) : new Views.Dialogs.ConvertToPdfChoice(request.Target, request.Existing));
    }

    /// <summary>The PDF page picker: the request shown; the handler answers (default: cancelled).</summary>
    public Views.Dialogs.PdfPagesRequest? LastPdfPages { get; private set; }

    public Func<Views.Dialogs.PdfPagesRequest, Views.Dialogs.PdfPagesChoice?>? PdfPagesHandler { get; set; }

    public Task<Views.Dialogs.PdfPagesChoice?> ChoosePdfPagesAsync(Views.Dialogs.PdfPagesRequest request)
    {
        LastPdfPages = request;
        return Task.FromResult(PdfPagesHandler?.Invoke(request));
    }

    /// <summary>The answer of the Windows permissions window (null: closed).</summary>
    public Func<VfsEntry, FilePermissions, PermissionChange?>? AclPermissionsHandler { get; set; }

    public Task<(PermissionChange? Change, bool ParentWanted)> ShowAclPermissionsAsync(VfsEntry entry, FilePermissions current) =>
        Task.FromResult((AclPermissionsHandler is { } handler ? handler(entry, current) : PermissionsHandler?.Invoke([entry], [current]), false));

    public Task<PermissionChange?> ShowPermissionsDialogAsync(IReadOnlyList<VfsEntry> entries, IReadOnlyList<FilePermissions> current) =>
        Task.FromResult(PermissionsHandler?.Invoke(entries, current));

    public ListerRequest? LastLister { get; private set; }

    public VfsEntry? LastEdited { get; private set; }

    public FindFilesRequest? LastFind { get; private set; }

    public void ShowLister(ListerRequest request) => LastLister = request;

    public JobQueue? LastTransferManager { get; private set; }

    public void ShowTransferManager(JobQueue jobs) => LastTransferManager = jobs;

    /// <summary>Runs inside the fake settings dialog: change settings and call the callback.</summary>
    public Action<AppSettings, Action, IReadOnlyList<(string Text, Func<Task> Action)>>? SettingsEditor { get; set; }

    public string? LastSettingsSearch { get; private set; }

    /// <summary>The restore window: what it was given; its answer (null: closed).</summary>
    public NextCommander.App.Views.Dialogs.RestoreBackupsRequest? LastRestore { get; private set; }

    public Func<NextCommander.App.Views.Dialogs.RestoreBackupsRequest, NextCommander.App.Views.Dialogs.RestoreChoice?>? RestoreHandler { get; set; }

    public Task<NextCommander.App.Views.Dialogs.RestoreChoice?> ShowRestoreBackupsAsync(NextCommander.App.Views.Dialogs.RestoreBackupsRequest request)
    {
        LastRestore = request;
        return Task.FromResult(RestoreHandler?.Invoke(request));
    }

    public Task ShowSettingsAsync(AppSettings settings, Action changed, IReadOnlyList<(string Text, Func<Task> Action)> extraActions, string? search = null)
    {
        LastSettingsSearch = search;
        SettingsEditor?.Invoke(settings, changed, extraActions);
        return Task.CompletedTask;
    }

    public (VfsEntry Entry, Func<Task<NextCommander.App.Views.Dialogs.SpaceInfo>>? Measure)? LastProperties { get; private set; }

    public Task ShowPropertiesAsync(VfsEntry entry, Func<Task<NextCommander.App.Views.Dialogs.SpaceInfo>>? measure)
    {
        LastProperties = (entry, measure);
        return Task.CompletedTask;
    }

    /// <summary>Answer of the next comment dialog (null = cancel).</summary>
    public string? NextComment { get; set; }

    public Task<string?> EditCommentAsync(string name, string? current) => Task.FromResult(NextComment);

    public Action<List<NextCommander.Core.Columns.ColumnSet>>? ColumnSetEditor { get; set; }

    public Task EditColumnSetsAsync(List<NextCommander.Core.Columns.ColumnSet> sets, IReadOnlyList<NextCommander.Core.Columns.ColumnField> fields, Action? applied = null)
    {
        ColumnSetEditor?.Invoke(sets);
        return Task.CompletedTask;
    }

    /// <summary>Logins handed out in order (null = cancel).</summary>
    public Queue<(string Password, bool Save)?> Logins { get; } = new();

    public bool TrustFingerprints { get; set; } = true;

    public RemoteConnection? NextConnection { get; set; }

    public (string? Current, string? New)? NextMasterPassword { get; set; }

    public Task<(string Password, bool Save)?> PromptLoginAsync(RemoteConnection connection, bool retry) =>
        Task.FromResult(Logins.Count > 0 ? Logins.Dequeue() : null);

    public Task<bool> ConfirmFingerprintAsync(string host, string fingerprint, string description, bool changed, CancellationToken closeWhen = default) => Task.FromResult(TrustFingerprints);

    /// <summary>The last connection manager opened.</summary>
    public NextCommander.App.Views.Connections.ConnectionManagerRequest? LastManager { get; private set; }

    /// <summary>
    /// The connection manager: for Network > New connection the type is noted and <see cref="NextNewConnection"/> is
    /// "entered" (added and saved); otherwise <see cref="NextConnection"/> is chosen.
    /// </summary>
    public Task<NextCommander.App.Views.Connections.ConnectionManagerResult?> ShowConnectionManagerAsync(NextCommander.App.Views.Connections.ConnectionManagerRequest request)
    {
        LastManager = request;
        if (request.NewProtocol is { } protocol)
        {
            LastNewConnection = protocol;
            if (NextNewConnection is not { } created)
            {
                return Task.FromResult<NextCommander.App.Views.Connections.ConnectionManagerResult?>(null);
            }
            request.Settings.Connections.Add(created);
            request.Save();
            return Task.FromResult<NextCommander.App.Views.Connections.ConnectionManagerResult?>(new([created], false));
        }
        return Task.FromResult(NextConnection is { } chosen ? new NextCommander.App.Views.Connections.ConnectionManagerResult([chosen], false) : null);
    }

    public Task<(string? Current, string? New)?> ShowMasterPasswordDialogAsync(bool hasMaster) => Task.FromResult(NextMasterPassword);

    public IReadOnlyList<VfsEntry>? LastMultiRename { get; private set; }

    public (VfsPath Left, VfsPath Right)? LastSync { get; private set; }

    public (VfsEntry Left, VfsEntry Right)? LastCompare { get; private set; }

    public AttributeChange? NextAttributes { get; set; }

    public (NextCommander.Core.Tools.ChecksumKind Kind, string? SingleFileName)? NextChecksum { get; set; }

    public void ShowMultiRename(IReadOnlyList<VfsEntry> entries, ToolContext context, Func<Task> refresh) => LastMultiRename = entries;

    public void ShowSyncDirs(VfsPath left, VfsPath right, ToolContext context, bool byContent = false)
    {
        LastSync = (left, right);
        LastSyncByContent = byContent;
    }

    public bool LastSyncByContent { get; private set; }

    public void ShowCompare(VfsEntry left, VfsEntry right, ToolContext context) => LastCompare = (left, right);

    /// <summary>The last verify checksums window asked for (its job is run by the test).</summary>
    public Views.Dialogs.VerifyChecksumsRequest? LastVerify { get; private set; }

    public void ShowVerifyChecksums(Views.Dialogs.VerifyChecksumsRequest request) => LastVerify = request;

    public Task<AttributeChange?> ShowAttributesDialogAsync(IReadOnlyList<VfsEntry> entries) => Task.FromResult(NextAttributes);

    /// <summary>The install window's request (macOS disk images); the test opens the window itself.</summary>
    public NextCommander.App.Views.Dialogs.InstallAppRequest? LastInstallRequest { get; set; }

    /// <summary>The welcome tour's pages, each time it was shown.</summary>
    public List<IReadOnlyList<WelcomeTourStep>> Tours { get; } = [];

    public Task ShowWelcomeTourAsync(IReadOnlyList<WelcomeTourStep> steps)
    {
        Tours.Add(steps);
        return Task.CompletedTask;
    }

    public NextCommander.App.Views.Dialogs.InstallPackageRequest? LastPackageRequest { get; private set; }

    public Task ShowInstallPackageAsync(NextCommander.App.Views.Dialogs.InstallPackageRequest request)
    {
        LastPackageRequest = request;
        return Task.CompletedTask;
    }

    public Task ShowInstallAppAsync(NextCommander.App.Views.Dialogs.InstallAppRequest request)
    {
        LastInstallRequest = request;
        return Task.CompletedTask;
    }

    /// <summary>The checksum dialog: with <see cref="NextChecksum"/> its job runs (one file by that name, or a file each).</summary>
    public async Task<NextCommander.Core.Tools.CreateChecksumsJob?> ShowChecksumDialogAsync(Views.Dialogs.ChecksumDialogRequest request)
    {
        if (NextChecksum is not { } next)
        {
            return null;
        }
        var job = request.MakeJob(new Views.Dialogs.ChecksumChoice(next.Kind,
            next.SingleFileName is null ? Views.Dialogs.ChecksumOutput.EachFile : Views.Dialogs.ChecksumOutput.OneFile,
            next.SingleFileName is null ? null : request.Folder.Combine(next.SingleFileName), false));
        await job.RunAsync();
        return job;
    }

    /// <summary>Answer of the next pack dialog (null = cancel).</summary>
    public PackDialogResult? NextPack { get; set; }

    public string? LastPackTarget { get; private set; }

    public Task<PackDialogResult?> ShowPackDialogAsync(string description, string target, NextCommander.Vfs.Archive.PackFormat format, PackDialogInput? input = null)
    {
        LastPackTarget = target;
        return Task.FromResult(NextPack);
    }

    /// <summary>Passwords handed out in order (null = cancel).</summary>
    public Queue<string?> Passwords { get; } = new();

    public Task<string?> PromptPasswordAsync(string title, string message) =>
        Task.FromResult(Passwords.Count > 0 ? Passwords.Dequeue() : null);

    public void ShowEditor(VfsEntry entry, ToolContext context) => LastEdited = entry;

    public void ShowFindFiles(FindFilesRequest request) => LastFind = request;

    /// <summary>What Network > New connection "enters" (null: cancelled).</summary>
    public RemoteConnection? NextNewConnection { get; set; }

    public RemoteProtocol? LastNewConnection { get; private set; }

    public DuplicatesRequest? LastDuplicates { get; private set; }

    public void ShowDuplicates(DuplicatesRequest request) => LastDuplicates = request;



    /// <summary>Chooses from quick lists (history, tab list, command browser); null = cancel.</summary>
    public Func<IReadOnlyList<QuickListItem>, QuickListResult?>? QuickListHandler { get; set; }

    public IReadOnlyList<QuickListItem> LastQuickList { get; private set; } = [];

    public string? NextHotkey { get; set; }

    public ButtonDefinition? NextButton { get; set; }

    public VfsPath? NextTreePath { get; set; }

    public NextCommander.App.Views.Dialogs.PluginsRequest? LastPlugins { get; private set; }

    public NextCommander.App.Views.Dialogs.SystemInfo? LastSystemInfo { get; private set; }

    public NextCommander.App.Views.Dialogs.FolderHistoryRequest? LastFolderHistory { get; private set; }

    public NextCommander.App.Views.Dialogs.CommandBrowserRequest? LastCommandBrowser { get; private set; }

    public Task ShowCommandBrowserAsync(NextCommander.App.Views.Dialogs.CommandBrowserRequest request)
    {
        LastCommandBrowser = request;
        return Task.CompletedTask;
    }

    public Task ShowFolderHistoryAsync(NextCommander.App.Views.Dialogs.FolderHistoryRequest request)
    {
        LastFolderHistory = request;
        return Task.CompletedTask;
    }

    public NextCommander.App.Views.Dialogs.FrequentFoldersRequest? LastFrequentFolders { get; private set; }

    public Task ShowFrequentFoldersAsync(NextCommander.App.Views.Dialogs.FrequentFoldersRequest request)
    {
        LastFrequentFolders = request;
        return Task.CompletedTask;
    }

    /// <summary>The last merge window asked for; its answer (resolved and saved).</summary>
    public (VfsEntry Output, NextCommander.App.Views.Tools.MergeSources? Sources)? LastMerge { get; private set; }

    public bool NextMergeResolved { get; set; }

    public Task<bool> ShowMergeAsync(VfsEntry output, NextCommander.App.Views.Tools.MergeSources? sources, ToolContext context)
    {
        LastMerge = (output, sources);
        return Task.FromResult(NextMergeResolved);
    }

    public NextCommander.App.Views.Dialogs.MacrosRequest? LastMacros { get; private set; }

    public Task ShowMacrosAsync(NextCommander.App.Views.Dialogs.MacrosRequest request)
    {
        LastMacros = request;
        return Task.CompletedTask;
    }

    public Task ShowSystemInfoAsync(NextCommander.App.Views.Dialogs.SystemInfo info, Func<Task> openSettingsFolder)
    {
        LastSystemInfo = info;
        return Task.CompletedTask;
    }

    public Task ShowPluginsAsync(NextCommander.App.Views.Dialogs.PluginsRequest request)
    {
        LastPlugins = request;
        return Task.CompletedTask;
    }

    /// <summary>What a searching list is asked for (each in turn; the rows of the last go to <see cref="QuickListHandler"/>).</summary>
    public List<string> QuickSearches { get; } = [];

    public async Task<QuickListResult?> SearchQuickListAsync(string title, IReadOnlyList<QuickListItem> items,
        Func<string, CancellationToken, Task<IReadOnlyList<QuickListItem>>> search, IReadOnlyList<string>? actions = null)
    {
        var rows = items;
        foreach (var text in QuickSearches)
        {
            rows = await search(text, CancellationToken.None);
        }
        LastQuickList = rows;
        return QuickListHandler?.Invoke(rows);
    }

    public Task<QuickListResult?> ShowQuickListAsync(string title, IReadOnlyList<QuickListItem> items, IReadOnlyList<string>? actions = null)
    {
        LastQuickList = items;
        return Task.FromResult(QuickListHandler?.Invoke(items));
    }

    public Task<string?> CaptureHotkeyAsync(string commandName) => Task.FromResult(NextHotkey);

    public Task<ButtonDefinition?> EditButtonAsync(ButtonDefinition? existing) => Task.FromResult(NextButton);

    public Task<bool> EditHotlistAsync(List<HotlistEntry> hotlist, string? activeFolder = null, string? otherFolder = null) => Task.FromResult(false);

    /// <summary>Answer of the button bar editor (null = cancel); the buttons it was given.</summary>
    public NextCommander.App.Views.Dialogs.ButtonBarEdit? NextButtonBar { get; set; }

    public IReadOnlyList<ButtonDefinition>? LastButtonBar { get; private set; }

    public Task<NextCommander.App.Views.Dialogs.ButtonBarEdit?> EditButtonBarAsync(string title, IReadOnlyList<ButtonDefinition> buttons, int iconSize, bool vertical,
        Func<ButtonDefinition, int, Avalonia.Controls.Control?> icon)
    {
        LastButtonBar = buttons;
        return Task.FromResult(NextButtonBar);
    }

    public Task<VfsPath?> ShowTreeAsync(PanelViewModel panel) => Task.FromResult(NextTreePath);
}

/// <summary>In-memory provider "mem://": large listings and a directory that always fails with access denied.</summary>
internal sealed class MemoryProvider : IFileSystemProvider
{
    private readonly Dictionary<string, List<VfsEntry>> _dirs = new(StringComparer.Ordinal);

    public string Scheme => "mem";

    public ProviderCapabilities Capabilities => ProviderCapabilities.Read;

    public VfsPath Add(string dir, string name, bool isDirectory = false, long size = 0)
    {
        var parent = VfsPath.Create("mem", "host", dir);
        var path = parent.Combine(name);
        if (!_dirs.TryGetValue(parent.Path, out var list))
        {
            _dirs[parent.Path] = list = [];
        }
        list.Add(new VfsEntry { Name = name, Path = path, IsDirectory = isDirectory, Size = size, LastWriteTime = new DateTime(2024, 1, 1) });
        if (isDirectory && !_dirs.ContainsKey(path.Path))
        {
            _dirs[path.Path] = [];
        }
        return path;
    }

    public Task<IReadOnlyList<VfsEntry>> ListAsync(VfsPath directory, CancellationToken cancellationToken)
    {
        if (directory.Path.EndsWith("/denied", StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException("Access is denied.");
        }
        return _dirs.TryGetValue(directory.Path, out var list)
            ? Task.FromResult<IReadOnlyList<VfsEntry>>(list)
            : throw new DirectoryNotFoundException(directory.Path);
    }

    public Task<VfsEntry?> GetEntryAsync(VfsPath path, CancellationToken cancellationToken) =>
        Task.FromResult(path.Parent is { } p && _dirs.TryGetValue(p.Path, out var list) ? list.FirstOrDefault(e => e.Path == path) : null);

    public Task<Stream> OpenReadAsync(VfsPath path, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task<Stream> OpenWriteAsync(VfsPath path, bool overwrite, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task CreateDirectoryAsync(VfsPath path, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task DeleteAsync(VfsPath path, bool recursive, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task MoveAsync(VfsPath source, VfsPath destination, bool overwrite, CancellationToken cancellationToken) => throw new NotSupportedException();

    public Task SetTimesAsync(VfsPath path, DateTime? creationTime, DateTime? lastWriteTime, CancellationToken cancellationToken) => throw new NotSupportedException();
}
