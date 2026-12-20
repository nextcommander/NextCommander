using NextCommander.Core.Commands;
using NextCommander.App.Services;
using NextCommander.Core.Config;

namespace NextCommander.App.ViewModels;

/// <summary>
/// Panel layouts (user's request, 20 December 2026; <see cref="PanelLayout"/>): the built-in ones (Ctrl+Alt+1 … 6) and
/// the user's own, saved from the current arrangement, opened from Show > Panels, their keys or the command line.
/// </summary>
public partial class MainWindowViewModel
{
    private void RegisterPanelLayoutCommands(CommandRegistry c)
    {
        c.Register("nc_PanelLayout", "Arrange the panels by a layout (parameter: its name; none: a list)", OpenPanelLayoutAsync);
        c.Register("nc_SavePanelLayout", "Save the panels' arrangement as a layout", _ => SavePanelLayoutAsync());
        c.Register("nc_DeletePanelLayout", "Delete one of your panel layouts", _ => DeletePanelLayoutAsync());
    }

    /// <summary>Every layout: the built-in ones, then the user's.</summary>
    public IReadOnlyList<PanelLayout> PanelLayouts => [.. PanelLayout.BuiltIn, .. _settings.PanelLayouts];

    /// <summary>The panels arranged now, as a layout.</summary>
    public PanelLayout CurrentPanelLayout() => new()
    {
        SinglePanel = IsSinglePanel,
        LeftPercent = LeftPanelPercent,
        Vertical = VerticalPanels,
        LeftSplit = LayoutSplitOf(LeftSide.Split),
        RightSplit = LayoutSplitOf(RightSide.Split),
        LeftSplitPercent = LeftSide.SplitPercent,
        RightSplitPercent = RightSide.SplitPercent,
        QuickView = QuickViewSide is not null,
        TreePane = ShowTreePane,
    };

    /// <summary>Whether the panels are arranged as <paramref name="layout"/> is (the menu's check).</summary>
    public bool IsPanelLayout(PanelLayout layout)
    {
        var now = CurrentPanelLayout();
        return now.SinglePanel == layout.SinglePanel && (layout.SinglePanel || Math.Abs(now.LeftPercent - layout.LeftPercent) < 0.5)
            && now.Vertical == layout.Vertical && now.LeftSplit == layout.LeftSplit && now.RightSplit == layout.RightSplit
            && (now.LeftSplit == LayoutSplit.None || Math.Abs(now.LeftSplitPercent - layout.LeftSplitPercent) < 0.5)
            && (now.RightSplit == LayoutSplit.None || Math.Abs(now.RightSplitPercent - layout.RightSplitPercent) < 0.5)
            && now.QuickView == layout.QuickView && now.TreePane == layout.TreePane;
    }

    /// <summary>Arranges the panels as <paramref name="layout"/> says; the folders and tabs stay.</summary>
    public async Task ApplyPanelLayoutAsync(PanelLayout layout)
    {
        IsSinglePanel = layout.SinglePanel;
        if (!layout.SinglePanel)
        {
            LeftPanelPercent = layout.LeftPercent;
        }
        VerticalPanels = layout.Vertical;
        await LeftSide.SplitAsync(SideSplitOf(layout.LeftSplit));
        await RightSide.SplitAsync(SideSplitOf(layout.RightSplit));
        (LeftSide.SplitPercent, RightSide.SplitPercent) = (layout.LeftSplitPercent, layout.RightSplitPercent);
        if (layout.QuickView != (QuickViewSide is not null))
        {
            ToggleQuickView();
        }
        ShowTreePane = layout.TreePane;
        PaneFocusRequested?.Invoke(this, EventArgs.Empty);
    }

