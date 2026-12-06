using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;
using NextCommander.Core.Imaging;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Views.Dialogs;

/// <summary>What the picture tool's window shows: the pictures, how many files are left out, the last settings, the other panel's folder.</summary>
public sealed record PictureToolRequest(IReadOnlyList<VfsEntry> Pictures, int LeftOut, PictureOptions Options, string? OtherFolder);

/// <summary>
/// Tools > Picture tool (user's request, 6 December 2026): size, format, turn and where the results go; Start returns
/// the settings (the job runs in the main window with its progress and Ctrl+Z).
/// </summary>
public sealed class PictureToolDialog : DialogWindow
{
    private static readonly string[] s_sizes = ["Keep the size", "Longest side", "Fit inside", "Percent"];
    private static readonly string[] s_formats = ["Keep the format", "JPEG", "PNG", "WebP"];
    private static readonly string[] s_turns = ["Do not turn", "90° clockwise", "180°", "90° counterclockwise", "Mirror left to right", "Mirror top to bottom"];

    private readonly PictureToolRequest _request;
    private readonly ComboBox _size = Combo(s_sizes);
    private readonly NumericUpDown _longest = Number(1, 100_000, "px");
    private readonly NumericUpDown _width = Number(1, 100_000, "px");
    private readonly NumericUpDown _height = Number(1, 100_000, "px");
    private readonly NumericUpDown _percent = Number(1, 1000, "%");
    private readonly CheckBox _enlarge = new() { Content = "Make smaller pictures bigger too" };
    private readonly ComboBox _format = Combo(s_formats);
    private readonly NumericUpDown _quality = Number(1, 100, null);
    private readonly ComboBox _turn = Combo(s_turns);
    private readonly CheckBox _autoOrient = new() { Content = "Turn by the camera's orientation (EXIF)" };
    private readonly CheckBox _keepMetadata = new() { Content = "Keep the EXIF data (JPEG to JPEG)" };
    private readonly RadioButton _toOther = new() { GroupName = "pictureOutput" };
    private readonly RadioButton _toSame = new() { GroupName = "pictureOutput", Content = "Next to the original, with a suffix" };
    private readonly RadioButton _replace = new() { GroupName = "pictureOutput", Content = "In place of the original (local originals go to the Recycle Bin)" };
    private readonly TextBox _suffix = new() { Width = 140, Classes = { "noloc" } };
    private readonly StackPanel _sizeValues = new() { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _sample = new() { TextWrapping = TextWrapping.Wrap, Classes = { "noloc" } };
    private readonly Button _start;
    private bool _loading = true;

    public PictureToolDialog(PictureToolRequest request)
        : base("Picture tool", 620)
    {
        _request = request;
        Body.Spacing = 12;
        var count = new TextBlock { Text = request.Pictures.Count == 1 ? "1 picture" : $"{request.Pictures.Count} pictures", FontWeight = FontWeight.SemiBold };
        Body.Children.Add(count);
        if (request.LeftOut > 0)
        {
            var leftOut = new TextBlock { Text = $"{request.LeftOut} other files are left out (not pictures the tool reads).", TextWrapping = TextWrapping.Wrap };
            leftOut[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcMutedBrush");
            Body.Children.Add(leftOut);
        }

        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 14, RowSpacing = 10 };
        void Row(string label, Control control)
        {
            var row = grid.RowDefinitions.Count;
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var text = new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetRow(text, row);
            Grid.SetRow(control, row);
            Grid.SetColumn(control, 1);
            grid.Children.Add(text);
            grid.Children.Add(control);
        }
        Row("Size", new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { _size, _sizeValues } });
        Row(string.Empty, _enlarge);
        Row("Format", new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Children = { _format, new TextBlock { Text = "Quality", VerticalAlignment = VerticalAlignment.Center }, _quality },
        });
        Row("Turn", _turn);
        Row(string.Empty, _autoOrient);
        Row(string.Empty, _keepMetadata);
        Body.Children.Add(grid);

        Body.Children.Add(new TextBlock { Text = "Save to", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
        _toOther.Content = request.OtherFolder is { } folder ? $"The other panel: {folder}" : "The other panel";
        _toOther.IsEnabled = request.OtherFolder is not null;
        Body.Children.Add(_toOther);
        Body.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { _toSame, _suffix } });
        Body.Children.Add(_replace);
        _sample[!TextBlock.ForegroundProperty] = new DynamicResourceExtension("NcMutedBrush");
        Body.Children.Add(_sample);

        AddButton("Cancel", Close, isCancel: true);
        _start = AddButton("Start", Start, isDefault: true);

