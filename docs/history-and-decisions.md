# Development history and decisions

Developed with Claude Code in November 2026. This file keeps the information from the session notes inside the project.

## Initial decisions (user)
- **Goal:** A keyboard-driven, cross-platform dual-pane file manager for personal use.
- **Technology:** C# .NET 10 + Avalonia (11.3 at first, 12.1 since 13 November 2026).
- **Look:** Classic dual-pane layout and shortcuts, modern theme, dark and light mode.
- **Scope:** The main feature groups of a dual-pane file manager, in phases.

## Phases
| Phase | Content |
|---|---|
| 0 | Solution, central packages, DI, Serilog, settings, theme, CI, main window skeleton |
| 1 | Dual panel: detailed/brief view, sorting, color rules, selection, F5–F8, JobQueue and progress, clipboard, drag and drop, folder size |
| 2 | Tabs, history, hotlist, quick search and filter, command line, button bars, parameters, branch view, tree, LOADLIST, thumbnails |
| 3 | Lister (text, hex, image), editor, find files, duplicate file finder |
| 4 | Archives: entering like folders, nested archives, pack/unpack/test, encrypted zip. Sequential cache for tar.gz (60 s → 0.7 s) |
| 5 | Multi-rename, synchronize folders, compare by content, checksums, split/combine, encoding, attributes, descriptions |
| 6 | SFTP/FTP(S), connection manager, master password (`SecretStore`), plugins, column providers, column sets |
| 7 | Settings window, single window + IPC, packaging (win/linux/osx), icons. English was deliberately skipped in that phase and added later |

## Next steps (same sessions)
- **Menus:** The Files, Mark and Commands menus were reorganized.
- **Look:**
  - The dark theme was switched to the VS Code Dark+ palette.
  - Colored icons were added to the menus. The glyphs are generated with `build/make_menu_icons.py`.
- **Remaining work round:**
  - BLAKE3, verification by hashing while copying, and speed limit.
  - HTTP download (resuming with Range).
  - Mark-of-the-web.
  - 7z writing (with the 7-Zip program).
  - HTML / Markdown / RTF preview in Lister (Markdig, Avalonia.HtmlRenderer, our own RTF converter).
  - Indexed search (Everything / locate / mdfind).
  - Packer and viewer plugin interfaces.
  - Windows taskbar progress, update checker.
  - LibVLC media player.
  - English UI.
  - MSIX/DMG packaging steps.
- **Layout:**
  - Main window: drive buttons, `[label] … k / … k free` line, tabs, `▾ path\*.* * ▾` path line, `[folder]`, vertical button bar.
  - Menus: Net / Show / Configuration / Start / Help. Also the configuration window.
- **Office color themes:** White, Colorful, Dark gray, Black; Word / Excel / PowerPoint / Outlook / OneNote accent color.

## 10 November 2026
- **English as the base language:** English became the base language of the code and the language files: UI texts in the code are English, `en.json` is the base language file and `tr.json` the Turkish translation. The existing UI texts were converted with a one-off script through tr.json → key → en.json. The default language "system" means Turkish on a Turkish system, English otherwise.
- **Documentation:** The docs were translated to English; `kalan-isler.md` became [remaining-work.md](remaining-work.md) and `gecmis-ve-kararlar.md` became `history-and-decisions.md`.
- **Color theme:** "Follow the system (light / dark)" became the default. Old settings files without a theme keep the system colors.
- **Function keys:** Only divider lines between the keys; the keys take the window's background.
- **Language list:** Shown with vector flags.
- **JSON settings lists:** Validated (syntax errors with line and column, unknown fields, values); OK and Apply refuse invalid lists.
- **Default buttons:** A global style draws every default (Enter) button in the accent color.
- **Icon packs:** Colored, Monochrome, Fluent. JSON files in `IconPacks` and `<settings>/iconpacks`; styles Colored / Monochrome / Outline, palette and glyph overrides.

