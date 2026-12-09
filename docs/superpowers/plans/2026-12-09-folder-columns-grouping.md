# Optional columns and grouping by any column — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Each folder can show extra columns (Created, Modified, Kind, Version, Comment, Tags) by choice, and the list can be grouped by any column the panel shows.

**Architecture:** `FolderView` / `PanelSettings` get a list of extra field ids and a string grouping key; the panel's custom columns become "column set's + folder's extra"; grouping is computed from a column key instead of the `PanelGrouping` enum (still read from old files). A header right-click menu and a dynamic Show > Group by menu drive it.

**Tech Stack:** C# / .NET 10, Avalonia 12, xunit v3 (headless App tests).

**Spec:** `docs/plans/folder-columns-grouping.md`

## Global Constraints
- Every action is an `nc_*` command; menus call commands; every menu item gets an icon (`Services/MenuIcons.cs`).
- New UI texts: English in code, keys in en/tr/de/es/fr/zh through `python3 build/add_l10n_keys.py <json> src/NextCommander.App/Localization`; the same English text has one key.
- `dotnet build` has warnings as errors. App tests touching Avalonia statics are `[AvaloniaFact]`.
- Commit only when the user asks ("commit sürecini ilerlet"): the per-task "commit" steps below are skipped; everything goes into one commit later.
- Update CLAUDE.md (Folder views paragraph), docs/guide + web/content/guides/tr (same headings, `cd web && node build.mjs --check`).

## Review Focus
- An old `folderviews.json` / `settings.json` with `"Grouping": "Type"` must open grouped by Kind, not ungrouped (Task 1 test).
- Grouping by a field whose values load in the background: rows first in "…", regrouped when the values arrive, cursor and marks kept (Task 3 test).
- A column in both the column set and the folder's extras shows once (Task 2 test).
- Grouping by a column that is then hidden: the grouping falls back to none rather than grouping by an invisible column (Task 3 test).
- Brief / thumbnails view grouped by an extra field still loads that field (Task 3 test).

---

### Task 1: Storage: extra columns and the grouping key

**Files:**
- Modify: `src/NextCommander.Core/Config/AppSettings.cs` (enum `PanelGrouping` stays, `[Obsolete]`-free; `PanelSettings`)
- Modify: `src/NextCommander.Core/Config/FolderViews.cs`
- Create: `src/NextCommander.Core/Config/GroupKeys.cs`
- Test: `tests/NextCommander.Core.Tests/FolderViewStoreTests.cs`

**Interfaces:**
- Produces: `static class GroupKeys { const string Name="Name", Extension="Extension", Size="Size", Date="Date", Attributes="Attributes", CustomPrefix="custom:"; static string? FromLegacy(PanelGrouping g); static string Custom(string field) }` — `FromLegacy`: None→null, Type→"custom:file.kind", Date→"Date", FirstLetter→"Name".
- Produces: `PanelSettings.GroupBy` (`string?`), `PanelSettings.Columns` (`List<string>`), `FolderView.GroupBy` (`string?`), `FolderView.Columns` (`List<string>`). The old `Grouping` properties stay for reading only: `[JsonIgnore(Condition = WhenWritingDefault)]`; after deserializing (store load, `SettingsStore` read) a non-None `Grouping` with a null `GroupBy` is moved: `GroupBy = FromLegacy(Grouping); Grouping = None`. Do it in a `Normalize()` method on both classes, called by `FolderViewStore`'s load and where `AppSettings` panel settings are read (find the existing post-load fix-ups in `SettingsStore`).
- `FolderView.Clone()` copies `Columns` (new list) and `GroupBy`.

- [ ] **Step 1: Tests** in `FolderViewStoreTests`: `LegacyGroupingIsReadAsAColumnKey` — a JSON file with `{"C:/x":{"Grouping":"Type"}}` loads with `GroupBy == "custom:file.kind"`, and after `Save` the file has no `"Grouping"`; `ColumnsAndGroupByRoundTrip` — `Set` with `Columns = ["file.created","tags.names"]`, `GroupBy = "Size"`, reload, equal. Update the existing test using `v.Grouping = PanelGrouping.Date` to `v.GroupBy = GroupKeys.Date`.
- [ ] **Step 2:** `dotnet test tests/NextCommander.Core.Tests --filter FolderViewStore` → FAIL (members missing).
- [ ] **Step 3:** Implement as in Interfaces.
- [ ] **Step 4:** Same command → PASS.

