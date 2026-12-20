using Avalonia;
using Avalonia.Controls;
using Shape = Avalonia.Controls.Shapes.Path;
using Avalonia.Media;
using Avalonia.Media.Immutable;

namespace NextCommander.App.Services;

/// <summary>
/// Colored menu icons. Glyphs are 16x16 geometries from Styles/MenuIcons.axaml (and App.axaml);
/// each command maps to a glyph, a color and an optional small badge (plus, cross, arrow…) in the lower right corner.
/// </summary>
public static class MenuIcons
{
    private static readonly IBrush Blue = Brush(0x2F, 0x7F, 0xE0);
    private static readonly IBrush Green = Brush(0x3B, 0xA5, 0x4A);
    private static readonly IBrush Red = Brush(0xE0, 0x48, 0x40);
    private static readonly IBrush Yellow = Brush(0xE6, 0xAA, 0x2E);
    private static readonly IBrush Purple = Brush(0x94, 0x70, 0xD0);
    private static readonly IBrush Teal = Brush(0x1F, 0xA5, 0x9C);
    private static readonly IBrush Orange = Brush(0xF0, 0x8A, 0x2C);
    private static readonly IBrush Gray = Brush(0x86, 0x92, 0x9E);

    /// <summary>The palette names an icon pack can recolor ("Blue" ...).</summary>
    private static readonly Dictionary<IBrush, string> s_paletteNames = new()
    {
        [Blue] = "Blue", [Green] = "Green", [Red] = "Red", [Yellow] = "Yellow",
        [Purple] = "Purple", [Teal] = "Teal", [Orange] = "Orange", [Gray] = "Gray",
    };

    /// <summary>The built-in color of a palette name ("Blue" ...): what a pack starts from (the icon pack editor).</summary>
    public static Color DefaultPaletteColor(string name) =>
        s_paletteNames.FirstOrDefault(p => string.Equals(p.Value, name, StringComparison.OrdinalIgnoreCase)).Key is ISolidColorBrush brush ? brush.Color : Colors.Gray;

    /// <summary>A palette color as the icon pack has it.</summary>
    private static IBrush Paint(IBrush color, Core.Config.IconPack pack) =>
        s_paletteNames.TryGetValue(color, out var name) ? Icons.IconPacks.Color(name, color, pack) : color;

    private sealed record Spec(string Glyph, IBrush Color, string? Badge = null, IBrush? BadgeColor = null);

