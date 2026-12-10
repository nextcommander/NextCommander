using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using NextCommander.App.Services.Design;
using NextCommander.Core.Formatting;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Views.Dialogs;

/// <summary>Occupied space of a selection (Ctrl+L, folder sizes in "Properties").</summary>
public sealed record SpaceInfo(long Bytes, int Files, int Folders);

/// <summary>File properties where the operating system has no dialog (archives, servers, Linux, macOS).</summary>
public sealed class PropertiesDialog : DialogWindow
{
    private readonly TextBlock _size = new();

    public PropertiesDialog(VfsEntry entry, Func<Task<SpaceInfo>>? measure)
        : base("Properties — " + entry.Name, 500)
    {
        var kind = entry.IsDirectory ? "Folder" : entry.Extension.Length == 0 ? "File" : entry.Extension.ToUpperInvariant() + " file";
        SetHeader(entry.IsDirectory ? Nc.Icons.Folder : Nc.Icons.File, entry.Name, kind);
        var rows = new StackPanel();
        void Add(string label, Control value)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("110,*"), Margin = new Thickness(12, 8) };
            var caption = new TextBlock { Text = label, Classes = { "nc-meta" }, VerticalAlignment = VerticalAlignment.Top };
            Grid.SetColumn(value, 1);
            row.Children.Add(caption);
            row.Children.Add(value);
            rows.Children.Add(new Border
            {
                BorderThickness = new Thickness(0, rows.Children.Count == 0 ? 0 : 1, 0, 0),
                [!Border.BorderBrushProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("NcLineBrush"),
                Child = row,
            });
        }
        TextBlock Text(string? text) => new SelectableTextBlock { Text = text ?? "—", TextWrapping = TextWrapping.Wrap };
        string Date(DateTime? d) => d is { Year: > 1980 } v ? v.ToString("dddd, d MMMM yyyy HH:mm:ss", CultureInfo.CurrentCulture) : "—";

        Add("Name", Text(entry.Name));
        Add("Location", Text(entry.Path.Parent?.ToDisplayString()));
        Add("Type", Text(kind));
        _size.Text = entry.IsDirectory ? "calculating..." : $"{SizeFormatter.Human(entry.Size)} ({entry.Size:N0} bytes)";
        Add("Size", _size);
        if (entry.IsLink)
        {
            Add("Link target", Text(entry.LinkTarget));
        }
        Add("Modified", Text(Date(entry.LastWriteTime)));
        Add("Created", Text(Date(entry.CreationTime)));
        Add("Last accessed", Text(Date(entry.LastAccessTime)));
        var flags = new[] { (EntryAttributes.ReadOnly, "read-only"), (EntryAttributes.Hidden, "hidden"), (EntryAttributes.System, "system"),
            (EntryAttributes.Archive, "archive"), (EntryAttributes.Compressed, "compressed"), (EntryAttributes.Encrypted, "encrypted") }
            .Where(f => entry.Attributes.HasFlag(f.Item1)).Select(f => f.Item2).ToList();
        Add("Attributes", Text(flags.Count == 0 ? "none" : string.Join(", ", flags)));
        if (entry.UnixMode is { } mode)
        {
            Add("Permissions", Text(UnixPermissions(mode)));
        }
        foreach (var flag in flags.Where(f => f is "read-only" or "hidden" or "system" or "encrypted"))
        {
            HeaderTags!.Children.Add(new Border
            {
                Classes = { "nc-tag" },
                Margin = new Thickness(0, 0, 6, 0),
                Child = new TextBlock { Text = flag },
            });
            HeaderTags.IsVisible = true;
        }
        Body.Children.Add(new Border { Classes = { "nc-card" }, Padding = new Thickness(0), ClipToBounds = true, Child = rows });
        AddButton("Close", Close, isDefault: true, isCancel: true);
        if (entry.IsDirectory && measure is not null)
        {
            Opened += async (_, _) =>
            {
                var info = await measure();
                _size.Text = $"{SizeFormatter.Human(info.Bytes)} ({info.Bytes:N0} bytes) — {info.Files:N0} files, {info.Folders:N0} folders";
            };
        }
    }

    public string SizeText => _size.Text ?? string.Empty;

    /// <summary>"rwxr-xr-x (755)".</summary>
    public static string UnixPermissions(UnixFileMode mode)
    {
        var bits = (int)mode;
        var chars = new char[9];
        var letters = "rwxrwxrwx";
        for (var i = 0; i < 9; i++)
        {
            chars[i] = (bits & (1 << (8 - i))) != 0 ? letters[i] : '-';
        }
        return $"{new string(chars)} ({Convert.ToString(bits & 0x1FF, 8)})";
    }
}

/// <summary>Ctrl+Z: comment of a file (descript.ion), several lines allowed.</summary>
public sealed class CommentDialog : DialogWindow
{
    private readonly TextBox _text;

    public CommentDialog(string name, string? current)
        : base("Comment — " + name, 520)
    {
        SetHeader(Nc.Icons.Comment, "Comment", name, translateMeta: false);
        _text = new TextBox { Text = current, AcceptsReturn = true, Height = 96, TextWrapping = TextWrapping.Wrap };
        Avalonia.Automation.AutomationProperties.SetName(_text, "Comment");
        var field = new StackPanel { Spacing = 7 };
        field.Children.Add(new TextBlock { Text = "Comment (descript.ion; deleted if left empty):", Classes = { "nc-label" }, TextWrapping = TextWrapping.Wrap });
        _text.VerticalContentAlignment = VerticalAlignment.Top;
        _text.Padding = new Thickness(0, 9, 6, 9);
        var combo = Nc.Combo(_text, Nc.Icons.Lines);
        if (combo.Child is DockPanel { Children: [Border lead, ..] })
        {
            lead.VerticalAlignment = VerticalAlignment.Top;
            lead.Margin = new Thickness(0, 11, 0, 0);
        }
        field.Children.Add(combo);
        Body.Children.Add(field);
        AddButton("Save", Save, isDefault: true);
        AddButton("Cancel", Close, isCancel: true);
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.Control)
            {
                e.Handled = true;
                Save();
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Opened += (_, _) =>
        {
            _text.Focus();
            _text.SelectAll();
        };
    }

    public TextBox Box => _text;

    private void Save()
    {
        Result = _text.Text ?? string.Empty;
        Close();
    }

    public string? Result { get; private set; }
}
