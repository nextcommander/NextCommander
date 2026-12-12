using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Media;
using Avalonia.Threading;
using NextCommander.App.Services;
using NextCommander.App.Services.Terminal;

namespace NextCommander.App.Views;

/// <summary>
/// A terminal tab with a real terminal: the shell runs on a pseudo terminal (ConPTY / pty) and its output is drawn
/// by a VT100 / xterm screen (<see cref="VtScreen"/>), so colors, cursor movement and full screen programs (editors,
/// pagers, top, vim, mc) work. Keys go to the shell as a terminal sends them; Ctrl+Shift+C / Ctrl+Shift+V (or the
/// right mouse button) copy and paste, the mouse wheel and Shift+PgUp / PgDn scroll back.
/// </summary>
public sealed class EmulatedTerminal : TerminalTab
{
    private readonly TerminalScreen _screen;
    private PseudoTerminal? _terminal;
    private readonly Func<int, int, PseudoTerminal>? _connect;

    public EmulatedTerminal(TerminalSession.ShellInfo shell, Func<string?> currentFolder, Func<int, int, PseudoTerminal>? connect = null)
        : base(shell, currentFolder)
    {
        _connect = connect;
        _screen = new TerminalScreen(this);
        Child = _screen;
        this[!BackgroundProperty] = this.GetResourceObservable("FmListerBackgroundBrush", TerminalColors.BrushOf).ToBinding();
    }

    public VtScreen Screen => _screen.Vt;

    /// <summary>The control that draws the screen and takes the keys.</summary>
    public Control ScreenControl => _screen;

    public PseudoTerminal? Terminal => _terminal;

    /// <summary>A remote session (Telnet) in place of a local shell.</summary>
    public override bool IsRemote => _connect is not null;

    /// <summary>Scrollback and screen as text.</summary>
    public override string OutputText => _screen.Vt.AllText();

    public override string? WorkingDirectory => _screen.Vt.WorkingDirectory;

    public override void Activate()
    {
        if (_terminal is null || _terminal.HasExited)
        {
            StartShell();
        }
        Dispatcher.UIThread.Post(() => _screen.Focus(), DispatcherPriority.Input);
    }

    private void StartShell()
    {
        _terminal?.Dispose();
        var folder = CurrentFolder() ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        StartFolder = folder;
        try
        {
            var terminal = _connect is not null
                ? _connect(_screen.Vt.Columns, _screen.Vt.Rows)
                : PseudoTerminal.Start(Shell.FileName, Shell.TerminalArguments, folder, _screen.Vt.Columns, _screen.Vt.Rows);
            terminal.Output += _screen.Enqueue;
            terminal.Output += LogOutput;
            terminal.Exited += code =>
            {
                if (!ReferenceEquals(terminal, _terminal))
                {
                    return;
                }
                if (_connect is not null)
                {
                    // the tab stays with what the server wrote last; Enter connects again
                    _screen.Enqueue("\r\n[" + Core.Localization.Localizer.T("Disconnected. Press Enter to connect again.") + "]\r\n");
                }
                else
                {
                    Dispatcher.UIThread.Post(RaiseShellExited);
                }
            };
            _terminal = terminal;
            terminal.Open();
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception or InvalidOperationException
            or PlatformNotSupportedException or DllNotFoundException or EntryPointNotFoundException)
        {
            _terminal = null;
            _screen.Enqueue($"{Shell.FileName}: {ex.Message}\r\n");
        }
    }

    /// <summary>Key presses and pasted text for the shell.</summary>
    internal void Send(string text)
    {
        if (_terminal is null || _terminal.HasExited)
        {
            StartShell();
        }
        _terminal?.Write(text);
    }

    internal void ResizeTerminal(int columns, int rows) => _terminal?.Resize(columns, rows);

    /// <summary>Keys and pasted text of the user: to this shell, and with "Type in all" to the other tabs.</summary>
    internal void Type(string text)
    {
        Send(text);
        RaiseTyped(text);
    }

    public override void Receive(string text) => Send(text);

    public override void TypeText(string text)
    {
        Type(text);
        Dispatcher.UIThread.Post(() => _screen.Focus(), DispatcherPriority.Input);
    }

    public override void Restart()
    {
        var old = _terminal;
        _terminal = null; // its exit is not "the shell ended"
        old?.Dispose();
        _screen.Vt.Feed("^C\r\n");
        StartShell();
        _screen.Focus();
    }

