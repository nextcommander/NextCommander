# macOS .dmg mount and app install — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:executing-plans. Steps use checkbox (`- [ ]`) syntax.

**Goal:** Enter mounts a .dmg like Finder; nc_InstallApp installs the app on it into Applications.

**Architecture:** Platform `DiskImages` learns .dmg (license, password, Finder-visible attach); a new Platform
`MacAppInstaller` finds and copies apps (ditto); the App wires Enter, the command, menus and dialogs.

**Tech Stack:** C# .NET 10, hdiutil, ditto, Avalonia, xunit v3.

**Spec:** docs/superpowers/specs/2026-12-05-mac-dmg-mount-install-design.md

## Global Constraints
- macOS only for .dmg / install; Windows and Linux behave as before.
- New command = registration + menu XAML CommandParameter + MenuIcons + a key in en, tr, de, es, fr, zh.
- No commits unless the user asks ("commit sürecini ilerlet").

## Review Focus
- A .dmg already mounted: Enter goes to its volume, no second attach (MountedAtAsync first).
- An image with several apps or none: Install asks which (quick list) / says there is nothing to install.
- The same app already installed and running: replacing moves the old one to the trash; ditto errors are shown.
- /Applications not writable: ~/Applications is created and used.
- License refused / password cancelled: nothing mounted, no error message (cancelled quietly).

---

### Task 1: DiskImages mounts .dmg (license, password, Finder-visible)

**Files:** Modify `src/NextCommander.Platform/DiskImages.cs`; Test `tests/NextCommander.Core.Tests/DiskImagesTests.cs` (or the existing mount tests file).

**Interfaces — Produces:**
- `static bool IsAppleImage(string fileName)` (.dmg, .sparseimage); `CanMount` true for them on macOS.
- `static Func<string, IReadOnlyList<string>, string?, IReadOnlyDictionary<string,string>?, CancellationToken, Task<(int,string,string)>> RunWithInput` (stdin text, env).
- `sealed class MountQuestions { Func<string, Task<bool>>? AgreeToLicense; Func<Task<string?>>? AskPassword; }`
- `static Task<string> MountAsync(string image, MountQuestions? questions, CancellationToken ct)` (old overload calls it with null); throws `OperationCanceledException` when the license is refused or the password cancelled.

- [ ] Tests with a fake `Run` / `RunWithInput`: plain dmg → `hdiutil attach <image>` (no -nobrowse/-readonly) and the /Volumes folder returned; license true → the "N" run's text reaches `AgreeToLicense`, agreed → attach with input "Y"; refused → OperationCanceledException and no "Y" run; encrypted → `-stdinpass` with the password as input; .iso args unchanged.
- [ ] Run, see them fail; implement; run, pass.

### Task 2: MacAppInstaller

**Files:** Create `src/NextCommander.Platform/MacAppInstaller.cs`; Test `tests/NextCommander.Core.Tests/MacAppInstallerTests.cs`.

**Interfaces — Produces:**
- `static IReadOnlyList<string> FindInstallables(string folder)` — top-level *.app folders (not links) and *.pkg / *.mpkg files, by name.
- `static string TargetFolder(string? applications = null)` — /Applications when writable, else ~/Applications (created).
- `static Task InstallAppAsync(string app, string targetFolder, CancellationToken ct)` — `ditto <app> <target>/<name>`; error text in an IOException.

- [ ] Tests (macOS, skipped elsewhere): a folder with A.app, B.pkg, a link to /Applications, x.txt → [A.app, B.pkg]; install a fake bundle into a temp folder → the files and an xattr kept.
- [ ] Fail, implement, pass.

### Task 3: App wiring

**Files:** Modify `MainWindowViewModel.cs` (Enter: `OpenWithAssociationAsync` falls back to mounting a .dmg on macOS; `nc_InstallApp`; mount with questions), `MainWindow.axaml` (Files > Archive), `FilePanelView.axaml.cs` (menu items), `MenuIcons.cs`, the 6 language files. Test `tests/NextCommander.App.Tests/DmgInstallTests.cs` with fake `DiskImages.Run` and a temp target folder (`MainWindowViewModel.AppInstallTarget` hook).

- [ ] Tests: Enter on a.dmg → panel on the fake volume, cursor on Demo.app; nc_InstallApp there → Demo.app in the target, the "unmount" choice runs `hdiutil detach`; existing app + Replace → old one in the trash; .pkg → OpenWithDefaultApp called.
- [ ] Fail, implement, pass; full Core + App suites; docs (CLAUDE.md line, remaining-work: real license / encrypted dmg to try).
