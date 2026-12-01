using System.Globalization;
using NextCommander.Core.Vfs;

namespace NextCommander.App.Views.Editor;

/// <summary>Save as, read-only files, large files and backups.</summary>
public sealed partial class EditorWindow
{
    /// <summary>The file cannot be written: its read-only attribute, or a provider without writing.</summary>
    private bool _readOnlyFile;

    /// <summary>Read only chosen in the menu (the file itself could be written).</summary>
    private bool _viewReadOnly;

    private void UpdateReadOnly(IFileSystemProvider provider)
    {
        _readOnlyFile = (_entry.Attributes & EntryAttributes.ReadOnly) != 0 || !provider.Capabilities.HasFlag(ProviderCapabilities.Write);
        Editor.IsReadOnly = _readOnlyFile || _viewReadOnly;
    }

    /// <summary>File > Read only: typing off or on again (a read-only file stays read only: Save as makes a copy).</summary>
    public void ToggleReadOnly()
    {
        if (_readOnlyFile)
        {
            _ = ShowMessage($"{_entry.Name} is read only. Use Save as... to keep your changes under another name.");
            return;
        }
        _viewReadOnly = !_viewReadOnly;
        Editor.IsReadOnly = _viewReadOnly;
        RefreshToggles();
    }

    /// <summary>A file above the size limit (Configuration > Editor) is loaded only when the user wants it.</summary>
    private async Task<bool> ConfirmLargeFileAsync()
    {
        var limit = _context.Settings.EditorLargeFileMB;
        if (limit <= 0 || _entry.Size <= limit * 1024L * 1024)
        {
            return true;
        }
        var size = string.Format(CultureInfo.CurrentCulture, "{0:N0} MB", _entry.Size / (1024.0 * 1024));
        if (await Confirm("Large file", $"{_entry.Name} is {size}. Loading it into the editor can take long and needs a lot of memory; the Lister (F3) shows it at once.",
            "Open in the editor", "Show in the Lister"))
        {
            return true;
        }
        _context.Dialogs.ShowLister(new Services.ListerRequest([_entry], 0, _context));
        return false;
    }

    /// <summary>
    /// File > Save as: a new name (in the same folder) or a full path or address; the editor then edits that file. An
    /// existing file is replaced only when the user says so.
    /// </summary>
    public async Task<bool> SaveAsAsync()
    {
        var answer = await AskText("Save as", "New name, or a full path:", _entry.Path.ToString());
        if (string.IsNullOrWhiteSpace(answer))
        {
            return false;
        }
        answer = answer.Trim();
        VfsPath target;
        if (answer.Contains("://", StringComparison.Ordinal) || Path.IsPathRooted(answer))
        {
            if (!VfsPath.TryParse(answer, out var parsed) || parsed is null)
            {
                await ShowMessage("This is not a path the program can write to.");
                return false;
            }
            target = parsed;
        }
        else if (_entry.Path.Parent is { } folder)
        {
            target = folder.Combine(answer);
        }
        else
        {
            return false;
        }
        if (target == _entry.Path)
        {
            return await WriteToAsync(target);
        }
        var provider = _context.Registry.Resolve(target);
        if (await provider.GetEntryAsync(target, CancellationToken.None) is not null
            && !await Confirm("Save as", $"{target.Name} already exists. Replace it?", "Replace", "Cancel"))
        {
            return false;
        }
        _viewReadOnly = false;
        _readOnlyFile = false;
        return await WriteToAsync(target);
    }

    /// <summary>The file's current contents kept as name.bak next to it before it is written over (Configuration > Editor).</summary>
    private async Task BackupAsync(IFileSystemProvider provider, VfsPath target)
    {
        if (target.Parent is not { } folder || await provider.GetEntryAsync(target, CancellationToken.None) is null)
        {
            return;
        }
        var backup = folder.Combine(target.Name + ".bak");
        await using var source = await provider.OpenReadAsync(target, CancellationToken.None);
        await using var copy = await provider.OpenWriteAsync(backup, overwrite: true, CancellationToken.None);
        await source.CopyToAsync(copy);
    }
}
