using System.Globalization;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using NextCommander.App.ViewModels;
using NextCommander.Core.Localization;

namespace NextCommander.App.Controls;

/// <summary>
/// What a screen reader is told about the file lists the program draws itself (the brief view, the thumbnails and the
/// drawn full view; the DataGrid has peers of its own). Accessibility, 7 December 2026: the list is a "list" whose name
/// is the file under the cursor ("photo.jpg, file, 2.4 MB, 7.12.2026 12:25, marked"), said again when the cursor moves.
/// </summary>
public sealed class FileListAutomationPeer(Control owner, Func<FileItemViewModel?> cursor, Func<int> count) : ControlAutomationPeer(owner)
{
    private string? _name;

    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;

    protected override string GetClassNameCore() => "FileList";

    protected override string? GetNameCore() => _name ??= Name();

    protected override string? GetHelpTextCore()
    {
        var items = count();
        return items == 1 ? Localizer.T("1 item")
            : Localizer.T("{0} items").Replace("{0}", items.ToString(CultureInfo.CurrentCulture), StringComparison.Ordinal);
    }

    protected override AutomationLiveSetting GetLiveSettingCore() => AutomationLiveSetting.Polite;

    protected override bool IsKeyboardFocusableCore() => true;

    private string Name() =>
        cursor() is { } item ? Describe(item)
        : AutomationProperties.GetName(Owner) is { Length: > 0 } own ? own : Localizer.T("File list");

    /// <summary>The cursor moved or what it is on changed: the new name, raised so a screen reader says it.</summary>
    public void Update()
    {
        var old = _name;
        _name = Name();
        if (!string.Equals(old, _name, StringComparison.Ordinal))
        {
            RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, old, _name);
        }
    }

    /// <summary>How a file is read out: its name, folder or file, size, date, and whether it is marked.</summary>
    public static string Describe(FileItemViewModel item)
    {
        if (item.IsParent)
        {
            return Localizer.T("Parent folder");
        }
        var parts = new List<string> { item.FullName, Localizer.T(item.IsDirectory ? "folder" : "file") };
        if (!item.IsDirectory && !string.IsNullOrWhiteSpace(item.SizeText))
        {
            parts.Add(item.SizeText.Trim());
        }
        if (!string.IsNullOrWhiteSpace(item.DateText))
        {
            parts.Add(item.DateText.Trim());
        }
        if (item.IsMarked)
        {
            parts.Add(Localizer.T("marked"));
        }
        return string.Join(", ", parts);
    }

    /// <summary>Tells the peer of <paramref name="control"/>, if a screen reader made one, that the cursor moved.</summary>
    public static void CursorMoved(Control control) => (ControlAutomationPeer.FromElement(control) as FileListAutomationPeer)?.Update();
}