        Show(request.Options);
        foreach (var combo in new[] { _size, _format, _turn })
        {
            combo.SelectionChanged += (_, _) => Changed();
        }
        foreach (var number in new[] { _longest, _width, _height, _percent, _quality })
        {
            number.ValueChanged += (_, _) => Changed();
        }
        foreach (var check in new ToggleButton[] { _enlarge, _autoOrient, _keepMetadata, _toOther, _toSame, _replace })
        {
            check.IsCheckedChanged += (_, _) => Changed();
        }
        _suffix.TextChanged += (_, _) => Changed();
        _loading = false;
        Changed();
    }

    /// <summary>The settings chosen with Start (null: cancelled).</summary>
    public PictureOptions? Result { get; private set; }

    /// <summary>The settings as the window shows them now.</summary>
    public PictureOptions Options => new()
    {
        Resize = (PictureResize)Math.Max(0, _size.SelectedIndex),
        LongestSide = (int)(_longest.Value ?? 1920),
        Width = (int)(_width.Value ?? 1920),
        Height = (int)(_height.Value ?? 1080),
        Percent = (int)(_percent.Value ?? 50),
        Enlarge = _enlarge.IsChecked == true,
        Format = (PictureFormat)Math.Max(0, _format.SelectedIndex),
        Quality = (int)(_quality.Value ?? 85),
        Rotation = (PictureRotation)Math.Max(0, _turn.SelectedIndex),
        AutoOrient = _autoOrient.IsChecked == true,
        KeepMetadata = _keepMetadata.IsChecked == true,
        Output = _replace.IsChecked == true ? PictureOutput.Replace : _toSame.IsChecked == true ? PictureOutput.SameFolder : PictureOutput.OtherPanel,
        Suffix = _suffix.Text ?? string.Empty,
    };

    private void Show(PictureOptions o)
    {
        _size.SelectedIndex = (int)o.Resize;
        _longest.Value = o.LongestSide;
        _width.Value = o.Width;
        _height.Value = o.Height;
        _percent.Value = o.Percent;
        _enlarge.IsChecked = o.Enlarge;
        _format.SelectedIndex = (int)o.Format;
        _quality.Value = o.Quality;
        _turn.SelectedIndex = (int)o.Rotation;
        _autoOrient.IsChecked = o.AutoOrient;
        _keepMetadata.IsChecked = o.KeepMetadata;
        var output = o.Output == PictureOutput.OtherPanel && _request.OtherFolder is null ? PictureOutput.SameFolder : o.Output;
        _toOther.IsChecked = output == PictureOutput.OtherPanel;
        _toSame.IsChecked = output == PictureOutput.SameFolder;
        _replace.IsChecked = output == PictureOutput.Replace;
        _suffix.Text = o.Suffix;
    }

    private void Changed()
    {
        if (_loading)
        {
            return;
        }
        var o = Options;
        _sizeValues.Children.Clear();
        switch (o.Resize)
        {
            case PictureResize.LongestSide:
                _sizeValues.Children.Add(_longest);
                break;
            case PictureResize.Fit:
                _sizeValues.Children.Add(_width);
                _sizeValues.Children.Add(new TextBlock { Text = "×", VerticalAlignment = VerticalAlignment.Center, Classes = { "noloc" } });
                _sizeValues.Children.Add(_height);
                break;
            case PictureResize.Percent:
                _sizeValues.Children.Add(_percent);
                break;
        }
        _enlarge.IsEnabled = o.Resize != PictureResize.None;
        _quality.IsEnabled = o.Format is PictureFormat.Keep or PictureFormat.Jpeg or PictureFormat.Webp;
        _keepMetadata.IsEnabled = o.Format is PictureFormat.Keep or PictureFormat.Jpeg;
        _suffix.IsEnabled = o.Output == PictureOutput.SameFolder;
        var first = _request.Pictures.Count > 0 ? _request.Pictures[0].Name : "photo.jpg";
        _sample.Text = o.Output == PictureOutput.SameFolder && o.Suffix.Length == 0 && o.Format == PictureFormat.Keep
            ? Core.Localization.Localizer.T("Without a suffix the result would replace the original: write a suffix.")
            : $"{first} → {o.TargetName(first)}";
        _start.IsEnabled = o.ChangesSomething && !(o.Output == PictureOutput.SameFolder && o.Suffix.Length == 0 && o.Format == PictureFormat.Keep)
            && o.Suffix.IndexOfAny(['/', '\\', ':', '*', '?', '"', '<', '>', '|']) < 0;
    }

    private void Start()
    {
        if (!_start.IsEnabled)
        {
            return;
        }
        Result = Options;
        Close();
    }

    private static ComboBox Combo(string[] items) => new() { ItemsSource = items, MinWidth = 180 };

    private static NumericUpDown Number(int minimum, int maximum, string? unit) => new()
    {
        Minimum = minimum,
        Maximum = maximum,
        Increment = 1,
        FormatString = "0",
        Width = 130,
        Classes = { "noloc" },
    };
}