    private static readonly Dictionary<string, Spec> s_map = new(StringComparer.OrdinalIgnoreCase)
    {
        // Files
        ["nc_SetAttrib"] = new("MiAttrib", Blue),
        ["nc_PackFiles"] = new("FmArchiveIcon", Purple, "OvPlus", Green),
        ["nc_UnpackFiles"] = new("FmArchiveIcon", Purple, "OvArrowDown", Green),
        ["nc_MountImage"] = new("FmArchiveIcon", Blue, "OvPlus", Green),
        ["nc_UnmountImage"] = new("FmArchiveIcon", Blue, "OvX", Red),
        ["nc_Eject"] = new("MiDrive", Gray, "OvEject", Blue),
        ["nc_InstallApp"] = new("FmArchiveIcon", Blue, "OvArrowDown", Green),
        ["nc_TestArchive"] = new("FmArchiveIcon", Purple, "OvCheck", Green),
        ["nc_CompareArchives"] = new("MiCompare", Purple),
        ["nc_OpenArchive"] = new("FmArchiveIcon", Purple, "OvArrowRight", Blue),
        ["nc_CompareFilesByContent"] = new("MiCompare", Blue),
        ["nc_AssociateWith"] = new("MiGear", Gray),
        ["nc_InternalAssociate"] = new("MiGear", Teal),
        ["nc_Properties"] = new("MiInfo", Blue),
        ["nc_GetFileSpace"] = new("MiPie", Teal),
        ["nc_MultiRenameFiles"] = new("MiPencil", Orange, "OvPlus", Green),
        ["nc_EditComment"] = new("MiPencil", Yellow),
        ["nc_PrintFileList"] = new("MiPrinter", Gray),
        ["nc_PrintFile"] = new("MiPrinter", Blue),
        ["nc_SplitFile"] = new("MiSplit", Orange),
        ["nc_CombineFiles"] = new("MiCombine", Orange, "OvPlus", Green),
        ["nc_UUEncode"] = new("MiMail", Yellow, "OvArrowRight", Green),
        ["nc_UUDecode"] = new("MiMail", Yellow, "OvArrowLeft", Blue),
        ["nc_CRCcreate"] = new("MiHash", Teal),
        ["nc_CRCcheck"] = new("MiCheck", Green),
        ["nc_Open"] = new("MiFolderOpen", Yellow),
        ["nc_List"] = new("MiEye", Blue),
        ["nc_Edit"] = new("MiPencil", Orange),
        ["nc_EditNewFile"] = new("MiDoc", Gray, "OvPlus", Green),
        ["nc_OpenWith"] = new("MiDoc", Blue, "OvArrowRight", Green),
        ["nc_OpenWithOther"] = new("MiDoc", Blue, "OvArrowRight", Green),
        ["nc_OpenWithApp"] = new("MiDoc", Blue, "OvArrowRight", Green),
        ["nc_Copy"] = new("MiCopy", Blue),
        ["nc_RenMov"] = new("MiArrowRight", Green),
        // the Move button of the button bars points from the active panel to the other one
        ["nc_RenMov.left"] = new("MiArrowLeft", Green),
        ["nc_RenMov.up"] = new("MiArrowUp", Green),
        ["nc_RenMov.down"] = new("MiArrowDown", Green),
        ["nc_RenameOnly"] = new("MiPencil", Blue),
        ["nc_MkDir"] = new("FmFolderIcon", Yellow, "OvPlus", Green),
        ["nc_MkDirInTarget"] = new("FmFolderIcon", Yellow, "OvArrowRight", Green),
        ["nc_Delete"] = new("MiTrash", Red),
        ["nc_DeletePermanent"] = new("MiX", Red),
        ["nc_CopyToClipboard"] = new("MiClipboard", Blue),
        ["nc_CutToClipboard"] = new("MiScissors", Gray),
        ["nc_PasteFromClipboard"] = new("MiClipboard", Yellow, "OvArrowDown", Green),
        ["nc_ClipboardHistory"] = new("MiClipboard", Blue, "OvHistory", Orange),
        ["nc_ClearClipboardHistory"] = new("MiClipboard", Blue, "OvX", Red),
        ["LOADLIST"] = new("MiFolderOpen", Yellow),
        ["nc_Exit"] = new("MiPower", Red),
        // Mark
        ["nc_SpreadSelection"] = new("MiPlusCircle", Green),
        ["nc_ShrinkSelection"] = new("MiMinusCircle", Red),
        ["nc_SelectAll"] = new("MiSelectAll", Green),
        ["nc_ClearAll"] = new("MiSelectNone", Gray),
        ["nc_ExchangeSelection"] = new("MiInvert", Blue),
        ["nc_SelectCurrentExtension"] = new("MiStar", Yellow),
        ["nc_SaveSelection"] = new("MiSave", Blue),
        ["nc_RestoreSelection"] = new("MiSelectAll", Blue, "OvArrowLeft", Green),
        ["nc_SaveSelectionToFile"] = new("MiSave", Teal),
        ["nc_LoadSelectionFromFile"] = new("MiFolderOpen", Yellow),
        ["nc_LoadSelectionFromClip"] = new("MiClipboard", Teal, "OvArrowRight", Green),
        ["nc_CopyNamesToClip"] = new("MiClipboard", Blue),
        ["nc_CopyFullNamesToClip"] = new("MiClipboard", Purple),
        ["nc_CopyDetailsToClip"] = new("MiClipboard", Teal),
        ["nc_CopyFullDetailsToClip"] = new("MiClipboard", Orange),
        ["nc_CopySrcPathToClip"] = new("FmFolderIcon", Yellow, "OvArrowRight", Blue),
        ["nc_CompareDirs"] = new("MiCompare", Orange),
        ["nc_CompareDirsHideSame"] = new("MiCompare", Orange, "OvX", Red),
        // Navigation
        ["nc_DirectoryHistory"] = new("MiHistory", Blue),
        ["nc_OpenRecentFile"] = new("MiDoc", Blue),
        ["nc_ShowRecentFiles"] = new("MiHistory", Blue),
        ["nc_ShowSharedFiles"] = new("MiGlobe", Blue, "OvArrowLeft", Green),
        ["nc_ClearRecentFiles"] = new("MiHistory", Gray, "OvX", Gray),
        ["nc_FrequentDirectories"] = new("MiStar", Orange),
        ["nc_DirectoryHotlist"] = new("MiStar", Yellow),
        ["path.root"] = new("MiRootSlash", Yellow), // the hotlist's color
        ["path.parent"] = new("MiDotDot", Blue), // the folder history's color
        ["path.locations"] = new("MiLocation", Blue), // favorites, recent and frequent folders (2 December 2026)
        ["nc_AddToHotlist"] = new("MiStar", Yellow, "OvPlus", Green),
        ["nc_ConfigDirHotlist"] = new("MiStar", Yellow, "OvCheck", Blue),
        ["nc_ShowQuickSearch"] = new("MiSearch", Blue),
        ["nc_ShowQuickFilter"] = new("MiFilter", Teal),
        ["nc_ClearQuickFilter"] = new("MiFilter", Gray, "OvX", Red),
        ["nc_DirTree"] = new("FmBarBranch", Yellow),
        ["nc_DirBranch"] = new("FmBarBranch", Teal),
        ["nc_DirBranchSel"] = new("FmBarBranch", Teal, "OvCheck", Green),
        ["nc_SyncChangeDir"] = new("MiSwap", Teal),
        ["nc_Exchange"] = new("MiExchange", Blue),
        ["nc_GoBack"] = new("MiArrowLeft", Blue),
        ["nc_GoForward"] = new("MiArrowRight", Blue),
        ["nc_GoToParent"] = new("MiArrowUp", Green),
        ["nc_GoToRoot"] = new("MiHome", Yellow),
        ["nc_EditPath"] = new("MiPencil", Gray),
        // Tabs
        ["nc_OpenNewTab"] = new("MiTabs", Yellow, "OvPlus", Green),
        ["nc_OpenDirInNewTab"] = new("MiTabs", Yellow, "OvArrowDown", Blue),
        ["nc_OpenDirInNewTabOther"] = new("MiTabs", Yellow, "OvArrowRight", Blue),
        ["nc_CloseCurrentTab"] = new("MiTabs", Gray, "OvX", Red),
        ["nc_CloseAllTabs"] = new("MiTabs", Gray, "OvX", Red),
        ["nc_CloseDuplicateTabs"] = new("MiTabs", Teal, "OvX", Red),
        ["nc_RestoreLastClosedTab"] = new("MiTabs", Yellow, "OvArrowLeft", Green),
        ["nc_OpenTabInOther"] = new("MiTabs", Yellow, "OvArrowRight", Blue),
        // the menus of the built-in editor (not commands: its own items)
        // a plugin's actions in the file list menu (Core.Plugins.PluginActionIcon)
        ["plugin.Start"] = new("MiArrowRight", Green),
        ["plugin.Stop"] = new("MiPower", Red),
        ["plugin.Restart"] = new("MiRefresh", Orange),
        ["plugin.Pause"] = new("MiMinusCircle", Orange),
        ["plugin.Delete"] = new("MiTrash", Red),
        ["plugin.Refresh"] = new("MiRefresh", Blue),
        ["plugin.Info"] = new("MiInfo", Blue),
        ["plugin.Other"] = new("MiPlug", Purple),
        ["sidebar.remove"] = new("MiMinusCircle", Red),
        ["editor.save"] = new("MiSave", Blue),
        ["editor.reload"] = new("MiRefresh", Blue),
        ["editor.close"] = new("MiX", Gray),
        ["editor.undo"] = new("MiArrowLeft", Orange),
        ["editor.redo"] = new("MiArrowRight", Orange),
        ["editor.find"] = new("MiSearch", Blue),
        ["editor.replace"] = new("MiSearch", Orange, "OvArrowRight", Green),
        ["editor.findnext"] = new("MiSearch", Blue, "OvArrowDown", Green),
        ["editor.gotoline"] = new("MiArrowDown", Teal),
        ["editor.wordwrap"] = new("T:abc|de", Teal),
        ["editor.linenumbers"] = new("T:1|2", Gray),
        ["editor.font"] = new("T:Aa", Blue),
        ["editor.fontbigger"] = new("MiPlusCircle", Green),
        ["editor.fontsmaller"] = new("MiMinusCircle", Red),
        ["editor.bom"] = new("T:BOM", Purple),
        ["editor.reinterpret"] = new("MiRefresh", Orange),
        ["editor.saveas"] = new("MiSave", Blue, "OvPlus", Green),
        ["editor.comparesaved"] = new("MiCompare", Blue),
        ["editor.readonly"] = new("MiLock", Orange),
        ["editor.cut"] = new("MiScissors", Gray),
        ["editor.copy"] = new("MiCopy", Blue),
        ["editor.paste"] = new("MiClipboard", Teal),
        ["editor.selectall"] = new("MiSelectAll", Blue),
        ["editor.duplicateline"] = new("MiCopy", Teal, "OvPlus", Green),
        ["editor.deleteline"] = new("MiX", Red),
        ["editor.lineup"] = new("MiArrowUp", Blue),
        ["editor.linedown"] = new("MiArrowDown", Blue),
        ["editor.comment"] = new("MiComments", Gray),
        ["editor.indent"] = new("MiArrowRight", Teal),
        ["editor.outdent"] = new("MiArrowLeft", Teal),
        ["editor.datetime"] = new("MiHistory", Blue),
        ["editor.text"] = new("T:Aa", Purple),
        ["editor.upper"] = new("T:AB", Purple),
        ["editor.lower"] = new("T:ab", Purple),
        ["editor.title"] = new("T:Ab", Purple),
        ["editor.invert"] = new("T:aB", Purple),
        ["editor.sortasc"] = new("MiSort", Blue),
        ["editor.sortdesc"] = new("MiSort", Orange),
        ["editor.unique"] = new("MiFilter", Blue),
        ["editor.reverse"] = new("MiSwap", Blue),
        ["editor.trim"] = new("T:a·", Gray),
        ["editor.join"] = new("MiCombine", Blue),
        ["editor.tabstospaces"] = new("T:→·", Teal),
        ["editor.spacestotabs"] = new("T:·→", Teal),
        ["editor.whitespace"] = new("T:¶", Gray),
        ["editor.folding"] = new("T:[-]", Gray),
        ["editor.changes"] = new("MiPencil", Green),
        ["editor.language"] = new("T:</>", Blue),
        ["editor.ruler"] = new("MiColumns", Gray),
        ["editor.jsonformat"] = new("T:{}", Orange),
        ["editor.jsoncompact"] = new("T:{}", Gray),
        ["editor.xmlformat"] = new("T:<>", Orange),
        ["editor.base64encode"] = new("T:64", Purple),
        ["editor.base64decode"] = new("T:64", Teal),
        ["editor.urlencode"] = new("T:%", Purple),
        ["editor.urldecode"] = new("T:%", Teal),
        ["editor.nextchange"] = new("MiArrowDown", Green),
        ["editor.previouschange"] = new("MiArrowUp", Green),
        ["editor.statistics"] = new("MiInfo", Blue),
        ["editor.ai.explain"] = new("MiStar", Blue),
        ["editor.ai.rewrite"] = new("MiStar", Purple),
        ["editor.ai.fix"] = new("MiStar", Green),
        // the right-click menu of Lister (its view modes; the rest is shared with the editor)
        ["hotlist.folder"] = new("MiFolderOpen", Yellow),
        ["hotlist.command"] = new("MiTerminal", Purple),
        ["hotlist.submenu"] = new("MiStacked", Blue),
        ["hotlist.separator"] = new("MiMinusCircle", Gray),
        ["dup.keepbestpicture"] = new("FmImageIcon", Teal, "OvCheck", Green),
        ["dup.keepnewest"] = new("MiHistory", Green, "OvCheck", Green),
        ["dup.ai"] = new("MiStar", Blue, "OvCheck", Green),
        ["dup.keepoldest"] = new("MiHistory", Gray, "OvCheck", Green),
        ["dup.keepshortest"] = new("MiArrowLeft", Blue, "OvCheck", Green),
        ["dup.keeplongest"] = new("MiArrowRight", Blue, "OvCheck", Green),
        ["dup.keepfirstfolder"] = new("FmFolderIcon", Yellow, "OvCheck", Green),
        ["dup.markfolder"] = new("FmFolderIcon", Yellow, "OvPlus", Green),
        ["copy.addtarget"] = new("FmFolderIcon", Yellow, "OvPlus", Green),
        ["copy.addfilter"] = new("MiFilter", Blue, "OvPlus", Green),
        ["copy.savedefault"] = new("MiSave", Blue),
        ["find.open"] = new("FmDocumentIcon", Blue, "OvArrowRight", Green),
        ["find.goto"] = new("FmFolderIcon", Yellow, "OvArrowRight", Green),
        ["find.deletepermanently"] = new("MiTrash", Red, "OvX", Red),
        ["find.remove"] = new("MiDoc", Gray, "OvX", Red),
        ["find.export"] = new("MiSave", Blue, "OvArrowRight", Green),
        ["lister.text"] = new("FmDocumentIcon", Blue),
        ["lister.binary"] = new("T:01|10", Gray),
        ["lister.hex"] = new("T:0x|FF", Purple),
        ["lister.image"] = new("FmImageIcon", Teal),
        ["lister.preview"] = new("MiGlobe", Blue),
        ["lister.plugin"] = new("MiPlug", Purple),
        ["lister.media"] = new("FmVideoIcon", Red),
        ["lister.encoding"] = new("T:Aä", Purple),
        ["lister.insert"] = new("T:Ins", Teal),
        ["lister.fill"] = new("T:FF|FF", Purple),
        ["lister.findprevious"] = new("MiSearch", Blue, "OvArrowLeft", Green),
        ["lister.websearch"] = new("MiGlobe", Blue, "OvSearch", Blue),
        ["nc_MoveTabLeft"] = new("MiTabs", Teal, "OvArrowLeft", Blue),
        ["nc_MoveTabRight"] = new("MiTabs", Teal, "OvArrowRight", Blue),
        ["nc_ShowClosedTabs"] = new("MiHistory", Gray),
        ["nc_ShowTabList"] = new("MiTabs", Blue),
        ["nc_LockTab"] = new("MiLock", Orange),
        ["nc_LockTabResettable"] = new("MiLock", Teal),
        ["nc_RenameTab"] = new("MiPencil", Blue),
        ["nc_SaveTabs"] = new("MiSave", Blue),
        ["nc_LoadTabs"] = new("MiFolderOpen", Yellow),
        ["nc_SaveWorkspace"] = new("MiSplitView", Blue, "OvPlus", Green),
        ["nc_OpenWorkspace"] = new("MiSplitView", Blue),
        ["nc_EditWorkspaces"] = new("MiSplitView", Gray, "OvPlus", Green),
        ["nc_Rules"] = new("MiHammer", Blue),
        ["nc_RunRules"] = new("MiHammer", Blue, "OvArrowRight", Green),
        ["nc_RuleLog"] = new("MiHistory", Gray),
        ["nc_Tags"] = new("MiTag", Blue),
        ["nc_OpenSavedSearch"] = new("MiSearch", Blue, "OvArrowRight", Green),
        ["nc_ShowPool"] = new("MiStacked", Teal),
        ["nc_AddToPool"] = new("MiStacked", Teal, "OvPlus", Green),
        ["nc_NewPool"] = new("MiStacked", Yellow, "OvPlus", Green),
        ["nc_RemoveFromPool"] = new("MiStacked", Gray, "OvX", Red),
        ["nc_DeletePoolFiles"] = new("MiTrash", Red),
        ["nc_ClearPool"] = new("MiStacked", Gray, "OvX", Gray),
        ["nc_SplitSideBySide"] = new("MiSplitView", Blue),
        ["nc_SplitStacked"] = new("MiStacked", Blue),
        ["nc_Unsplit"] = new("MiFullView", Gray),
        ["nc_FourPanels"] = new("MiColumns", Blue),
        ["nc_PanelLayout"] = new("MiSplitView", Teal),
        ["nc_SavePanelLayout"] = new("MiSplitView", Teal, "OvPlus", Green),
        ["nc_DeletePanelLayout"] = new("MiSplitView", Gray, "OvX", Red),
        ["nc_FocusOtherPane"] = new("MiSwap", Blue),
        ["nc_SecureDelete"] = new("MiTrash", Red, "OvHalo", Red),
        ["nc_RecordMacro"] = new("MiKeyboard", Red, "OvHalo", Red),
        ["nc_Macros"] = new("MiKeyboard", Blue, "OvList", Blue),
        ["compare.next"] = new("MiArrowDown", Blue),
        ["compare.previous"] = new("MiArrowUp", Blue),
        ["compare.copyright"] = new("MiCompare", Green, "OvArrowRight", Green),
        ["compare.copyleft"] = new("MiCompare", Green, "OvArrowLeft", Green),
        ["compare.copyallright"] = new("MiCompare", Orange, "OvArrowRight", Orange),
        ["compare.copyallleft"] = new("MiCompare", Orange, "OvArrowLeft", Orange),
        ["compare.swap"] = new("MiSwap", Blue),
        ["compare.options"] = new("MiCompare", Blue, "OvCheck", Green),
        ["compare.nextfile"] = new("MiDoc", Blue, "OvArrowDown", Green),
        ["compare.patch"] = new("MiDoc", Orange, "OvPlus", Green),
        ["compare.explain"] = new("MiStar", Blue),
        ["lister.ai.summarize"] = new("MiStar", Blue),
        ["lister.ai.translate"] = new("MiStar", Green),
        ["lister.ai.ask"] = new("MiStar", Purple),
        ["lister.ai.picture"] = new("MiStar", Orange),
        ["compare.report"] = new("MiGlobe", Blue, "OvArrowDown", Green),
        ["sync.exportpatch"] = new("MiDoc", Orange, "OvArrowDown", Green),
        ["nc_ApplyPatch"] = new("MiDoc", Orange, "OvCheck", Green),
        ["nc_MergeFiles"] = new("MiCombine", Blue, "OvCheck", Green),
        ["compare.previousfile"] = new("MiDoc", Blue, "OvArrowLeft", Green),
        ["sync.preset"] = new("MiStar", Yellow),
        // the ready-made patterns of the multi-rename tool (RenamePatterns: rename.pattern.<id>)
        ["rename.pattern.date"] = new("MiHistory", Blue, "OvArrowRight", Green),
        ["rename.pattern.photo"] = new("FmImageIcon", Teal),
        ["rename.pattern.swap"] = new("MiSwap", Blue),
        ["rename.pattern.brackets"] = new("T:( )", Orange),
        ["rename.pattern.spaces"] = new("T:a_b", Teal),
        ["rename.pattern.number"] = new("T:001", Purple),
        ["rename.pattern.copymark"] = new("MiCopy", Gray, "OvX", Red),
        ["rename.pattern.camel"] = new("T:aB", Purple),
        // the smart presets of the multi-rename tool (SmartRenamePresets: rename.smart.<id>)
        ["rename.smart.photodate"] = new("FmImageIcon", Teal, "OvClock", Blue),
        ["rename.smart.photoday"] = new("FmImageIcon", Teal, "OvList", Purple),
        ["rename.smart.musictrack"] = new("FmAudioIcon", Purple),
        ["rename.smart.musicalbum"] = new("FmAudioIcon", Blue, "OvList", Blue),
        ["rename.smart.doctitle"] = new("FmDocumentIcon", Blue),
        ["rename.smart.tidy"] = new("T:a_b", Teal, "OvCheck", Green),
        ["rename.smart.tidytitle"] = new("T:Aa", Blue),
        ["rename.smart.tidylower"] = new("T:aa", Gray),
        ["sync.savepreset"] = new("MiStar", Yellow, "OvPlus", Green),
        ["sync.deletepreset"] = new("MiStar", Yellow, "OvX", Red),
        ["sync.exporthtml"] = new("MiGlobe", Blue, "OvArrowDown", Green),
        ["sync.exportcsv"] = new("MiColumns", Green, "OvArrowDown", Green),
        ["nc_DeleteMacro"] = new("MiKeyboard", Blue, "OvX", Red),
        ["nc_Permissions"] = new("MiLock", Blue),
        ["nc_CopyShareLink"] = new("MiGlobe", Blue, "OvArrowRight", Green),
        ["nc_CloudDownload"] = new("MiCloud", Blue, "OvArrowDown", Green),
        ["nc_PreviousVersions"] = new("MiHistory", Blue),
        ["nc_CreateLink"] = new("MiDoc", Blue, "OvArrowRight", Teal),
        ["nc_WhoUsesFile"] = new("MiLock", Orange, "OvSearch", Blue),
        ["nc_PictureText"] = new("FmImageIcon", Teal, "OvText", Blue),
        ["nc_RemovePersonalData"] = new("MiDoc", Blue, "OvX", Red),
        ["nc_CloudRemoveDownload"] = new("MiCloud", Gray, "OvX", Red),
        ["nc_Share"] = new("MiArrowUp", Blue),
        ["nc_AirDrop"] = new("MiArrowUp", Blue, "OvWifi", Blue),
        ["nc_RunScript"] = new("MiDoc", Yellow, "OvArrowRight", Green),
        ["nc_NewScript"] = new("MiDoc", Yellow, "OvPlus", Green),
        ["nc_NewColumnScript"] = new("MiColumns", Yellow, "OvPlus", Green),
        ["nc_NewFileSystemScript"] = new("MiDrive", Yellow, "OvPlus", Green),
        ["nc_OpenScriptsFolder"] = new("MiFolderOpen", Yellow),
        ["nc_Tag"] = new("MiTag", Blue),
        ["nc_TagFilter"] = new("MiTag", Blue, "OvSearch", Gray),
        ["nc_ClearTags"] = new("MiTag", Gray, "OvX", Red),
        ["nc_EditTags"] = new("MiTag", Gray, "OvPlus", Green),
        // View
        ["nc_SrcShort"] = new("FmBarBrief", Blue),
        ["nc_SrcLong"] = new("FmBarFull", Blue),
        ["nc_SrcThumbs"] = new("FmBarThumbs", Teal),
        ["nc_SrcCustomViewMenu"] = new("MiColumns", Blue),
        ["nc_EditColumnSets"] = new("MiColumns", Gray, "OvPlus", Green),
        ["nc_QuickView"] = new("MiQuickView", Teal),
        ["nc_QuickLook"] = new("MiQuickView", Blue),
        ["nc_ShowTreePane"] = new("FmBarBranch", Yellow),
        ["nc_100Percent"] = new("MiFullView", Blue),
        ["nc_PanelsSplitPercent"] = new("MiSplitView", Blue),
        ["nc_SrcByName"] = new("T:ab|cd", Red),
        ["nc_SrcByExt"] = new("T:x.ab|y.cd", Blue),
        ["nc_GroupByNone"] = new("MiMinusCircle", Gray),
        ["nc_ForgetFolderView"] = new("MiHistory", Gray),
        ["nc_ToggleSidebar"] = new("MiColumns", Blue),
        ["nc_ToggleFolderNotes"] = new("MiComments", Teal),
        ["nc_NewFolderNote"] = new("MiDoc", Teal, "OvPlus", Green),
        ["nc_CustomizeToolbar"] = new("FmBarCommands", Blue, "OvPencil", Orange),
        ["nc_GroupByType"] = new("MiTag", Blue),
        ["nc_GroupByDate"] = new("MiHistory", Orange),
        ["nc_GroupByName"] = new("T:A|B", Red),
        ["nc_GroupByColumn"] = new("MiColumns", Teal),
        ["nc_ToggleColumn"] = new("MiColumns", Blue),
        ["column.file.created"] = new("MiHistory", Green),
        ["column.file.modified"] = new("MiHistory", Orange),
        ["column.file.kind"] = new("MiTag", Blue),
        ["column.file.version"] = new("T:1.2|3.4", Purple),
        ["column.comment.text"] = new("MiComments", Blue),
        ["column.tags.names"] = new("MiTag", Red),
        ["nc_SrcByDateTime"] = new("T:'05|'06", Purple),
        ["nc_SrcBySize"] = new("T:05k|60k", Green),
        ["nc_SrcUnsorted"] = new("T:xyz|ysz", Gray),
        ["nc_SrcNegOrder"] = new("T:z..|..a", Gray),
        ["nc_SrcComments"] = new("MiComments", Blue),
        ["nc_SrcAutoColumns"] = new("MiColumns", Teal),
        ["nc_SrcAllFiles"] = new("MiStar", Orange),
        ["nc_SrcExecs"] = new("FmExecutableIcon", Green),
        ["nc_SrcLastFilter"] = new("MiStar", Purple),
        ["nc_SrcUserSpec"] = new("MiFilter", Orange),
        ["nc_SrcOnlySelected"] = new("MiSelectAll", Red),
        ["nc_VerticalPanels"] = new("MiStacked", Blue),
        ["nc_NetConnect"] = new("MiNetwork", Green),
        ["nc_NetDisconnect"] = new("MiNetwork", Gray, "OvX", Red),
        ["nc_FtpNewConnection"] = new("MiGlobe", Blue, "OvPlus", Green),
        ["nc_ButtonConfig"] = new("FmBarCommands", Green),
        ["nc_VertButtonConfig"] = new("FmBarCommands", Teal),
        ["nc_ResetButtonBar"] = new("FmBarCommands", Green, "OvArrowLeft", Orange),
        ["nc_ResetVertButtonBar"] = new("FmBarCommands", Teal, "OvArrowLeft", Orange),
        // the button bars' own menu items (right click on a button)
        ["bar.edit"] = new("MiPencil", Orange),
        ["bar.delete"] = new("MiTrash", Red),
        ["bar.left"] = new("MiArrowLeft", Blue),
        ["bar.right"] = new("MiArrowRight", Blue),
        ["bar.up"] = new("MiArrowUp", Blue),
        ["bar.down"] = new("MiArrowDown", Blue),
        ["bar.separator"] = new("MiSplit", Gray),
        ["nc_EditConfig"] = new("MiDoc", Gray, "OvX", Red),
        ["nc_ConfigStartMenu"] = new("MiTerminal", Blue, "OvPlus", Green),
        ["nc_SetColorScheme"] = new("MiTheme", Orange),
        ["nc_Keyboard"] = new("MiKeyboard", Gray),
        ["nc_WelcomeTour"] = new("MiKeyboard", Blue, "OvPlay", Green),
        ["nc_PictureTool"] = new("FmImageIcon", Teal, "OvArrowRight", Blue),
        ["nc_PhotoMap"] = new("MiLocation", Red),
        ["nc_EditMusicTags"] = new("FmAudioIcon", Purple, "OvPencil", Orange),
        ["nc_Gallery"] = new("FmImageIcon", Blue),
        ["nc_About"] = new("MiInfo", Blue),
        ["nc_SwitchHidSys"] = new("FmBarHidden", Gray),
        ["nc_SwitchHidden"] = new("FmBarHidden", Gray),
        ["nc_SwitchSystem"] = new("FmBarHidden", Orange),
        ["nc_SwitchColors"] = new("MiTheme", Purple),
        ["nc_SwitchSizeDisplay"] = new("MiPie", Blue),
        ["nc_SwitchAutoDirSizes"] = new("MiPie", Teal),
        ["nc_SwitchButtonBar"] = new("FmBarCommands", Gray),
        ["nc_SwitchVertButtonBar"] = new("FmBarCommands", Gray),
        ["nc_SwitchDarkmode"] = new("MiTheme", Blue),
        // Net
        ["nc_RemoteConnection"] = new("MiGlobe", Blue),
        ["nc_NewConnection"] = new("MiGlobe", Blue, "OvPlus", Green),
        ["nc_OpenConnection"] = new("MiGlobe", Blue),
        ["nc_ConnectionsMenu"] = new("MiGlobe", Blue),
        ["nc_PluginsMenu"] = new("MiPlug", Purple),
        ["nc_OpenNetwork"] = new("MiNetwork", Blue),
        ["nc_FtpDisconnect"] = new("MiGlobe", Gray, "OvX", Red),
        ["nc_DownloadUrl"] = new("MiGlobe", Blue, "OvArrowDown", Green),
        ["nc_MasterPassword"] = new("MiKey", Yellow),
        ["nc_LinkConnect"] = new("MiMonitor", Blue, "OvArrowRight", Green),
        ["nc_LinkShare"] = new("MiMonitor", Teal, "OvArrowLeft", Green),
        ["nc_SshTunnels"] = new("MiNetwork", Purple, "OvArrowRight", Green),
        ["nc_SshKeys"] = new("MiKey", Purple),
        ["nc_NetworkTools"] = new("MiGlobe", Teal),

        // the connection manager's own menus
        ["connections.new"] = new("MiGlobe", Blue, "OvPlus", Green),
        ["connections.folder"] = new("MiFolderOpen", Yellow, "OvPlus", Green),
        ["connections.connect"] = new("MiPlug", Green),
        ["connections.favorite"] = new("MiStar", Yellow),
        ["connections.duplicate"] = new("MiCopy", Blue),
        ["connections.copy"] = new("MiClipboard", Gray),
        ["connections.forget"] = new("MiKey", Gray, "OvX", Red),
        ["connections.rename"] = new("MiPencil", Gray),
        ["connections.delete"] = new("MiTrash", Red),
        ["connections.import"] = new("MiArrowDown", Blue),
        ["connections.export"] = new("MiArrowUp", Green),
        ["connections.files"] = new("MiFolderOpen", Yellow),
        ["terminal.log"] = new("MiPencil", Red),
        ["terminal.logstop"] = new("MiX", Red),
        ["terminal.logfolder"] = new("MiFolderOpen", Yellow),
        ["terminal.snippet"] = new("MiArrowRight", Green),
        ["terminal.shell"] = new("MiTerminal", Blue), // a shell of the new tab list where its program has no icon
        ["terminal.ai.suggest"] = new("MiStar", Blue),
        ["terminal.ai.explain"] = new("MiStar", Orange),
        ["terminal.snippets.edit"] = new("MiPencil", Gray),
        ["terminal.split.none"] = new("MiMonitor", Gray),
        ["terminal.split.columns"] = new("MiColumns", Blue),
        ["terminal.split.rows"] = new("MiSplitView", Blue),
        ["terminal.split.four"] = new("MiSplit", Blue),
        ["nc_Plugins"] = new("MiPlug", Purple),
        // Commands
        ["nc_SearchFor"] = new("MiSearch", Blue),
        ["nc_FindDuplicates"] = new("MiCopy", Orange),
        ["nc_DiskUsage"] = new("MiPie", Teal),
        ["nc_DiskCleanup"] = new("MiDrive", Teal, "OvCheck", Green),
        ["nc_SearchStandalone"] = new("MiSearch", Teal, "OvArrowRight", Green),
        ["nc_VolumeLabel"] = new("MiTag", Orange),
        ["nc_RestoreFromTrash"] = new("MiTrash", Gray, "OvArrowLeft", Green),
        ["nc_EmptyTrash"] = new("MiTrash", Red, "OvX", Red),
        ["nc_SysInfo"] = new("MiChip", Teal),
        ["nc_SyncDirs"] = new("MiSwap", Green),
        ["nc_Backups"] = new("MiDrive", Blue, "OvArrowLeft", Green),
        ["nc_RunBackup"] = new("MiDrive", Blue, "OvArrowLeft", Green),
        ["nc_ExecuteTerminal"] = new("MiTerminal", Gray),
        ["nc_InternalTerminalHere"] = new("MiTerminal", Gray),
        ["nc_ShowMainMenu"] = new("MiKeyboard", Gray),
        ["nc_ToggleTerminal"] = new("MiTerminal", Blue),
        ["nc_MaximizeTerminal"] = new("MiTerminal", Blue),
        ["nc_SwitchWorkspaceTab"] = new("FmBarTab", Blue),
        ["nc_OpenDesktop"] = new("MiDesktop", Blue),
        ["nc_BackgroundTransfers"] = new("MiTransfer", Green),
        ["nc_MatchSrc"] = new("MiEquals", Blue),
        ["nc_RereadSource"] = new("MiRefresh", Green),
        ["nc_CountDirContent"] = new("MiPie", Yellow),
        ["nc_RevealInExplorer"] = new("FmFolderIcon", Yellow, "OvSearch", Blue),
        ["nc_Config"] = new("MiGear", Gray),
        ["nc_CommandBrowser"] = new("MiKeyboard", Gray),
        ["nc_CommandPalette"] = new("MiKeyboard", Purple, "OvSearch", Blue),
        ["nc_QuickOpen"] = new("MiDoc", Blue, "OvSearch", Orange),
        ["nc_ConvertToPdf"] = new("MiDoc", Red, "OvArrowRight", Red),
        ["nc_PdfMerge"] = new("MiCombine", Red),
        ["nc_PdfSplit"] = new("MiSplit", Red),
        ["nc_PdfRotate"] = new("MiRefresh", Red),
        ["nc_PdfDeletePages"] = new("MiDoc", Red, "OvX", Red),
        ["pdf.tools"] = new("MiDoc", Red),
        ["nc_Encrypt"] = new("MiLock", Orange),
        ["nc_Decrypt"] = new("MiLock", Green, "OvCheck", Green),
        ["nc_CopyMyPublicKey"] = new("MiKey", Orange, "OvArrowRight", Blue),
        ["nc_NewVault"] = new("MiLock", Orange, "OvPlus", Green),
        ["nc_LockVaults"] = new("MiLock", Gray),
        ["nc_SuggestCommand"] = new("MiStar", Blue),
        ["nc_SuggestComments"] = new("MiStar", Blue),
        ["nc_ToggleAssistant"] = new("MiStar", Purple),
        ["nc_AskAssistant"] = new("MiStar", Purple),
        ["nc_Undo"] = new("MiHistory", Blue, "OvArrowLeft", Orange),
        ["nc_UndoHistory"] = new("MiHistory", Blue, "OvSearch", Orange),
        ["nc_AddButton"] = new("FmBarCommands", Blue, "OvPlus", Green),
        ["nc_CheckForUpdates"] = new("MiRefresh", Blue, "OvArrowDown", Green),
        ["nc_ExportSettings"] = new("MiSave", Blue, "OvArrowRight", Green),
        ["nc_ImportSettings"] = new("MiFolderOpen", Yellow, "OvArrowDown", Green),
        ["nc_ExternalTools"] = new("MiHammer", Blue, "OvPlus", Green), // MiDownload does not exist (the item had no icon)
        ["nc_RestoreSettings"] = new("MiHistory", Blue, "OvArrowLeft", Green),
        ["nc_SyncSettingsHere"] = new("MiRefresh", Blue, "OvPlus", Green),
        ["nc_SyncSettingsNow"] = new("MiRefresh", Blue),
        ["nc_StopSettingsSync"] = new("MiRefresh", Blue, "OvX", Red),
        ["nc_TakeSyncedSettings"] = new("MiRefresh", Blue, "OvArrowDown", Green),
        ["nc_KeepMySettings"] = new("MiRefresh", Blue, "OvArrowRight", Green),
        ["nc_AddUserCommand"] = new("MiTerminal", Blue, "OvPlus", Green),

        // the right click menu of the folder tree (panel tree, folder tree window)
        ["tree.mkdir"] = new("FmFolderIcon", Yellow, "OvPlus", Green),
        ["tree.rename"] = new("MiPencil", Blue),
        ["tree.delete"] = new("MiTrash", Red),
        ["tree.other"] = new("MiSplitView", Blue),
        ["tree.tab"] = new("MiTabs", Yellow, "OvPlus", Green),
    };