## Important design decisions and their reasons
- **Single URI scheme (`VfsPath`):** Local, archive (`archive://<container>!/path`), SFTP and FTP are addressed through the same interface. That way every copy combination between archive ↔ FTP ↔ local works.
- **Archive libraries:** SharpCompress cannot read the AES zips that SharpZipLib writes. So encrypted zip entries are read with SharpZipLib.
- **7-Zip CLI for 7z writing:** .NET has no reliable 7z writer. Without the program, the 7z format does not appear in the list.
- **VLC is not bundled:** The native libraries take 150–200 MB (the distribution is ~48 MB). The system's VLC is used; without it, Lister's info screen states the reason.
- **Localization without touching call sites:** There were more than 1000 texts in 64 files. A gettext-style dictionary (key = Turkish text, `{0}` patterns) and a TextBlock hook were chosen. New texts are found with `build/extract_strings.py`; `LocalizationSurveyTests` lists those missed in English mode. (Since 10 November 2026 the code texts are English and en.json is the base; see above.)
- **The settings window works on a copy:** Only the settings edited in the window are written back. That way the panel and tab state is not affected by Apply.
- **No ineffective options:** options without an implementation are not put in the UI; they are written to [remaining-work.md](remaining-work.md).
- **Single window:** Named mutex + named pipe. The listener starts early and buffers incoming requests until the window is ready. Checking the pipe with `File.Exists` was not reliable.
- **Secrets (`SecretStore`):** AES-256-GCM. The key is derived with PBKDF2 (600k) when there is a master password; otherwise DPAPI on Windows, and a file with 0600 permissions on Unix.
- **Office themes:** The Fluent palette is replaced at runtime with a new object; the Fm* brushes are written to the root of the application resources.
- **Start folder that is gone (5 December 2026):** A panel whose saved folder is gone no longer shows an error at the start: `Core/Vfs/StartFolder` gives the nearest existing folder above it, the system drive (`C:\` / `/`) when the drive is gone, and the archive's folder when an archive is gone; server paths are left to their own errors. Looked up off the UI thread (an offline network drive is slow to answer).
- **Selection pools (5 December 2026):** A pool keeps only paths (`pools.json`), never copies, so every command acts on the real files wherever they are. In a pool Del / F8 takes items out (undoable) and only *Delete the files...* / Shift+Del deletes them: a pool's Del deleting real files from many folders would be too easy to do by mistake. F5 / F6 / a drop onto a pool add to it instead of copying. Marks in a pool are keyed by full path (two folders' a.txt), and `PackJob` gives a repeated top-level name " (2)" instead of overwriting.

## Important bugs fixed (so as not to fall into them again)
- Race when showing a folder in the tree: overlapping reveals overwrote a bool flag. Solved with a counter + generation check.
- The MinValue date of implicit folders in archives crashed copying. Dates before 1980 are skipped; implicit folders take the archive's date.
- Writing tar.zst was not supported: the output was wrapped in a ZStandard stream.
- Non-ASCII passwords on FTP: the client encoding was set to UTF-8.
- Remote connection errors showed `<Read error!>`: the IOException is shown as the message, an authorization error becomes a read error line.
- Single window "pipe busy" log flood: listening stops on ERROR_PIPE_BUSY; the forwarding handler runs in the background.
- Process left after its window closed, slow next start (30 November 2026): on exit `LocalFileIndex.Dispose` read new folder trees in full (`Flush` → `RefreshNewFolders`, no cancellation) for minutes while holding the single-window mutex; the next start waited 10 s for a pipe that never came. Now the exit reads for `ExitFlushLimit` (2 s) at most, the rest stays reported for the next start (the journal's safe place is not moved then), the timers' reads stop on `_closing`; the mutex is given up before the index is saved (`Program.ReleasePrimary`), and a start that finds the mutex taken polls for the pipe or the mutex and takes over as soon as it is free.
- Release packages carried 100 MB of symbol files (SkiaSharp / HarfBuzzSharp `.pdb`, which `DebugType=none` does not cover): `NcPublishWithoutSymbols` removes `.pdb` from the publish list (win-x64 zip 87.8 → 62.6 MB).
- Start time (30 November 2026, measured with dotnet-trace): building the settings' JSON metadata by reflection took ~0.4 s on the UI thread, and the settings were read twice (the single-instance check, then the program). Now the check reads one property (`PeekSingleInstance`, `Utf8JsonReader`: 454 → 32 ms); the language read again after the plugins reuses the program's joined texts (`UiLocalization.JoinedProgramTexts`). System.Text.Json source generation for `AppSettings` was tried and dropped: still ~0.5 s, as the generated code is just as large to JIT without ReadyToRun and the string enum converter is still made by reflection. The native libraries are no longer bundled for self-extraction (written to %TEMP%\.net at each version's first start). ReadyToRun of everything: ~0.5-1 s faster but the program 147 → 345 MB, not taken. Partial ReadyToRun is (`NcReadyToRunAssemblies`, win-x64 measured with 5 alternating starts each): our own assemblies only 3.04 → 2.93 s (+17 MB); with Avalonia and the start's packages 3.41 → 1.87 s (+76 MB); without the backends of other systems (X11, FreeDesktop, Native, Metal, Vulkan, OpenGL) and what the start does not load (AvaloniaEdit, HtmlRenderer, ColorPicker, Svg) 3.41 → 1.92 s, the program 122 → 166 MB, the zip 62.6 → 79.8 MB: taken. Making it work: the plugins' DiscUtils copies are hidden from crossgen ("Multiple input files matching same simple name"); `PublishReadyToRunExclude` also drops an assembly from the references (System.Private.CoreLib, a base type's assembly: "Failed to load assembly"), so .NET's own assemblies are never excluded and the left-out ones are given back with `-r:` in `PublishReadyToRunCrossgen2ExtraArgs`; `ReferenceOnly="true"` on `ResolvedFileToPublish` makes the task throw.
- Anthropic's C# SDK (30 November 2026) was 12 MB of the program for two calls (a message, the model list): `ClaudeAiClient` now speaks HTTP itself (the request body built with `JsonObject`, the SDK's retries kept: twice on a lost connection, 408 / 409 / 429 / 5xx, the server's `retry-after` up to 10 s). win-x64: the program 165.8 → 153.7 MB, the zip 79.8 → 76.1 MB, the setup 59.6 → 57.1 MB. The other services were already plain HTTP (`OpenAiCompatibleClient`, `OllamaAiClient`).
- A compare window test failed now and then (8 December 2026): the window's file watcher reported the write made just before it opened, and with no file time noted at the reading (only after a save) the files were read again; meanwhile the mode showed `Text` while a document was read on the pool. The times are noted when the files are read, and the mode is set only once it is known.
- "editor" did not find "editör" in the settings search: accent folding (`SettingsWindow.Fold`).
- Dragging files out to Nautilus did nothing on Ubuntu 26.10 (Wayland, 8 December 2026): `UsePlatformDetect` always
  takes X11, and GNOME's XWayland bridge did not pass Avalonia's XDND drag on to native Wayland windows. Decision: the
  native Wayland backend as an experimental setting (`UseWayland`, `FM_WAYLAND`), off by default, since it loses window
  positions and embedded RDP (an X11 parent window); the default is decided after the user's test.
- Converting UI texts to English: interpolated strings and nested string literals need a real C# scanner; regular expressions are not enough.
- Running a text-conversion script more than once re-converts test data: data files must be excluded.
- Package updates (23 December 2026, user's request): security fixes Jint 4.18.2 (GHSA-w2w8-h26g-7qx3 critical: a script reaching System.Type), SSH.NET 2026.0.1, SharpCompress 0.50.12 (a Zip64 loop), MetadataExtractor 2.10.0; PDFium 162, DiscUtils 1.0.93, Markdig 1.8, Blake3 3.1, Serilog.Sinks.File 8 (its repository archived 4 December 2026); Avalonia 12.1.6 → 12.2.2 (still SkiaSharp 3.119.4). Left: Svg.Skia 6.0 (SkiaSharp 4.151) and xunit.v3 4.x (Avalonia.Headless.XUnit wants < 4.0).
- YamlDotNet 16.3.0 → 18.1.2 (23 December 2026): GHSA-r5w3-c3gf-w53h, a YAML file with a self-aliasing sequence as a mapping key overflowed the stack in `YamlStream.Load` (the Viewers plugin's F3 on a .yaml would have taken the program down); the advisory, as NU1903 under warnings-as-errors, stopped `publish.ps1` at restore. Updated, not silenced; test `ViewersPluginTests.A_yaml_sequence_that_holds_itself_as_a_key_does_not_crash_the_program`.
- The path line disappearing (ItemsControl measurement), the Office palette that could not be re-added, shared appearance state breaking tests: [CLAUDE.md](../CLAUDE.md) "Known pitfalls".

## Verification status
- `dotnet test`: Core 195, App 114 tests pass; the build has no warnings.
- Remote tests pass against local FTP/SFTP servers with `tests/servers/run-integration-tests.ps1`.
- **Not testable on this machine:**
  - Real playback with VLC.
  - MSIX (no Windows SDK) and DMG (needs macOS).
  - Real Everything / locate / mdfind indexes.
  - Using the Windows network drive dialogs on a real network.
- The Windows distribution passed a smoke test: single window forwarding, `--find`, clean shutdown. No manual run on Linux and macOS (built and tested in the CI matrix).
