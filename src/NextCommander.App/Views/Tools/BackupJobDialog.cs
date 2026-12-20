using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using NextCommander.App.Views.Dialogs;
using NextCommander.Core.Backup;
using L = NextCommander.Core.Localization.Localizer;

namespace NextCommander.App.Views.Tools;

/// <summary>
/// The form of a backup job (New... / Edit... of the backups window): name, source and target with the folder tree,
/// mirror or backup, compare by content, excluded names, the schedule, the days versions are kept. OK stays off while
/// <see cref="BackupJobDefinition.Problem"/> says something; the result is a new definition (the original is not changed).
/// </summary>
public sealed class BackupJobDialog : Window
{
    private readonly BackupJobDefinition _edited;
    private readonly Func<Window, string?, string, Task<string?>>? _pickFolder;
    private readonly TextBox _name = new() { Classes = { "noloc" } };
    private readonly TextBox _source = new() { Classes = { "noloc" }, PlaceholderText = "a folder of this computer or of a server" };
    private readonly TextBox _target = new() { Classes = { "noloc" }, PlaceholderText = "a folder, or a server's: sftp://server/backup" };
    private readonly ComboBox _mode = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly CheckBox _byContent = new() { Content = "Compare files of the same size and time by their contents too (slow, exact)" };
    private readonly TextBox _exclude = new() { Classes = { "noloc" }, PlaceholderText = "e.g. *.tmp node_modules/ .DS_Store" };
    private readonly ComboBox _schedule = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _at = new() { Width = 90, Classes = { "noloc" }, PlaceholderText = "02:30" };
    private readonly ComboBox _day = new() { MinWidth = 150 };
    private readonly TextBox _keepDays = new() { Width = 70, Classes = { "noloc" } };
    private readonly CheckBox _whileClosed = new() { Content = "Also run while NextCommander is closed (a system task starts it every hour)" };
    private readonly Control _whenRow;
    private readonly TextBlock _problem = new() { Foreground = Brushes.IndianRed, FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private readonly Button _ok = new() { Content = "OK", IsDefault = true, Classes = { "dialog" } };

    private static readonly DayOfWeek[] s_days = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday];

    public BackupJobDialog(BackupJobDefinition? original, Func<Window, string?, string, Task<string?>>? pickFolder)
    {
        _edited = original?.Clone() ?? new BackupJobDefinition();
        _pickFolder = pickFolder;
        Title = original is null ? "New backup job" : "Edit backup job";
        Width = 620;
        SizeToContent = SizeToContent.Height;
        MinWidth = 480;
        CanResize = true;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        _mode.ItemsSource = new[] { L.T("Backup: copy new and changed files, never delete"), L.T("Mirror: make the target like the source (deletes too)") };
        _schedule.ItemsSource = new[] { L.T("By hand only"), L.T("Every hour"), L.T("Every day"), L.T("Every week") };
        _day.ItemsSource = s_days.Select(d => L.T(d.ToString())).ToArray();

        _name.Text = _edited.Name;
        _source.Text = _edited.Source;
        _target.Text = _edited.Target;
        _mode.SelectedIndex = _edited.Mode == BackupMode.Mirror ? 1 : 0;
        _byContent.IsChecked = _edited.ByContent;
        _exclude.Text = _edited.Exclude;
        _schedule.SelectedIndex = (int)_edited.Schedule;
        _at.Text = _edited.At;
        _day.SelectedIndex = Array.IndexOf(s_days, _edited.Day);
        _keepDays.Text = _edited.KeepVersionsDays.ToString(CultureInfo.InvariantCulture);
        _whileClosed.IsChecked = _edited.RunWhileClosed;

        var when = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        when.Children.AddRange([
            new TextBlock { Text = "At", VerticalAlignment = VerticalAlignment.Center }, _at,
            new TextBlock { Text = "on", VerticalAlignment = VerticalAlignment.Center }, _day,
        ]);
        _whenRow = when;
        var keep = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        keep.Children.AddRange([_keepDays, new TextBlock { Text = "days (0: replaced and deleted files are not kept; versions kept before go after 30 days)", VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 }]);

        var form = new StackPanel { Margin = new Thickness(20, 16) };
        form.Children.AddRange([
            DialogLook.Field("Name", _name),
            DialogLook.Field("Source folder", WithPicker(_source, "Source folder")),
            DialogLook.Field("Target folder", WithPicker(_target, "Target folder")),
            DialogLook.Field("Mode", _mode),
            new Border { Child = _byContent, Margin = new Thickness(0, 0, 0, 14) },
            DialogLook.Field("Excluded names (a name ending in / is a folder)", _exclude),
            DialogLook.Field("Runs", _schedule),
            new Border { Child = _whenRow, Margin = new Thickness(0, 0, 0, 14) },
            new Border { Child = _whileClosed, Margin = new Thickness(0, 0, 0, 14) },
            DialogLook.Field("Keep replaced and deleted files in the target's .nc-versions folder for", keep),
            _problem,
        ]);

        var cancel = new Button { Content = "Cancel", IsCancel = true, Classes = { "dialog" } };
        cancel.Click += (_, _) => Close(null);
        _ok.Click += (_, _) => Accept();
        var root = new DockPanel();
        var header = DialogLook.Header("MiDrive", Title, "A folder copied to another place, on a schedule or by hand.");
        var footer = DialogLook.Footer("Any place works: a local folder, a server, a cloud drive.", cancel, _ok);
        DockPanel.SetDock(header, Dock.Top);
        DockPanel.SetDock(footer, Dock.Bottom);
        root.Children.AddRange([header, footer, new ScrollViewer { Content = form }]);
        Content = root;

        foreach (var box in new[] { _name, _source, _target, _exclude, _at, _keepDays })
        {
            box.TextChanged += (_, _) => Check();
        }
        _mode.SelectionChanged += (_, _) => Check();
        _schedule.SelectionChanged += (_, _) => Check();
        _day.SelectionChanged += (_, _) => Check();
        _byContent.IsCheckedChanged += (_, _) => Check();
        _whileClosed.IsCheckedChanged += (_, _) => Check();
        Opened += (_, _) => _name.Focus();
        Check();
    }

