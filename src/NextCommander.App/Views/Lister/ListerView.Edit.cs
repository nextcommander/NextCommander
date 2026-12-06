using Avalonia.Controls;
using Avalonia.Input;
using NextCommander.App.Controls;
using NextCommander.App.Views.Dialogs;
using NextCommander.App.Views.Editor;
using NextCommander.Core.Text;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Views.Lister;

/// <summary>
/// The hex editor (user's request, 6 December 2026): Ctrl+E in the Lister window turns the hex view into an editor that
/// overwrites bytes (the length stays). The changes are kept beside the file (<see cref="ByteEdits"/>) until Ctrl+S
/// writes them: a local file in place (only the changed bytes), a file elsewhere whole through its provider.
/// </summary>
public sealed partial class ListerView
{
    private ByteEdits? _edits;
    private EditedSource? _editSource;

    /// <summary>Whether the hex editor may be turned on (the Lister window; not the quick view, which moves with the cursor).</summary>
    public bool AllowsEditing { get; set; }

    public bool IsEditingBytes => _bytes.IsEditing;

    /// <summary>Whether the hex editor holds changes not saved yet.</summary>
    public bool HasUnsavedBytes => _edits is { IsModified: true };

    /// <summary>Asks whether to save the changes when the file is left (tests answer here).</summary>
    public Func<string, Task<SaveChoice>> AskSaveBytes { get; set; } = null!;

    /// <summary>Shows a message of the hex editor (tests catch it here).</summary>
    public Func<string, Task> ShowEditMessage { get; set; } = null!;

    private void WireEditDialogs()
    {
        AskSaveBytes = async name =>
        {
            if (TopLevel.GetTopLevel(this) is not Window owner)
            {
                return SaveChoice.Cancel;
            }
            var dialog = new ChoiceDialog<SaveChoice>("Unsaved changes", $"{name} changed. Save the changes?",
                [("Save", SaveChoice.Save), ("Don't save", SaveChoice.Discard), ("Cancel", SaveChoice.Cancel)], cancelValue: SaveChoice.Cancel);
            await dialog.ShowDialog(owner);
            return dialog.Result;
        };
        ShowEditMessage = message => _context.Dialogs.ShowMessageAsync("Hex editor", message);
        _bytes.CaretChanged += (_, _) => UpdateStatus();
    }

    /// <summary>Turns the hex editor on (in the hex view); false when the file cannot be changed here.</summary>
    public async Task<bool> StartEditingAsync()
    {
        if (!AllowsEditing || Entry is not { } entry || _source is null)
        {
            return false;
        }
        if (IsEditingBytes)
        {
            return true;
        }
        if (!_context.Registry.Resolve(entry.Path).Capabilities.HasFlag(ProviderCapabilities.Write))
        {
            await ShowEditMessage($"{entry.Name} cannot be changed here: its place is read-only.");
            return false;
        }
        if (_source.Length == 0)
        {
            await ShowEditMessage($"{entry.Name} is empty: there is no byte to change.");
            return false;
        }
        if (Mode != ListerMode.Hex)
        {
            await ShowModeAsync(ListerMode.Hex, CancellationToken.None);
        }
        BeginEditing(_bytes.Selection?.Start ?? _bytes.Position, inText: false);
        return IsEditingBytes;
    }

    private void BeginEditing(long caret, bool inText)
    {
        if (_source is null)
        {
            return;
        }
        var position = _bytes.Position;
        _edits = new ByteEdits();
        _edits.Changed += (_, _) => UpdateStatus();
        _editSource = new EditedSource(_source, _edits);
        _bytes.SetSource(_editSource, CurrentEncoding, 0, ByteViewMode.Hex, position);
        if (_bytes.StartEditing())
        {
            _bytes.MoveCaret(caret, inText);
        }
        UpdateStatus();
    }

    /// <summary>Turns the hex editor off, asking first when there are changes; false when the user stays.</summary>
    public async Task<bool> StopEditingAsync()
    {
        if (!IsEditingBytes)
        {
            return true;
        }
        if (!await ConfirmLeaveAsync())
        {
            return false;
        }
        EndEditing();
        return true;
    }

    private void EndEditing()
    {
        var position = _bytes.Position;
        _bytes.StopEditing();
        _edits = null;
        _editSource = null;
        if (_source is not null && Mode == ListerMode.Hex)
        {
            _bytes.SetSource(_source, CurrentEncoding, 0, ByteViewMode.Hex, position);
        }
        UpdateStatus();
    }

    /// <summary>
    /// Before the file is left (another file, closing, another view): changes are saved, thrown away or kept (false:
    /// the user stays).
    /// </summary>
    public async Task<bool> ConfirmLeaveAsync()
    {
        if (!HasUnsavedBytes || Entry is not { } entry)
        {
            return true;
        }
        switch (await AskSaveBytes(entry.Name))
        {
            case SaveChoice.Save:
                return await SaveBytesAsync();
            case SaveChoice.Discard:
                _edits!.Clear();
                return true;
            default:
                return false;
        }
    }