    /// <summary>Commands that have an icon (tests).</summary>
    public static IReadOnlyCollection<string> Commands => s_map.Keys;

    /// <summary>Commands left without a menu icon on purpose.</summary>
    public static IReadOnlySet<string> WithoutIcon { get; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        "nc_NetShareDir", "nc_NetUnshareDir", "nc_SwitchAdminShares", "nc_FtpDownloadList", "nc_SwitchDarkNormal",
        "nc_SavePosition", "nc_SaveSettings",
    };

    /// <summary>Sets an icon on every menu item (recursively) whose command parameter has one.</summary>
    public static void Apply(IEnumerable<object?> items)
    {
        foreach (var item in items.OfType<MenuItem>())
        {
            // Submenu headers name their icon's command in Tag.
            if (item.Icon is null && (item.CommandParameter ?? item.Tag) is string parameter && Create(parameter) is { } icon)
            {
                item.Icon = icon;
            }
            // Icons > show checked items as pressed buttons: the icon gets a pressed background instead of a check mark.
            item.Classes.Set("pressedcheck", PressedChecks && item.ToggleType == MenuItemToggleType.CheckBox && item.Icon is not null);
            Apply(item.Items);
        }
    }

    /// <summary>Icons > a frame around the menu icons.</summary>
    public static bool Frame { get; set; }