    private async Task OpenPanelLayoutAsync(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            var items = PanelLayouts.Select(l => new QuickListItem(T(l.Name), LayoutKeyText(l), l)).ToList();
            var result = await _dialogs.ShowQuickListAsync("Panel layouts", items);
            if (result?.Item.Value is PanelLayout chosen)
            {
                await ApplyPanelLayoutAsync(chosen);
            }
            return;
        }
        if (PanelLayout.Find(_settings.PanelLayouts, name) is not { } layout)
        {
            await _dialogs.ShowMessageAsync("Panel layouts", $"There is no panel layout named \"{name.Trim()}\".");
            return;
        }
        await ApplyPanelLayoutAsync(layout);
    }

    /// <summary>The key that opens a layout, as the menus show it, else empty.</summary>
    internal string LayoutKeyText(PanelLayout layout) =>
        Hotkeys.GestureFor(PanelLayout.CommandFor(layout)) is { Length: > 0 } key ? HotkeyMap.ShownGesture(key) : string.Empty;

    private async Task SavePanelLayoutAsync()
    {
        const string title = "Save panel layout";
        var name = await _dialogs.PromptAsync(title, "Name of the layout (how the panels are arranged, not their folders):", "My layout");
        if (name is null)
        {
            return;
        }
        name = name.Trim();
        if (PanelLayout.NameProblem(name) is { } problem)
        {
            await _dialogs.ShowMessageAsync(title, problem);
            return;
        }
        var existing = PanelLayout.Find(_settings.PanelLayouts, name);
        if (existing is not null && !await _dialogs.ConfirmAsync(title, $"A layout named \"{existing.Name}\" exists. Replace it?", "Replace"))
        {
            return;
        }
        var layout = CurrentPanelLayout().Named(name);
        if (existing is not null)
        {
            layout.Hotkey = existing.Hotkey; // its key stays
            _settings.PanelLayouts[_settings.PanelLayouts.IndexOf(existing)] = layout;
        }
        else
        {
            layout.Hotkey = FreeLayoutKey() ?? string.Empty;
            _settings.PanelLayouts.Add(layout);
        }
        Hotkeys.Rebuild();
        SaveSettings();
        if (existing is null && layout.Hotkey.Length > 0)
        {
            await _dialogs.ShowMessageAsync(title, $"The layout \"{layout.Name}\" opens with {HotkeyMap.ShownGesture(layout.Hotkey)}.");
        }
    }

    private async Task DeletePanelLayoutAsync()
    {
        const string title = "Delete panel layout";
        if (_settings.PanelLayouts.Count == 0)
        {
            await _dialogs.ShowMessageAsync(title, "You have not saved a panel layout yet: Show > Panels > Save the layout... saves the current arrangement.");
            return;
        }
        var items = _settings.PanelLayouts.Select(l => new QuickListItem(l.Name, LayoutKeyText(l), l)).ToList();
        if ((await _dialogs.ShowQuickListAsync(title, items))?.Item.Value is not PanelLayout chosen
            || !await _dialogs.ConfirmAsync(title, $"Delete the layout \"{chosen.Name}\"?", "Delete"))
        {
            return;
        }
        _settings.PanelLayouts.Remove(chosen);
        Hotkeys.Rebuild();
        SaveSettings();
    }

    /// <summary>The first of Ctrl+Alt+7 … 9 that nothing uses (1 … 6 are the built-in layouts').</summary>
    internal string? FreeLayoutKey()
    {
        for (var digit = 7; digit <= 9; digit++)
        {
            var gesture = $"Ctrl+Alt+D{digit}";
            if (Hotkeys.CommandFor(gesture) is null)
            {
                return gesture;
            }
        }
        return null;
    }

    private static LayoutSplit LayoutSplitOf(SideSplit split) => split switch
    {
        SideSplit.SideBySide => LayoutSplit.SideBySide,
        SideSplit.Stacked => LayoutSplit.Stacked,
        _ => LayoutSplit.None,
    };

    private static SideSplit SideSplitOf(LayoutSplit split) => split switch
    {
        LayoutSplit.SideBySide => SideSplit.SideBySide,
        LayoutSplit.Stacked => SideSplit.Stacked,
        _ => SideSplit.None,
    };
}