    /// <summary>Writes the changes; the editor stays on with the cursor where it was. False when it failed.</summary>
    public async Task<bool> SaveBytesAsync()
    {
        if (_edits is not { IsModified: true } edits || _editSource is null || Entry is not { } entry)
        {
            return true;
        }
        try
        {
            if (entry.Path.IsLocal)
            {
                await using var stream = new FileStream(entry.Path.Path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                edits.WriteTo(stream);
            }
            else
            {
                var provider = _context.Registry.Resolve(entry.Path);
                await using var input = ((IRandomAccessSource)_editSource).OpenStream(0);
                await using var output = await provider.OpenWriteAsync(entry.Path, overwrite: true, CancellationToken.None);
                await input.CopyToAsync(output);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            await ShowEditMessage($"{entry.Name} could not be saved: {ex.Message}");
            return false;
        }
        // read the file again (the view's cache holds the old bytes) and go on editing at the same place
        var caret = _bytes.Caret;
        var inText = _bytes.CaretInText;
        var stillEditing = IsEditingBytes;
        _edits = null;
        _editSource = null;
        if (await _context.Registry.Resolve(entry.Path).GetEntryAsync(entry.Path, CancellationToken.None) is { } fresh)
        {
            Entry = fresh;
        }
        Loading = LoadCoreAsync(Entry, ListerMode.Hex, keepPosition: true);
        await Loading;
        if (stillEditing)
        {
            BeginEditing(caret, inText);
        }
        return true;
    }

    /// <summary>Takes the last change back (Ctrl+Z).</summary>
    public void UndoByte()
    {
        if (_edits?.Undo() is long at)
        {
            _bytes.MoveCaret(at);
            _bytes.Refresh();
        }
    }

    /// <summary>Makes the last undone change again (Ctrl+Y, Ctrl+Shift+Z).</summary>
    public void RedoByte()
    {
        if (_edits?.Redo() is long at)
        {
            _bytes.MoveCaret(at);
            _bytes.Refresh();
        }
    }

    /// <summary>The hex editor's keys; true when handled. While it is on, plain keys are typed, not Lister commands.</summary>
    private bool HandleEditKey(KeyEventArgs e)
    {
        var mods = e.KeyModifiers;
        var command = mods.HasFlag(KeyModifiers.Control) || mods.HasFlag(KeyModifiers.Meta);
        if (command && e.Key == Key.E && AllowsEditing)
        {
            _ = IsEditingBytes ? StopEditingAsync() : StartEditingAsync();
            return true;
        }
        if (!IsEditingBytes)
        {
            return false;
        }
        if (command)
        {
            switch (e.Key)
            {
                case Key.S:
                    _ = SaveBytesAsync();
                    return true;
                case Key.Z when mods.HasFlag(KeyModifiers.Shift):
                case Key.Y:
                    RedoByte();
                    return true;
                case Key.Z:
                    UndoByte();
                    return true;
            }
            return false;
        }
        // letters and digits go to the editor (typed); F-keys and the rest stay the Lister's
        return e.Key is >= Key.A and <= Key.Z or >= Key.D0 and <= Key.D9 or >= Key.NumPad0 and <= Key.NumPad9;
    }

    /// <summary>The right-click menu's hex editor items (shown in the Lister window only).</summary>
    private IEnumerable<Control> EditMenuItems(Func<string, Action, string?, MenuItem> item)
    {
        var edit = item("Edit bytes", () => _ = IsEditingBytes ? StopEditingAsync() : StartEditingAsync(), "Ctrl+E");
        var save = item("Save changes", () => _ = SaveBytesAsync(), "Ctrl+S");
        var undo = item("Undo", UndoByte, "Ctrl+Z");
        var redo = item("Redo", RedoByte, "Ctrl+Y");
        _editSeparator = new Separator();
        _editMenuItems = [edit, save, undo, redo];
        return [_editSeparator, edit, save, undo, redo];
    }

    private MenuItem[] _editMenuItems = [];
    private Separator? _editSeparator;

    /// <summary>Shows the items that apply now (on opening the menu).</summary>
    private void UpdateEditMenu()
    {
        if (_editMenuItems.Length < 4)
        {
            return;
        }
        _editMenuItems[0].IsVisible = AllowsEditing && Entry is not null;
        _editSeparator!.IsVisible = _editMenuItems[0].IsVisible;
        _editMenuItems[0].Header = IsEditingBytes ? "Stop editing bytes" : "Edit bytes";
        _editMenuItems[1].IsVisible = IsEditingBytes;
        _editMenuItems[1].IsEnabled = HasUnsavedBytes;
        _editMenuItems[2].IsVisible = IsEditingBytes;
        _editMenuItems[2].IsEnabled = _edits?.CanUndo == true;
        _editMenuItems[3].IsVisible = IsEditingBytes;
        _editMenuItems[3].IsEnabled = _edits?.CanRedo == true;
    }
}