    /// <summary>Icons > checked items as pressed buttons instead of check marks.</summary>
    public static bool PressedChecks { get; set; } = true;

    /// <summary>Removes the icons again (setting "icons in the main menu" off).</summary>
    public static void Clear(IEnumerable<object?> items)
    {
        foreach (var item in items.OfType<MenuItem>())
        {
            item.Icon = null;
            item.Classes.Set("pressedcheck", false);
            Clear(item.Items);
        }
    }

    /// <summary>Builds the icon for a command line ("nc_X param" uses nc_X), or null; drawn as the icon pack says.</summary>
    public static Control? Create(string command, Core.Config.IconPack? pack = null)
    {
        pack ??= Icons.IconPacks.Current;
        var name = command.Split(' ', 2)[0];
        if (name == "nc_NewConnection" && command.Length > name.Length
            && Icons.BrandIcons.ProtocolOf(command[(name.Length + 1)..].Trim()) is { } protocol)
        {
            return Wrap(Icons.BrandIcons.Create(protocol)); // the type's product mark
        }
        if (!s_map.TryGetValue(name, out var spec))
        {
            return null;
        }
        if (spec.Glyph.StartsWith("T:", StringComparison.Ordinal))
        {
            var text = pack.Style == Core.Config.IconPackStyle.Monochrome ? Icons.IconPacks.MonochromeBrush(pack) : Paint(spec.Color, pack);
            return Wrap(TextIcon(spec.Glyph[2..], text));
        }
        if (Icons.IconPacks.Glyph(spec.Glyph, pack) is not { } glyph)
        {
            return null;
        }
        var panel = new Panel { Width = 16, Height = 16 };
        var badge = spec.Badge is null || !pack.Badges ? null : Icons.IconPacks.Glyph(spec.Badge, pack);
        if (badge is not null && Find("OvHalo") is { } halo)
        {
            glyph = new CombinedGeometry(GeometryCombineMode.Exclude, glyph, halo);
        }
        panel.Children.Add(Icons.IconPacks.Draw(glyph, Paint(spec.Color, pack), pack));
        if (badge is not null)
        {
            panel.Children.Add(Icons.IconPacks.Draw(badge, Paint(spec.BadgeColor ?? spec.Color, pack), pack));
        }
        return Wrap(panel);
    }

    /// <summary>Every icon sits in a border: frame (Icons > 3D frame) and pressed background for checked items.</summary>
    private static Border Wrap(Control icon)
    {
        var border = new Border { Child = icon, Padding = new Thickness(1), CornerRadius = new CornerRadius(2) };
        border.Classes.Add("menuicon");
        if (Frame)
        {
            border.Classes.Add("framed");
        }
        return border;
    }

    /// <summary>Two tiny lines of text ("ab" over "cd"): the sort icons.</summary>
    private static Control TextIcon(string text, IBrush color)
    {
        var lines = text.Split('|');
        var stack = new StackPanel { Width = 16, Height = 16, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        foreach (var line in lines)
        {
            stack.Children.Add(new TextBlock
            {
                Text = line,
                FontSize = 7,
                LineHeight = 7.5,
                FontWeight = FontWeight.Bold,
                Foreground = color,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Center,
                Classes = { "noloc" },
            });
        }
        return stack;
    }

    private static Geometry? Find(string key) =>
        Application.Current?.TryGetResource(key, null, out var value) == true ? value as Geometry : null;

    private static ImmutableSolidColorBrush Brush(byte r, byte g, byte b) => new(Color.FromRgb(r, g, b));
}
