# macOS: mount .dmg like Finder, install the app on it

User's request, 5 December 2026: "dmg dosyalarını finder gibi mount etme ve uygulama yükleme özelliği sağla".

## Why
On a Mac, apps come as .dmg images. Today Enter only browses a .dmg read-only (DiskImage plugin) and nc_MountImage
refuses it (only .iso), so installing an app means leaving for Finder.

## Approaches
- **(a) Enter mounts a .dmg, like Finder** — chosen by the user. Browsing without mounting stays on Ctrl+PgDn.
- (b) Enter keeps browsing; mounting only through the command. Not chosen.

## Design
- **Mount (Platform/DiskImages):** .dmg (and .sparseimage) are mountable on macOS. `hdiutil attach` without
  `-nobrowse` / `-readonly` for these (the volume shows in Finder's sidebar, as Finder does); .iso keeps its arguments.
  - License agreement (`hdiutil imageinfo`: "Software License Agreement: true"): the license text (a run answered
    "N", `PAGER=cat`) is shown, Agree / Disagree; agreed → attach answered "Y".
  - Encrypted (`hdiutil isencrypted`): a password is asked, attach with `-stdinpass`.
- **Enter on a .dmg (macOS):** mounts it and opens its volume (an association of the user still wins); the cursor on
  the app when there is one.
- **Install (nc_InstallApp, "Install application"):** the cursor on a .app / .pkg, on a .dmg (mounted first), or the
  panel on a mounted image with one app / pkg.
  - .app → `ditto` into /Applications (~/Applications when /Applications is not writable). The same app there → ask
    Replace (the old one goes to the trash) / Cancel. The quarantine mark is kept (Gatekeeper checks it at first start).
  - .pkg → Apple's Installer (`open`).
  - After an app from an image: Unmount and move the image to the trash / Unmount / Keep. The panel shows the
    installed app in its folder.
  - Menus: Files > Archive after Unmount, the file list menu (macOS only, with the image items).
- **Not here:** images on remote places (local files only), elevation for /Applications (the fallback folder),
  `diskutil image` (hdiutil still works on macOS 27, with a deprecation warning).

## Left to the builder
Names, messages, tests with a fake `DiskImages.Run`, and a real .dmg made with `hdiutil create` on macOS.