    /// <summary>The definition as the form has it now (tests).</summary>
    public BackupJobDefinition Edited => _edited;

    /// <summary>What the form says is wrong (tests).</summary>
    public string ProblemText => _problem.Text ?? string.Empty;

    /// <summary>Sets the form's fields (tests).</summary>
    public void Fill(string name, string source, string target, BackupMode mode, BackupSchedule schedule = BackupSchedule.Manual, string at = "02:00", int keepDays = 30)
    {
        _name.Text = name;
        _source.Text = source;
        _target.Text = target;
        _mode.SelectedIndex = mode == BackupMode.Mirror ? 1 : 0;
        _schedule.SelectedIndex = (int)schedule;
        _at.Text = at;
        _keepDays.Text = keepDays.ToString(CultureInfo.InvariantCulture);
        Check();
    }

    /// <summary>The switch "Also run while NextCommander is closed" (tests).</summary>
    public CheckBox WhileClosedSwitch => _whileClosed;

    private Control WithPicker(TextBox box, string title)
    {
        var browse = new Button { Content = "...", Margin = new Thickness(6, 0, 0, 0) };
        ToolTip.SetTip(browse, "Choose a folder");
        browse.Click += async (_, _) =>
        {
            if (_pickFolder is not null && await _pickFolder(this, box.Text, L.T(title)) is { } picked)
            {
                box.Text = picked;
            }
        };
        browse.IsVisible = _pickFolder is not null;
        var line = new DockPanel();
        DockPanel.SetDock(browse, Dock.Right);
        line.Children.AddRange([browse, box]);
        return line;
    }

    /// <summary>Reads the form into the definition and shows the first problem.</summary>
    private void Check()
    {
        _edited.Name = (_name.Text ?? string.Empty).Trim();
        _edited.Source = (_source.Text ?? string.Empty).Trim();
        _edited.Target = (_target.Text ?? string.Empty).Trim();
        _edited.Mode = _mode.SelectedIndex == 1 ? BackupMode.Mirror : BackupMode.Backup;
        _edited.ByContent = _byContent.IsChecked == true;
        _edited.Exclude = (_exclude.Text ?? string.Empty).Trim();
        _edited.Schedule = _schedule.SelectedIndex is >= 0 and <= 3 ? (BackupSchedule)_schedule.SelectedIndex : BackupSchedule.Manual;
        _edited.At = (_at.Text ?? string.Empty).Trim();
        _edited.Day = _day.SelectedIndex >= 0 ? s_days[_day.SelectedIndex] : DayOfWeek.Sunday;
        var days = int.TryParse(_keepDays.Text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : -1;
        _edited.KeepVersionsDays = days;
        _whenRow.IsVisible = _edited.Schedule is BackupSchedule.Daily or BackupSchedule.Weekly;
        _day.IsVisible = _edited.Schedule == BackupSchedule.Weekly;
        _whileClosed.IsVisible = _edited.Schedule != BackupSchedule.Manual;
        _edited.RunWhileClosed = _whileClosed.IsVisible && _whileClosed.IsChecked == true;
        if (_whenRow is StackPanel row && row.Children.Count > 2)
        {
            row.Children[2].IsVisible = _day.IsVisible; // "on"
        }
        var problem = days < 0 ? "The days to keep versions must be a whole number (0 or more)." : _edited.Problem();
        _problem.Text = problem is null ? string.Empty : L.T(problem);
        _problem.IsVisible = problem is not null;
        _ok.IsEnabled = problem is null;
    }

    /// <summary>OK: the definition, when it has no problem.</summary>
    public void Accept()
    {
        Check();
        if (_ok.IsEnabled)
        {
            Close(_edited);
        }
    }
}