    public override void Clear()
    {
        _screen.ClearFind();
        _screen.Vt.Clear();
        _screen.InvalidateVisual();
        // the shell draws its prompt again (a remote session is left alone)
        if (_connect is null)
        {
            Send(Shell.IsCommandPrompt ? "cls\r" : "\f");
        }
        _screen.Focus();
    }

    public override void Run(string line)
    {
        if (!string.IsNullOrEmpty(line))
        {
            Send(line + "\r");
        }
    }

    public override void SetFont(string family, double size) => _screen.SetFont(family, size);

    /// <summary>The connection's colors (null: the terminal's, from the color theme).</summary>
    public (Color Background, Color Foreground)? Scheme
    {
        get => _screen.Scheme;
        set
        {
            _screen.Scheme = value;
            _screen.InvalidateVisual();
        }
    }

    /// <summary>The words colored in the output of every tab (Configuration > Misc. > Internal terminal; empty: none).</summary>
    public static IReadOnlyList<(System.Text.RegularExpressions.Regex Pattern, Color Color)> Highlights
    {
        get => TerminalScreen.Highlights;
        set => TerminalScreen.Highlights = value;
    }

    public override (int Current, int Count) Find(string text, bool matchCase, int direction) => _screen.Find(text, matchCase, direction);

    public override void ClearFind() => _screen.ClearFind();

    /// <summary>The first line shown (an index into scrollback + screen; tests).</summary>
    public int TopLine => _screen.FirstLineShown;

    public override void Stop()
    {
        var old = _terminal;
        _terminal = null;
        old?.Dispose();
    }
}

/// <summary>Draws a <see cref="VtScreen"/> as a grid of cells and turns key presses into terminal input.</summary>
internal sealed class TerminalScreen : Control
{
    private const double Padding = 6;

    /// <summary>The 16 basic colors (dark and bright).</summary>
    private static readonly Color[] s_basic =
    [
        Color.FromRgb(0x0C, 0x0C, 0x0C), Color.FromRgb(0xC5, 0x0F, 0x1F), Color.FromRgb(0x13, 0xA1, 0x0E), Color.FromRgb(0xC1, 0x9C, 0x00),
        Color.FromRgb(0x00, 0x37, 0xDA), Color.FromRgb(0x88, 0x17, 0x98), Color.FromRgb(0x3A, 0x96, 0xDD), Color.FromRgb(0xCC, 0xCC, 0xCC),
        Color.FromRgb(0x76, 0x76, 0x76), Color.FromRgb(0xE7, 0x48, 0x56), Color.FromRgb(0x16, 0xC6, 0x0C), Color.FromRgb(0xF9, 0xF1, 0xA5),
        Color.FromRgb(0x3B, 0x78, 0xFF), Color.FromRgb(0xB4, 0x00, 0x9E), Color.FromRgb(0x61, 0xD6, 0xD6), Color.FromRgb(0xF2, 0xF2, 0xF2),
    ];

    private static readonly IBrush s_match = new SolidColorBrush(Color.FromArgb(0x70, 0xF2, 0xC9, 0x4C));
    private static readonly IBrush s_currentMatch = new SolidColorBrush(Color.FromArgb(0xA0, 0xFF, 0x8C, 0x1A));

    private readonly EmulatedTerminal _owner;
    private readonly StringBuilder _pending = new();
    private FontFamily _font = new(NextCommander.Core.Config.AppSettings.DefaultTerminalFont);
    private double _fontSize = 14;
    private bool _flushQueued;
    private double _cellWidth;
    private double _cellHeight;
    private int _scrollOffset;
    private (int Line, int Column)? _selectionStart;
    private (int Line, int Column)? _selectionEnd;
    private bool _selecting;
    private bool _suppressText;
    /// <summary>The connection's colors (null: the theme's background and a text color that suits it).</summary>
    public (Color Background, Color Foreground)? Scheme { get; set; }

    /// <summary>The words colored in the output (Configuration > Misc. > Internal terminal; empty: none).</summary>
    public static IReadOnlyList<(System.Text.RegularExpressions.Regex Pattern, Color Color)> Highlights { get; set; } = [];