### Task 2: New fields and the panel's effective columns

**Files:**
- Modify: `src/NextCommander.Core/Columns/Columns.cs` (`FileInfoColumns`)
- Create: `src/NextCommander.Core/Columns/FileVersions.cs`
- Modify: `src/NextCommander.App/ViewModels/PanelViewModel.cs` (`ColumnFields`, `CustomTexts`, `StartColumnLoad`), `PanelViewModel.FolderViews.cs`
- Modify: `src/NextCommander.App/Controls/DetailColumns.cs`
- Test: `tests/NextCommander.Core.Tests/ColumnTests.cs` (or the existing columns test file), `tests/NextCommander.App.Tests/FolderViewTests.cs`

**Interfaces:**
- Produces fields in `FileInfoColumns.Fields`: `file.modified` ("Modified", Date → `entry.LastWriteTime`), `file.kind` ("Kind", Text → `FileKinds.KindTitle(entry)`), `file.version` ("Version", Text → `FileVersions.Of(entry)`).
- `FileKinds` is App-only (`Services/Icons/FileKinds.cs`, Avalonia types): Core gets `public static Func<VfsEntry, string?>? FileInfoColumns.KindOf { get; set; }` (null → `file.kind` is null); the App sets it once where the column registry is built (`MainWindowViewModel` ctor, line ~102) to `PanelViewModel.KindTitle(VfsEntry)` — a new public static method holding the title switch now inside `GroupOf`'s Type case ("Folder" for directories, else "Archives", "Images", "Audio", "Videos", "Code", "Documents" (Document or Pdf), "Programs", "Other files").
- `FileVersions.Of(VfsEntry) : string?` — local files only. Windows: `FileVersionInfo.GetVersionInfo(path).FileVersion` (trimmed; null when empty) for any file. macOS: a directory ending in `.app` → `Contents/Info.plist` `CFBundleShortVersionString` (XML plist read with `XDocument`; binary plist → null). Else null.
- Produces `PanelViewModel.ShownFields : IReadOnlyList<string>` = column set's fields then `_panelSettings.Columns` not already in it (ordinal-ignore-case). `LoadFields` = `ShownFields` + the group field when `GroupBy` is `custom:`.
- `IReadOnlyList<string> PanelViewModel.ExtraColumns` (the folder's), `void ToggleColumn(string field)` (adds/removes in `_panelSettings.Columns`, `RecordFolderView`, rebuild, `OnPropertyChanged(nameof(ColumnLayout))` so `DetailColumns` is rebuilt; if the hidden column was the group key → `SetGrouping(null)`).
- `public static readonly string[] PanelViewModel.OptionalColumns = ["file.created","file.modified","file.kind","file.version","comment.text","tags.names"]`.
- `ApplyFolderView` / `CurrentFolderView` / `RecordFolderView` carry `Columns` (and `GroupBy`, Task 3). `DefaultFolderView()` has empty `Columns`.
- `DetailColumns.For`: custom columns from `vm.ShownFields` (header: the set's spec header when the field is the set's, else the field's `DisplayName`; width: kept width, else the set's spec width, else 110); `Custom[i]` index follows `ShownFields`. Today `StartColumnLoad` / `CustomTexts` bail out when `ActiveColumnSet` is null: they now use `LoadFields` / `ShownFields` instead.

- [ ] **Step 1: Tests.** Core: `FileInfoColumnsGiveModifiedAndKind` (a temp .txt: `file.modified == LastWriteTime`, `file.kind` is what a stub `KindOf` returns, null without one; restore `KindOf` in a finally); `VersionOfAnAppBundle` (`[Fact]`, macOS only via `if (!OperatingSystem.IsMacOS()) return;`: a temp `A.app/Contents/Info.plist` with `CFBundleShortVersionString` = "1.2.3" → "1.2.3"). App `FolderViewTests`: `A_shown_column_is_kept_per_folder` — in folder a `ToggleColumn("file.created")`, the Detail control's `Columns` contain key `custom:file.created`; navigate to b: absent; back to a: present. `A_column_in_the_set_and_the_folder_shows_once` — active set with `file.created`, `ToggleColumn("file.created")` → the key appears once.
- [ ] **Step 2:** run both filters → FAIL.
- [ ] **Step 3:** implement.
- [ ] **Step 4:** run → PASS; `dotnet test tests/NextCommander.App.Tests --filter "DetailList|FolderView|ColumnSet"` still passes.

### Task 3: Grouping by a column key

**Files:**
- Modify: `src/NextCommander.App/ViewModels/PanelViewModel.cs` (grouping section 1778-1990, `StartColumnLoad`'s after-load re-sort)
- Modify: `src/NextCommander.App/ViewModels/MainWindowViewModel.cs:1508-1512`
- Test: `tests/NextCommander.App.Tests/GroupHeaderTests.cs`, update `FolderViewTests.cs`, `PanelToolsTests.cs:197`

**Interfaces:**
- Consumes: `GroupKeys`, `ShownFields`, `LoadFields`, `ColumnValues.TryGet`.
- Produces: `string? PanelViewModel.Grouping` (was `PanelGrouping`), `void SetGrouping(string? key)`, `IReadOnlyList<(string Key, string Header)> PanelViewModel.GroupableColumns` (Name, Extension when the extension column shows, the shown custom fields with their headers, Size / Date / Attributes when the standard columns show), `static (string Key, string Title, int Rank, string Order) GroupOf(VfsEntry entry, string key, DateTime now, Func<string, (bool Loaded, object? Value)> value)`.
- Rules of `GroupOf` (folders first as now: `("folders","Folders",-1,"")`): "Name" = first letter (now); "Date" = `DateGroup(LastWriteTime)`; "Size" = Empty (0) / Tiny (<16 KB) / Small (<1 MB) / Medium (<128 MB) / Large (<1 GB) / Huge, rank in that order; "Extension" = upper-case extension, "No extension" last; "Attributes" = the attribute text; `custom:<f>`: not loaded → `("pending","…",99998,"")`; a `DateTime` value → `DateGroup`; `custom:file.kind` → the title, "Other files" rank 1 (as now); `custom:tags.names` → the text, null → "No tags" last; others → `Format`ted text, null/empty → "(empty)" last; numbers ordered by value (Order = invariant number padded) else by text.
- `Group(...)` uses `GroupOf` with the key; the reverse rule: Date-like keys reversed when sorted by that column ascending, "Name" when sorted by name descending (as now; for a custom date field: `SortField == field && !SortDescending`).
- After a background load finishes, the list is rebuilt when `SortField` is set **or** `Grouping` starts with `custom:` (cursor and marks kept, as the sort does now).
- If `Grouping` is not among `GroupableColumns` when the columns change (hidden column, other column set) → `SetGrouping(null)` without recording.
- Commands: `nc_GroupByNone` → null, `nc_GroupByType` → `custom:file.kind`, `nc_GroupByDate` → "Date", `nc_GroupByName` → "Name"; new `nc_GroupByColumn` (parameter: a key; empty → none) and `nc_ToggleColumn` (parameter: a field id). Grouping by a custom field the panel does not show (Type from the menu) adds nothing to the columns: `LoadFields` covers it.

- [ ] **Step 1: Tests** (`GroupHeaderTests`): `Groups_by_size_ranges` (files of 0, 10 B, 2 MB → headers "Empty", "Tiny", "Medium" in that order); `Groups_by_tags_combination` (a TagStore with x→Work, y→Work+Urgent → headers "Work", "Work, Urgent", "No tags"; each file once); `Groups_by_a_background_field_after_its_values_arrive` (group by `custom:file.created`; after settle no "…" header, the files under date headers, the marked file still marked); `Hiding_the_grouped_column_ends_the_grouping` (`ToggleColumn("tags.names")`, `SetGrouping("custom:tags.names")`, toggle again → `Grouping` null); `Brief_view_grouped_by_kind` (Brief view, `nc_GroupByType` → "Documents" header for a .txt). Update existing tests to strings (`GroupKeys.Date`, `"custom:file.kind"`).
- [ ] **Step 2:** `dotnet test tests/NextCommander.App.Tests --filter "GroupHeader|FolderView|PanelTools"` → FAIL.
- [ ] **Step 3:** implement.
- [ ] **Step 4:** same → PASS.

### Task 4: Menus: header right click and Show > Group by

**Files:**
- Modify: `src/NextCommander.App/Views/FilePanelView.axaml.cs` (ContextRequested at ~line 116: open the header menu instead of swallowing)
- Create: `src/NextCommander.App/Views/FilePanelView.HeaderMenu.cs`
- Modify: `src/NextCommander.App/Controls/DetailListControl.cs` (`public int ColumnAt(Point point)` on the header: index or -1)
- Modify: `src/NextCommander.App/Views/MainMenuItems.axaml:216-222` (`x:Name="GroupByMenu"`, children filled in code), `src/NextCommander.App/Views/MainWindow.axaml.cs` (`FillGroupByMenu` on `SubmenuOpened`, like `FillColumnSetsMenu`)
- Modify: `src/NextCommander.App/Services/MenuIcons.cs` (`nc_GroupByColumn`, `nc_ToggleColumn`, keys `column.<field>` for the six optional columns)
- Modify: `src/NextCommander.App/Localization/*.json` via `build/add_l10n_keys.py`
- Test: `tests/NextCommander.App.Tests/GroupHeaderTests.cs`

**Interfaces:**
- Consumes: `OptionalColumns`, `ExtraColumns`, `ToggleColumn`, `GroupableColumns`, `Grouping`, `SetGrouping`.
- `ContextMenu FilePanelView.HeaderMenu(string? columnKey)` (internal for tests): the six optional columns as check items (`ToggleType=CheckBox`, `IsChecked` = in `ExtraColumns` or in the column set; set's own columns disabled), separator, "Group by this column" (only when `columnKey` is groupable; checked when it is the grouping), "No groups". Icons when the menu opens (`Opening` and `Opened`). Headers: the fields' display names ("Created", "Modified", "Kind", "Version", "Comment", "Tags").
- `FillGroupByMenu`: "No groups" (radio), separator, each `GroupableColumns` entry (radio, checked = `Grouping`), plus "Kind" when not among them (it is the old Type). Clicking runs `nc_GroupByColumn <key>`.
- New English texts (one key each): "Group by this column", "Group by a column (parameter: the column's key)", "Show or hide a column in this folder (parameter: the field)", "Modified", "Kind", "Version", "Empty", "Tiny", "Small", "Medium", "Large", "Huge", "No extension", "No tags", "(empty)" — check en.json first: reuse an existing key for a text that already has one.

- [ ] **Step 1: Test** `Header_menu_toggles_a_column_and_groups_by_it`: `HeaderMenu("Size")` has a "Created" check item; clicking it adds `file.created` to `ExtraColumns`; the "Group by this column" item sets `Grouping` to "Size". `Group_by_menu_lists_the_shown_columns`: after `ToggleColumn("tags.names")`, the filled menu contains "Tags".
- [ ] **Step 2:** run → FAIL.
- [ ] **Step 3:** implement; run `python3 build/add_l10n_keys.py` with the texts in all six languages.
- [ ] **Step 4:** run the filter → PASS; `dotnet test tests/NextCommander.App.Tests --filter "Localization|UserFiles|MenuIcon"` → PASS.

### Task 5: Docs and full run

**Files:** `CLAUDE.md` (Folder views paragraph: `Columns`, `GroupBy`, `GroupKeys`, `ToggleColumn`, header menu), `docs/guide/<the panel guide with Group by>.md` + `web/content/guides/tr/<same>.md` (same headings), `docs/remaining-work.md` (done entry), `docs/plans/folder-columns-grouping.md` (status line).

- [ ] **Step 1:** write the docs; `cd web && node build.mjs --check` → no errors.
- [ ] **Step 2:** `dotnet build` (0 warnings), `dotnet test tests/NextCommander.Core.Tests`, `dotnet test tests/NextCommander.App.Tests` → all pass (the known SMB integration failure aside, which needs servers).
