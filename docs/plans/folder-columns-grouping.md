# Optional columns and grouping by any column (design)

Status: implemented 9 December 2026 (plan: `docs/superpowers/plans/2026-12-09-folder-columns-grouping.md`).

User's request, 9 December 2026: in the panel, (1) grouping by every column the panel shows, (2) the columns
Created, Modified, Kind, Version, Description (comment) and Tags hidden by default and shown by choice; each folder
remembers its own choice.

## Goals
- A right click on the full view's column header opens a menu: a switch per optional column, then "Group by this
  column" for the column under the pointer, and "No groups".
- Show > Group by lists No groups and every column the panel shows now (built-in, the column set's, the folder's extra
  ones).
- The shown extra columns and the grouping column are kept per folder with the rest of its view (`FolderView`).
- Grouping by a column whose values are computed in the background waits for them like sorting does: the list is
  grouped again when they arrive.

## Non-goals
- No new column set editor; column sets stay as they are.
- Grouping by more than one column at a time.

## Approaches
1. **The folder's extra columns on top of the column set (chosen).** `FolderView.Columns` lists field ids; the panel
   shows them after the column set's columns, before Size. Values come through `ColumnValueService` like the custom
   columns. Grouping becomes one column key.
2. A hidden automatic column set per folder: mixes with the user's own sets (the list, auto path masks). Rejected.

## Design
- Fields: the existing `file.created`, `comment.text`, `tags.names`; new `file.modified` (Date), `file.kind`
  (the program's kind: Folder, Documents, Images ... as the type grouping names them) and `file.version`
  (Windows: the file version of exe / dll / msi...; macOS: CFBundleShortVersionString of an .app bundle's Info.plist;
  else empty). The optional-column list in the menu is these six (fixed order).
- `FolderView.Columns` (`List<string>`), `FolderView.GroupBy` (string column key: "Name", "Extension", "Size", "Date",
  "Attributes" or "custom:<field>"; null = none). The old `Grouping` enum is read and turned into a key once:
  Type → custom:file.kind, Date → Date, FirstLetter → Name. The tab's own `PanelSettings` get the same two values
  (the default view for folders without one); `DefaultFolderView` carries them.
- `PanelViewModel`: the effective custom columns = column set's + folder's extra ones without duplicates
  (`CustomTexts`, `StartColumnLoad`, `DetailColumns.For` use that list). `SetGrouping(string? key)`,
  `ToggleFolderColumn(field)`; `RecordFolderView` stores both.
- Group of an entry by key: folders stay a group of their own first (as now). Name → first letter (now); Date and
  Date-kind fields → the date groups (now); Size → Empty / Tiny (<16 KB) / Small (<1 MB) / Medium (<128 MB) /
  Large (<1 GB) / Huge; Extension → the extension in upper case, "No extension"; Attributes → the attribute text;
  `tags.names` → the group of its tags as shown ("Work", "Work, Urgent"; a row appears once: the same file in two groups
would break the cursor and the marks), untagged ones in "No tags"; other fields → each distinct
  formatted value, "(empty)" for none, "…" while not loaded. Kind keeps its rank (Other files last).
- Commands: `nc_GroupByNone`, `nc_GroupByType`, `nc_GroupByDate`, `nc_GroupByName` stay (keys above);
  new `nc_GroupByColumn <key>` and `nc_ToggleColumn <field>`; menu icons, texts in the six languages.
- The header menu in `FilePanelView` (right click on the drawn header of `DetailListControl`), icons as all menus.

## Left to the builder
- Exact placement of the header hit test, the Show > Group by menu filled when it opens.
- Tests: Core (FolderView round trip with the old enum), App (toggle a column, group by size / tags / a custom field,
  per-folder memory).