    /// <summary>The highlight color of each column of a line (null: none), for text without a color of its own.</summary>
    internal static Color?[]? HighlightsOf(IReadOnlyList<VtCell> line)
    {
        var rules = Highlights;
        if (rules.Count == 0 || line.Count == 0)
        {
            return null;
        }
        var (text, columns) = Searchable(line);
        if (text.Trim().Length == 0)
        {
            return null;
        }
        Color?[]? colors = null;
        foreach (var (pattern, color) in rules)
        {
            try
            {
                foreach (System.Text.RegularExpressions.Match match in pattern.Matches(text))
                {
                    colors ??= new Color?[line.Count];
                    for (var i = match.Index; i < match.Index + match.Length; i++)
                    {
                        colors[columns[i]] ??= color; // the first rule wins
                    }
                }
            }
            catch (System.Text.RegularExpressions.RegexMatchTimeoutException)
            {
                // a pathological line: not colored
            }
        }
        return colors;
    }

    private readonly List<(int Line, int Column, int Width)> _matches = [];
    private int _currentMatch = -1;
    private (string Text, bool MatchCase)? _search;

    public TerminalScreen(EmulatedTerminal owner)
    {
        _owner = owner;
        Focusable = true;
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Ibeam);
        Vt = new VtScreen(80, 24);
        Vt.Reply += reply => _owner.Send(reply);
        Vt.TitleChanged += () => Dispatcher.UIThread.Post(() => (Parent as Control)?.InvalidateVisual());
        Avalonia.Automation.AutomationProperties.SetName(this, "Terminal");
        MeasureCell();
    }

    public VtScreen Vt { get; }

    private Typeface Typeface(VtFlags flags) => new(_font, flags.HasFlag(VtFlags.Italic) ? FontStyle.Italic : FontStyle.Normal,
        flags.HasFlag(VtFlags.Bold) ? FontWeight.Bold : FontWeight.Normal);

    private void MeasureCell()
    {
        var sample = new FormattedText("MMMMMMMMMM", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface(VtFlags.None), _fontSize, Brushes.White);
        _cellWidth = Math.Max(4, sample.WidthIncludingTrailingWhitespace / 10);
        _cellHeight = Math.Max(8, Math.Ceiling(sample.Height));
    }

    /// <summary>Output of the shell (any thread): fed to the screen on the UI thread in batches.</summary>
    public void Enqueue(string text)
    {
        lock (_pending)
        {
            _pending.Append(text);
            TrimPending(_pending, MaxPending);
            if (_flushQueued)
            {
                return;
            }
            _flushQueued = true;
        }
        Dispatcher.UIThread.Post(Flush, DispatcherPriority.Background);
    }

    /// <summary>
    /// The most output waiting for the screen (characters): a program writing faster than the screen draws (yes, a
    /// binary cat) made it grow without end (memory audit, 4 December 2026). Beyond it the oldest half goes; it would
    /// have scrolled past anyway.
    /// </summary>
    internal const int MaxPending = 4 * 1024 * 1024;

    /// <summary>
    /// Drops the front of <paramref name="pending"/> when it is longer than <paramref name="max"/>, keeping the last half
    /// from a line start (an escape sequence is not cut in two there).
    /// </summary>
    internal static void TrimPending(StringBuilder pending, int max)
    {
        if (pending.Length <= max)
        {
            return;
        }
        var cut = pending.Length - max / 2;
        var limit = Math.Min(pending.Length, cut + 64 * 1024);
        for (var i = cut; i < limit; i++)
        {
            if (pending[i] == '\n')
            {
                cut = i + 1;
                break;
            }
        }
        pending.Remove(0, cut);
    }

    private void Flush()
    {
        string text;
        lock (_pending)
        {
            text = _pending.ToString();
            _pending.Clear();
            _flushQueued = false;
        }
        Vt.Feed(text);
        InvalidateVisual();
    }

    /// <summary>Another font: the cell size changes, so do the columns and rows.</summary>
    public void SetFont(string family, double size)
    {
        if (string.Equals(_font.ToString(), family, StringComparison.Ordinal) && Math.Abs(_fontSize - size) < 0.01)
        {
            return;
        }
        _font = new FontFamily(string.IsNullOrWhiteSpace(family) ? NextCommander.Core.Config.AppSettings.DefaultTerminalFont : family);
        _fontSize = Math.Clamp(size, 6, 48);
        MeasureCell();
        Fit(Bounds.Size);
        InvalidateVisual();
    }

    /// <summary>Character cell size (tests).</summary>
    public Size CellSize => new(_cellWidth, _cellHeight);

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        Fit(e.NewSize);
    }

    private void Fit(Size size)
    {
        if (size.Width <= 0 || size.Height <= 0)
        {
            return;
        }
        var columns = Math.Max(10, (int)((size.Width - Padding * 2) / _cellWidth));
        var rows = Math.Max(2, (int)((size.Height - Padding) / _cellHeight));
        if (columns != Vt.Columns || rows != Vt.Rows)
        {
            Vt.Resize(columns, rows);
            _owner.ResizeTerminal(columns, rows);
            FindAgain();
            InvalidateVisual();
        }
    }

    // ---------------------------------------------------------------- drawing

    /// <summary>Text color: dark on a light background, light on a dark one.</summary>
    private static Color ForegroundFor(Color background) =>
        (0.299 * background.R + 0.587 * background.G + 0.114 * background.B) / 255 > 0.5 ? Color.FromRgb(0x1E, 0x1E, 0x1E) : Color.FromRgb(0xCC, 0xCC, 0xCC);

    /// <summary>
    /// The color theme's viewer background, else the window's region color, when it is dark; a light theme's terminal is
    /// dark with light text all the same (user's request, 12 December 2026).
    /// </summary>
    private Color DefaultBackground => TerminalColors.Background(
        (this.FindResource(ActualThemeVariant, "FmListerBackgroundBrush") as ISolidColorBrush)?.Color
        ?? (this.FindResource(ActualThemeVariant, "SystemRegionColor") is Color region ? region : (Color?)null)
        ?? TerminalColors.Dark);

    private static Color PaletteColor(int index)
    {
        if (index < 16)
        {
            return s_basic[index];
        }
        if (index < 232)
        {
            var i = index - 16;
            static byte Level(int v) => (byte)(v == 0 ? 0 : 55 + v * 40);
            return Color.FromRgb(Level(i / 36), Level(i / 6 % 6), Level(i % 6));
        }
        var gray = (byte)(8 + (index - 232) * 10);
        return Color.FromRgb(gray, gray, gray);
    }

    private static Color? ColorOf(int value) => value switch
    {
        < 0 => null,
        >= 0x1000000 => Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value),
        _ => PaletteColor(value),
    };

    /// <summary>The first line shown: an index into scrollback + screen.</summary>
    private int TopLine => Vt.ScrollbackCount - _scrollOffset;

    public int FirstLineShown => TopLine;

    // ---------------------------------------------------------------- find

    /// <summary>A line as text and the column of each of its characters (wide characters take two columns).</summary>
    private static (string Text, List<int> Columns) Searchable(IReadOnlyList<VtCell> line)
    {
        var text = new StringBuilder(line.Count);
        var columns = new List<int>(line.Count);
        for (var column = 0; column < line.Count; column++)
        {
            var cell = line[column];
            if (cell.CodePoint < 0)
            {
                continue;
            }
            var piece = cell.CodePoint > 0 ? char.ConvertFromUtf32(cell.CodePoint) : " ";
            foreach (var c in piece)
            {
                text.Append(c);
                columns.Add(column);
            }
        }
        return (text.ToString(), columns);
    }

    /// <summary>See <see cref="TerminalTab.Find"/>.</summary>
    public (int Current, int Count) Find(string text, bool matchCase, int direction)
    {
        var anchor = _currentMatch >= 0 && _currentMatch < _matches.Count ? _matches[_currentMatch] : ((int, int, int)?)null;
        Search(text, matchCase);
        if (_matches.Count > 0)
        {
            if (direction == 0 || anchor is not { } a)
            {
                _currentMatch = _matches.Count - 1; // the newest
            }
            else if (direction < 0)
            {
                var before = _matches.FindLastIndex(m => (m.Line, m.Column).CompareTo((a.Item1, a.Item2)) < 0);
                _currentMatch = before >= 0 ? before : _matches.Count - 1;
            }
            else
            {
                var after = _matches.FindIndex(m => (m.Line, m.Column).CompareTo((a.Item1, a.Item2)) > 0);
                _currentMatch = after >= 0 ? after : 0;
            }
            Reveal(_matches[_currentMatch].Line);
        }
        InvalidateVisual();
        return (_currentMatch + 1, _matches.Count);
    }

    /// <summary>
    /// The screen changed its size (lines moved between screen and scrollback): the matches are found again, the same
    /// one counted from the newest stays the current one.
    /// </summary>
    private void FindAgain()
    {
        if (_search is not { } search || _currentMatch < 0)
        {
            return;
        }
        var fromNewest = _matches.Count - 1 - _currentMatch;
        Search(search.Text, search.MatchCase);
        if (_matches.Count > 0)
        {
            _currentMatch = Math.Clamp(_matches.Count - 1 - fromNewest, 0, _matches.Count - 1);
            _scrollOffset = 0;
            Reveal(_matches[_currentMatch].Line);
        }
    }

    /// <summary>Every match of the text in scrollback and screen (none is current yet).</summary>
    private void Search(string text, bool matchCase)
    {
        _matches.Clear();
        _currentMatch = -1;
        _search = text.Length > 0 ? (text, matchCase) : null;
        if (text.Length > 0)
        {
            var comparison = matchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            var total = Vt.ScrollbackCount + Vt.Rows;
            for (var index = 0; index < total; index++)
            {
                var (line, columns) = Searchable(LineAt(index));
                var at = line.IndexOf(text, comparison);
                while (at >= 0)
                {
                    var first = columns[at];
                    var last = columns[at + text.Length - 1];
                    _matches.Add((index, first, last - first + 1));
                    at = line.IndexOf(text, at + text.Length, comparison);
                }
            }
        }
    }

    /// <summary>Scrolls so that the line (scrollback + screen index) is shown, in the middle when it was not.</summary>
    private void Reveal(int line)
    {
        if (line >= TopLine && line < TopLine + Vt.Rows)
        {
            return;
        }
        _scrollOffset = Math.Clamp(Vt.ScrollbackCount - (line - Vt.Rows / 2), 0, Vt.ScrollbackCount);
    }

    public void ClearFind()
    {
        _search = null;
        if (_matches.Count > 0 || _currentMatch >= 0)
        {
            _matches.Clear();
            _currentMatch = -1;
            InvalidateVisual();
        }
    }

    private IReadOnlyList<VtCell> LineAt(int index) =>
        index < Vt.ScrollbackCount ? Vt.ScrollbackLine(index) : Vt.Line(index - Vt.ScrollbackCount);

    private bool IsSelected(int line, int column)
    {
        if (_selectionStart is not { } a || _selectionEnd is not { } b)
        {
            return false;
        }
        var (start, end) = (a.Line, a.Column).CompareTo((b.Line, b.Column)) <= 0 ? (a, b) : (b, a);
        return (line, column).CompareTo((start.Line, start.Column)) >= 0 && (line, column).CompareTo((end.Line, end.Column)) <= 0;
    }

    /// <summary>The text runs of the last frame, kept for the next (most of a screen stays as it was).</summary>
    private readonly NextCommander.App.Controls.TextLayoutCache _texts = new();

    public override void Render(DrawingContext context)
    {
        _texts.NextFrame();
        var background = Scheme?.Background ?? DefaultBackground;
        var foreground = Scheme?.Foreground ?? ForegroundFor(background);
        context.FillRectangle(new SolidColorBrush(background), new Rect(Bounds.Size));
        var top = TopLine;
        var selection = new SolidColorBrush(Color.FromArgb(0x60, 0x3A, 0x96, 0xDD));
        for (var row = 0; row < Vt.Rows; row++)
        {
            var index = top + row;
            if (index < 0 || index >= Vt.ScrollbackCount + Vt.Rows)
            {
                continue;
            }
            var line = LineAt(index);
            var y = Padding / 2 + row * _cellHeight;
            var x = 0;
            var highlights = HighlightsOf(line);
            while (x < line.Count)
            {
                // a run of cells with the same style (wide and non-ASCII characters are drawn one by one)
                var style = line[x].Style;
                var start = x;
                var highlight = highlights?[x];
                var text = new StringBuilder();
                var single = line[x].CodePoint > 0x7E;
                do
                {
                    var cell = line[x];
                    text.Append(cell.CodePoint switch
                    {
                        > 0 => char.ConvertFromUtf32(cell.CodePoint),
                        0 => " ",
                        _ => string.Empty,
                    });
                    x++;
                }
                while (!single && x < line.Count && line[x].Style == style && line[x].CodePoint is >= 0 and <= 0x7E && highlights?[x] == highlight);
                if (single && x < line.Count && line[x].CodePoint == -1)
                {
                    x++; // the right half of a wide character
                }
                var fg = ColorOf(style.Foreground) ?? (style.Background < 0 ? highlight : null) ?? foreground; // only text the program left uncolored
                var bg = ColorOf(style.Background);
                if (style.Foreground is >= 0 and < 8 && style.Flags.HasFlag(VtFlags.Bold))
                {
                    fg = PaletteColor(style.Foreground + 8); // bold as bright
                }
                if (style.Flags.HasFlag(VtFlags.Inverse))
                {
                    (fg, bg) = (bg ?? background, fg);
                }
                if (style.Flags.HasFlag(VtFlags.Dim))
                {
                    fg = Color.FromArgb(0xA0, fg.R, fg.G, fg.B);
                }
                var rect = new Rect(Padding + start * _cellWidth, y, (x - start) * _cellWidth, _cellHeight);
                if (bg is { } b)
                {
                    context.FillRectangle(new SolidColorBrush(b), rect);
                }
                var content = text.ToString();
                if (content.Trim().Length > 0 && !style.Flags.HasFlag(VtFlags.Hidden))
                {
                    var brush = new SolidColorBrush(fg);
                    _texts.Get(content, Typeface(style.Flags), _fontSize, brush).Draw(context, rect.TopLeft);
                    if (style.Flags.HasFlag(VtFlags.Underline))
                    {
                        context.DrawLine(new Pen(brush), new Point(rect.Left, rect.Bottom - 1), new Point(rect.Right, rect.Bottom - 1));
                    }
                    if (style.Flags.HasFlag(VtFlags.Strike))
                    {
                        context.DrawLine(new Pen(brush), new Point(rect.Left, rect.Center.Y), new Point(rect.Right, rect.Center.Y));
                    }
                }
            }
            if (_matches.Count > 0)
            {
                for (var m = 0; m < _matches.Count; m++)
                {
                    var match = _matches[m];
                    if (match.Line == index)
                    {
                        context.FillRectangle(m == _currentMatch ? s_currentMatch : s_match,
                            new Rect(Padding + match.Column * _cellWidth, y, match.Width * _cellWidth, _cellHeight));
                    }
                }
            }
            if (_selectionStart is not null)
            {
                for (var column = 0; column < line.Count; column++)
                {
                    if (IsSelected(index, column))
                    {
                        context.FillRectangle(selection, new Rect(Padding + column * _cellWidth, y, _cellWidth, _cellHeight));
                    }
                }
            }
        }
        // the cursor: a block when focused, an outline otherwise
        if (Vt.CursorVisible && _scrollOffset == 0)
        {
            var rect = new Rect(Padding + Vt.CursorX * _cellWidth, Padding / 2 + Vt.CursorY * _cellHeight, _cellWidth, _cellHeight);
            var cursor = Color.FromArgb(0xB0, foreground.R, foreground.G, foreground.B);
            if (IsFocused)
            {
                context.FillRectangle(new SolidColorBrush(cursor), rect);
            }
            else
            {
                context.DrawRectangle(new Pen(new SolidColorBrush(cursor)), rect.Deflate(0.5));
            }
        }
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        InvalidateVisual();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        InvalidateVisual();
    }

    // ---------------------------------------------------------------- keys

    /// <summary>The bytes a terminal sends for a key; null when the key is typed text (handled by text input).</summary>
    public static string? KeySequence(Key key, KeyModifiers modifiers, bool applicationCursor)
    {
        var ctrl = modifiers.HasFlag(KeyModifiers.Control);
        var alt = modifiers.HasFlag(KeyModifiers.Alt);
        var shift = modifiers.HasFlag(KeyModifiers.Shift);
        var code = 1 + (shift ? 1 : 0) + (alt ? 2 : 0) + (ctrl ? 4 : 0);
        string Cursor(char final) => code > 1 ? $"\x1b[1;{code}{final}" : applicationCursor ? $"\x1bO{final}" : $"\x1b[{final}";
        string Tilde(int number) => code > 1 ? $"\x1b[{number};{code}~" : $"\x1b[{number}~";
        string Function(char final) => code > 1 ? $"\x1b[1;{code}{final}" : $"\x1bO{final}";
        switch (key)
        {
            case Key.Up:
                return Cursor('A');
            case Key.Down:
                return Cursor('B');
            case Key.Right:
                return Cursor('C');
            case Key.Left:
                return Cursor('D');
            case Key.Home:
                return Cursor('H');
            case Key.End:
                return Cursor('F');
            case Key.Insert:
                return Tilde(2);
            case Key.Delete:
                return Tilde(3);
            case Key.PageUp:
                return Tilde(5);
            case Key.PageDown:
                return Tilde(6);
            case Key.F1:
                return Function('P');
            case Key.F2:
                return Function('Q');
            case Key.F3:
                return Function('R');
            case Key.F4:
                return Function('S');
            case Key.F5:
                return Tilde(15);
            case Key.F6:
                return Tilde(17);
            case Key.F7:
                return Tilde(18);
            case Key.F8:
                return Tilde(19);
            case Key.F9:
                return Tilde(20);
            case Key.F10:
                return Tilde(21);
            case Key.F11:
                return Tilde(23);
            case Key.F12:
                return Tilde(24);
            case Key.Enter:
                return alt ? "\x1b\r" : "\r";
            case Key.Back:
                return ctrl ? "\x08" : alt ? "\x1b\x7f" : "\x7f";
            case Key.Tab:
                return shift ? "\x1b[Z" : "\t";
            case Key.Escape:
                return "\x1b";
        }
        // AltGr (Ctrl+Alt on Windows) types characters: left to text input
        if (ctrl && alt)
        {
            return null;
        }
        if (ctrl)
        {
            return key switch
            {
                >= Key.A and <= Key.Z => ((char)(key - Key.A + 1)).ToString(),
                Key.Space or Key.D2 => "\0",
                Key.OemOpenBrackets => "\x1b",
                Key.OemPipe or Key.OemBackslash => "\x1c",
                Key.OemCloseBrackets => "\x1d",
                Key.D6 => "\x1e",
                Key.OemMinus => "\x1f",
                _ => null,
            };
        }
        if (alt && key is >= Key.A and <= Key.Z)
        {
            var letter = (char)('a' + (key - Key.A));
            return "\x1b" + (shift ? char.ToUpperInvariant(letter) : letter);
        }
        return null;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var mods = e.KeyModifiers;
        var ctrlShift = mods == (KeyModifiers.Control | KeyModifiers.Shift);
        // copy, paste and scrolling stay with the terminal window
        if ((ctrlShift && e.Key == Key.C) || (mods == KeyModifiers.Control && e.Key == Key.C && HasSelection) || (mods == KeyModifiers.Control && e.Key == Key.Insert))
        {
            e.Handled = true;
            _ = CopyAsync();
            return;
        }
        if ((ctrlShift && e.Key == Key.V) || (mods == KeyModifiers.Shift && e.Key == Key.Insert))
        {
            e.Handled = true;
            _ = PasteAsync();
            return;
        }
        if (ctrlShift && e.Key == Key.F)
        {
            e.Handled = true;
            _owner.RequestFind();
            return;
        }
        if (mods == KeyModifiers.Shift && e.Key is Key.PageUp or Key.PageDown)
        {
            e.Handled = true;
            ScrollBy(e.Key == Key.PageUp ? Vt.Rows - 1 : -(Vt.Rows - 1));
            return;
        }
        if (KeySequence(e.Key, mods, Vt.ApplicationCursorKeys) is { } sequence)
        {
            e.Handled = true;
            _suppressText = mods.HasFlag(KeyModifiers.Control) || mods.HasFlag(KeyModifiers.Alt);
            ClearSelection();
            ScrollToBottom();
            _owner.Type(sequence);
            return;
        }
        base.OnKeyDown(e);
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        if (string.IsNullOrEmpty(e.Text) || _suppressText)
        {
            _suppressText = false;
            e.Handled = !string.IsNullOrEmpty(e.Text);
            return;
        }
        var text = new string(e.Text.Where(c => !char.IsControl(c)).ToArray());
        if (text.Length > 0)
        {
            e.Handled = true;
            ClearSelection();
            ScrollToBottom();
            _owner.Type(text);
        }
    }

    // ---------------------------------------------------------------- mouse, selection, clipboard

    private bool HasSelection => _selectionStart is { } a && _selectionEnd is { } b && a != b;

    private (int Line, int Column) CellAt(Point point) =>
        (TopLine + Math.Clamp((int)((point.Y - Padding / 2) / _cellHeight), 0, Vt.Rows - 1),
         Math.Clamp((int)((point.X - Padding) / _cellWidth), 0, Vt.Columns - 1));

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsRightButtonPressed)
        {
            // like Windows Terminal: copies a selection, otherwise pastes
            _ = HasSelection ? CopyAsync() : PasteAsync();
            e.Handled = true;
            return;
        }
        if (point.Properties.IsLeftButtonPressed)
        {
            _selectionStart = _selectionEnd = CellAt(point.Position);
            _selecting = true;
            e.Pointer.Capture(this);
            InvalidateVisual();
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_selecting)
        {
            _selectionEnd = CellAt(e.GetPosition(this));
            InvalidateVisual();
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (_selecting)
        {
            _selecting = false;
            e.Pointer.Capture(null);
            if (!HasSelection)
            {
                ClearSelection();
            }
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (Vt.IsAlternateScreen)
        {
            // full screen programs scroll themselves: arrow keys
            var arrow = KeySequence(e.Delta.Y > 0 ? Key.Up : Key.Down, KeyModifiers.None, Vt.ApplicationCursorKeys)!;
            _owner.Send(string.Concat(Enumerable.Repeat(arrow, 3)));
        }
        else
        {
            ScrollBy((int)Math.Round(e.Delta.Y * 3));
        }
        e.Handled = true;
    }

    private void ScrollBy(int lines)
    {
        _scrollOffset = Math.Clamp(_scrollOffset + lines, 0, Vt.ScrollbackCount);
        InvalidateVisual();
    }

    private void ScrollToBottom()
    {
        if (_scrollOffset != 0)
        {
            _scrollOffset = 0;
            InvalidateVisual();
        }
    }

    private void ClearSelection()
    {
        if (_selectionStart is not null)
        {
            _selectionStart = _selectionEnd = null;
            InvalidateVisual();
        }
    }

    /// <summary>The selected text (lines without trailing blanks).</summary>
    public string SelectedText()
    {
        if (_selectionStart is not { } a || _selectionEnd is not { } b)
        {
            return string.Empty;
        }
        var (start, end) = (a.Line, a.Column).CompareTo((b.Line, b.Column)) <= 0 ? (a, b) : (b, a);
        var lines = new List<string>();
        for (var index = start.Line; index <= end.Line && index < Vt.ScrollbackCount + Vt.Rows; index++)
        {
            var line = LineAt(index);
            var from = index == start.Line ? start.Column : 0;
            var to = index == end.Line ? Math.Min(end.Column, line.Count - 1) : line.Count - 1;
            lines.Add(VtScreen.TextOf(line.Skip(from).Take(to - from + 1).ToList()));
        }
        return string.Join(Environment.NewLine, lines);
    }

    private async Task CopyAsync()
    {
        var text = SelectedText();
        if (text.Length > 0 && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
        }
        ClearSelection();
    }

    private async Task PasteAsync()
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard || await ClipboardExtensions.TryGetTextAsync(clipboard) is not { Length: > 0 } text)
        {
            return;
        }
        text = text.Replace("\r\n", "\r", StringComparison.Ordinal).Replace('\n', '\r');
        ScrollToBottom();
        _owner.Type(Vt.BracketedPaste ? "\x1b[200~" + text + "\x1b[201~" : text);
    }
}

/// <summary>The terminals' default colors: the theme's background when it is dark, else a dark one (light text on both).</summary>
internal static class TerminalColors
{
    /// <summary>The background of a terminal in a light theme.</summary>
    public static readonly Color Dark = Color.FromRgb(0x1E, 0x1E, 0x1E);

    /// <summary>The text color of a terminal on its default background.</summary>
    public static readonly Color Text = Color.FromRgb(0xCC, 0xCC, 0xCC);

    public static bool IsLight(Color color) => (0.299 * color.R + 0.587 * color.G + 0.114 * color.B) / 255 > 0.5;

    public static Color Background(Color themed) => IsLight(themed) ? Dark : themed;

    /// <summary>A theme brush as a terminal's background (a converter of resource observables).</summary>
    public static object? BrushOf(object? resource) =>
        resource is ISolidColorBrush brush && !IsLight(brush.Color) ? brush : new SolidColorBrush(Dark);
}
