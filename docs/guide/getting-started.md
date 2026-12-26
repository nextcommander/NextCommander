# Getting started

[Back to the README](../../README.md)

This guide explains the main window, how to move around, how to select files and how to do the everyday
file operations.

## The window

![The main window](../screenshots/main-light.png)

From top to bottom:

- **Menu bar:** Files, Edit, Mark, Commands, Net, Show, Configuration, Start, and Help on the right.
- **Button bar:** one-click buttons for common commands (the internal terminal, opened as a page with its tab; at the
  end, the connection manager and the settings). Right click it anywhere (on a button or the empty part) to add,
  change or remove buttons, or use *Configuration > Button bar...*. A second, vertical button bar sits between the two
  panels.
- **Page tabs:** while the options, the connection manager or the internal terminal are open next to the file panels, a tab strip
  shows the pages: the files tab (the folder of the active panel, with the icon of its place: a user folder such as
  Downloads with the system's icon, a drive, a server's product mark, an archive ...), **Options** and **Terminal**.
  A click switches; `nc_SwitchWorkspaceTab` goes to the next page. While another page than the files is shown, the
  menu items, buttons, drive bar, function keys, command line and shortcuts that work on the panels are turned off;
  Configuration, Start, Help, the terminal, the connection manager, system information and Exit still work.
- **Drive buttons:** one button per drive. At the right end there are shortcuts to your home folder,
  Documents and Downloads (Desktop can be turned on in *Configuration > Options > Layout*). When you plug in or
  remove a USB disk, a memory card or a phone, the drives update by themselves within a second or two;
  a panel showing a removed drive moves to the nearest folder that still exists (on Windows, your home folder).
- **Phones and cameras:** a phone connected over USB in "File transfer" mode (MTP) gets a drive button with a phone
  icon. Its first level is the phone's storages (internal storage, SD card); copy, move, new folder, rename and
  delete work as on a disk. Unlock the phone and allow file transfer when it asks ("Allow access to phone data?"):
  until then the phone shows no storage, and NextCommander opens it again a few times while you answer before it
  says so. On Linux the phone appears as the
  folder the desktop (GNOME) mounts for it; on other desktops (KDE ...) and on macOS NextCommander talks to it itself
  through libmtp (Linux: the package `libmtp`, installed with NextCommander's package; macOS: it comes inside the
  app). On macOS close Photos, Image Capture and Android File Transfer first: the first program
  that takes the phone keeps it.
- **Drive box:** the current drive with its label and free space, plus the `\` (root) and `..` (parent folder)
  buttons. Alt+F1 and Alt+F2 open the drive list of the left and right panel. The list shows each drive's label, or
  what it is ("Local Disk", "Removable Disk", "Network Drive" ...). Below the drives: `+` Computer, `\` Network and
  `×` the trash. The `+` entry lists the drives in the panel (Computer view): the drives in letter order, then external
  disks, then phones, then the trash.
- **Drive icons** are the system's own wherever drives appear (drive buttons, drive box, Computer view): Explorer's on
  Windows (Recycle Bin, This PC and Network too), the desktop's icon theme on Linux, Finder's on macOS. *Configuration >
  Options > Icons* can turn them off (built-in icons then).
- **Right click on a drive** (drive buttons, drive list, Computer view) opens the system's menu of that drive:
  on Windows Explorer's (open, eject, format, properties ...). Shift+right click, or other systems: a short menu of the
  application.
- **Trash / Recycle Bin:** the trash button at the end of the drive bar (it can be hidden in *Configuration > Options >
  Layout*), the `×` entry of the drive box and the end of the Computer view show the
  deleted files in the panel, under their original names with the deletion date. Copy them out (F5), move them
  somewhere (F6), put them back where they were (*Restore from the trash* in the right-click menu), delete them for
  good (F8) or empty the trash (the right-click menu, or the trash button's). On macOS items cannot be put back (Finder keeps their places to
  itself), and reading the Trash needs Full Disk Access.
- **Folder tabs:** each panel can have several tabs. The `+` button opens a new one. A tab at the root of a drive
  shows the system's icon of the drive (fixed, removable, network ...), a system folder (Documents, Downloads,
  Desktop ...) its own icon, any other folder the folder icon (*Configuration > Folder tabs > Show icons on tabs*).
- **Path line:** the current folder. Click a part of the path to go there, click the small arrow between
  parts to pick a subfolder, or click the empty area (or press Alt+D) to type a path.
- **The two panels:** the file lists. The active panel has a highlighted path line; Tab switches between the
  panels. Folders are shown as `[name]`, and `[..]` goes up one level. Drag the splitter between them to size them;
  its right click menu sets the left panel's share from 20 % to 80 % in steps of ten (side by side).
- **Status line:** under each panel, the size and count of the selected and all files.
- **Command line:** type a command and press Enter. It runs in the active panel's folder.
- **Function key bar:** F3 View, F4 Edit, F5 Copy, F6 Move, F7 New folder, F8 Delete, Alt+F4 Exit.
  You can click these buttons or press the keys.

Each of these parts can be turned on and off in *Configuration > Options > Layout*.

The Files menu gathers related commands in submenus (Archive, Associations, Print, Split / combine,
Encode / decode, Checksum):

![The Files menu](../screenshots/menu-files.png)

The Show menu holds the views, the tree, Quick View, panel arrangement, file filters, sorting and what is
shown:

![The Show menu](../screenshots/menu-show.png)

## The macOS look

On macOS the window looks and works like Finder (Configuration > Options > Layout > *Use the macOS look*, on by
default):

- **The sidebar** on the left (*Show > Sidebar*; drag its edge to make it wider): *Recent* (the files you opened
  lately) and *Shared* (files shared with you through iCloud) at the top, then **Favorites** (Applications, Desktop,
  Documents, Downloads, your home folder and the folders you starred with the ☆ of the path row), **Locations** (the
  disks with a used-space bar, an eject button for disks and disk images that can be taken away, Network, Trash),
  **Remotes** (your saved connections; an open one has an eject button that disconnects it) and **Tags** (a click shows
  only the files with that tag). Click a section's header to fold it.
- **The toolbar** in the title bar: back / forward, the active panel's folder (hover over its name to see its icon,
  right-click it for the folders above it), the view modes and Quick View, the function keys F3 … F8 with their key
  caps (hold Shift to see and run the Shift commands), Terminal and Hidden files, a filter box for the active panel,
  the assistant and ⋯ for the command palette.
- Finder's rows (Name, Date Modified, Size, Kind; today / yesterday for recent dates), its folder and app icons, the
  path bar under the list and the status line ("14 items", "3 of 14 selected").
- The menu is in the menu bar at the top of the screen; right-click menus are see-through like the system's.
- **Quick Look:** Cmd+Y (*Show > Quick Look*, or the file list's right click menu) opens macOS' own preview of the
  marked files or the file under the cursor, as in Finder; it follows the cursor, and the arrow keys move through the
  list. *Configuration > Options > Layout > Space opens Quick Look* gives Space that job, as in Finder.
- **Customizing:** *Configuration > Customize toolbar...* (or a right click on the toolbar) chooses the toolbar's items:
  drag them in, out or into another order, or choose one and use Add / Remove / Move; *Default set* brings the first
  bar back, and the toolbar can show icons with text or icons only. A right click on a sidebar row opens it in a new
  tab, removes it from the sidebar or opens the sidebar settings; drag your favorites into another order, or drop a
  folder between them to add it. Items dropped onto a place are copied into it (hold Shift to move them), onto the
  Trash moved there at once (Ctrl+Z puts them back), onto AirDrop sent with AirDrop.
- **Sharing:** *Files > Share* lists the system's services (AirDrop, Messages, Mail, Notes ...) for the selected
  files; *More...* opens the system's share menu. *Files > Send with AirDrop* sends them at once.
- **iCloud Drive** is in the sidebar's Locations as in Finder, with the apps' folders (Pages, Numbers, Shortcuts ...)
  at its top. Files kept only in iCloud have a small cloud on their icon; *Files > Download now* brings them to this
  Mac (a ring shows the download) and *Remove download* leaves them only in iCloud again.
- *Configuration > Options > Layout* turns the look off, or only the function keys in the toolbar. *macOS* and *macOS
  Dark* are the color themes made for it (Configuration > Color theme).

![The macOS look](../screenshots/main-macos.png)

![The macOS look in the dark theme](../screenshots/main-macos-dark.png)

## Moving around

- **Up / Down, Page Up / Page Down, Home / End** move the cursor.
- **Enter** opens the folder (or archive) under the cursor, or opens a file with its program.
- **Backspace** or **Ctrl+Page Up** goes to the parent folder; **Ctrl+Backspace** goes to the root. The buttons at
  the end of the path row do the same for their panel: the orange "\" goes to the root, the green ".." to the parent
  folder.
- The **star** at the end of the path row adds the panel's folder to your favorites (the hotlist), or takes it out. The
  **Locations** button (the pin) right after it lists your *Favorites*, the *Recent* folders of the panel and your
  *Frequent* folders: type to filter, ↑ / ↓ and Enter to open one, Tab for the next list, Esc to close. Its last line
  opens the hotlist editor, the folder history or the frequent folders window.
- The **status line** shows how full the panel's drive is (blue, orange from 80%, red from 90%) and its free space;
  click it to change the drive.
- **Tab** switches to the other panel.
- **Alt+Left / Alt+Right** go back and forward; **Alt+Down** shows the folder history, and
  **Alt+Shift+Down** your most frequently used folders.
- The **folder history** window groups the folders into *Pinned*, *Today*, *Yesterday* and *Earlier*, with when you
  were last there and how often. Search it, show one drive only, and per folder: pin it to the top (Ctrl+P), open it
  in the other panel (Shift+Enter) or a new tab (Ctrl+Enter), or remove it (Del). 1–9 open the first nine folders at
  once. Removing a folder or clearing the history can be undone; pinned folders stay.
- The **most frequently used folders** window ranks the folders by how often you go there (older visits count less),
  with a bar for each. Type a few letters to find one: the letters may be anywhere in the path, in order ("dl" finds
  Downloads), and a hit in the folder's own name comes first. Enter opens it, Shift+Enter in the other panel,
  Ctrl+Enter in a new tab; Del removes it from the list (Undo puts it back). When nothing matches, Enter goes to what
  you typed as a path.
- **Alt+F10** opens the **folder tree** window: filter the folders read so far, show or hide hidden folders, jump to
  Home, Desktop, Documents or Downloads, and see the chosen folder's path at the bottom. For a folder of this computer
  it shows every fixed drive (the folder's own one opened down to it); the right click menu makes, renames and deletes
  folders or opens one in the other panel or a new tab.
- **Ctrl+D** opens the **Hotlist**, your list of favorite folders. *Show > Navigation > Add this folder to the
  Hotlist...* adds the current folder.
- *Configuration > Edit Hotlist...* opens the **hotlist window**. On the left the entries as a tree: **Add ▾** adds
  a folder, a command, a submenu or a separator line; the arrows (Alt+↑ / Alt+↓) move an entry, ← takes it out of
  its submenu, the bin (Del) deletes it (with Undo); drag an entry to move it, onto the middle of a submenu to put it
  inside. The filter shows the matching entries with their submenus. On the right the chosen entry: its type, its
  name (an `&` before a letter makes it the menu key, e.g. `&Movie`; a second entry with the same name or key is
  marked), its folder (browse, or the current folder; environment variables such as `%USERPROFILE%` work) and
  optionally a folder for the other panel, opened at the same time; or a command with its parameters. Below, a
  preview of the menu the entry is in. Changes are made on a copy: **OK** saves them, **Cancel** drops them.
- **Ctrl+Left / Ctrl+Right** opens the folder under the cursor in the left or right panel.
- **Ctrl+U** swaps the two panels. *Commands > Target = Source* makes the other panel show the same folder.
- **Quick search:** hold Ctrl+Alt and type the first letters of a name to jump to it. Up / Down jump to the
  previous / next match. You can make letters alone start the search in
  *Configuration > Options > Operation > Quick search*.
- **Quick filter (Ctrl+S):** type to show only matching files; **Ctrl+Y** clears the filter.

### Tabs

- **Ctrl+T** opens a new tab, **Ctrl+W** closes it, **Ctrl+Shift+T** reopens the last closed tab.
- **Ctrl+Tab / Ctrl+Shift+Tab** switch tabs; **Ctrl+1 … Ctrl+9** jump to a tab.
- **Ctrl+Up** opens the folder under the cursor in a new tab.
- Drag a tab to move it. A middle click closes it.
- A tab whose folder cannot be reached any more (deleted, a drive removed, a server gone) closes when it is shown
  again; the last tab of a panel goes to the nearest folder that is still there.
- *Show > Tabs* has more: lock a tab (folder changes then open in a new tab), rename it, close duplicate tabs,
  and save or load a set of tabs.

### Views

- **Ctrl+F1** brief view (names in several columns), **Ctrl+F2** full view (with size, date and attributes),
  **Ctrl+Shift+F1** thumbnails (Ctrl+mouse wheel changes their size).
- **Ctrl+F8** shows a folder tree inside the panel.
- **Shift+F1** chooses a custom column set, for example with photo or music details.
  Column sets can also switch automatically by folder (*Show > Display > Custom view modes*).
- *Configuration > Edit column sets...* opens the **column sets** window: the sets on the left (New set, Duplicate,
  Delete), the chosen set on the right with its name; its columns (header, field, width with a slider, order with
  the arrows; add a field from the list); whether the size, date and attribute columns stay; a preview drawn to
  scale; the folders that switch to it (path masks such as `*Pictures*`, added with Enter or `;`); the list
  background, tab color and icon; and the commands run on entering and leaving. Changes are made on a copy:
  **Apply** shows them in the panels, **OK** applies and closes, **Cancel** drops them.
- **Ctrl+F3 … Ctrl+F6** sort by name, extension, time and size. Click a column header to sort by it.
- **Right-click a column header** in the full view to show more columns in this folder: **Created**, **Modified**,
  **Kind** (documents, images ...), **Version** (of programs: the version resource on Windows, an app's version on
  macOS), **Comment** and **Tags**. The same menu groups the list by the column under the pointer.
- **Show > Group by** shows the files in groups by any column the panel shows: by **kind** (documents, images,
  archives ...), by **date** (today, yesterday, earlier this week ... older years; also for Created and Modified), by
  the **first letter** of the name, by **size** (empty, tiny, small, medium, large, huge), by extension, by tags (the
  same tags together), or by the value of any other column; folders come first. Values read from the files (line
  counts, photo details ...) are grouped once they are read. A
  group's header is drawn like Explorer's (a chevron, the title with the number of its files, a thin line): click the
  chevron, or press Left / Right or Enter on the header, to fold the group away and open it again; a click on the
  rest of the header selects all the files of the group (Ctrl+click adds or removes the group, Shift+click marks a
  range), Insert / Space on it marks all its files. *No groups* turns it off.
- **Each folder remembers its view**: the sorting, the view mode, the grouping, the extra columns and the column widths
  you drag in the full view are kept for the folder and come back when you open it again; a folder you have not changed shows the
  defaults. *Show > Forget this folder's view* returns the current folder to the defaults;
  *Configuration > Options > Operation > Navigation* shows how many folders have their own view, forgets them all, or
  turns the feature off (the view then belongs to the tab, as before).
- **Ctrl+H** shows or hides hidden and system files.

![Tree panel and thumbnail view](../screenshots/tree-and-thumbnails.png)

A custom column set with line count and encoding columns in the left panel:

![Custom columns](../screenshots/custom-columns.png)

Documents grouped by kind:

![Grouped by kind](../screenshots/group-by.png)

### Recent files

*Files > Recent files* lists the files you opened last (with Enter, a double click or *Open with*); a click opens one
again. *Show in the panel* lists them in the panel as a file list, where they can be copied, packed or deleted like
any other files; *Clear* empties the list. Configuration > Options > History sets how many are kept (0: none).

### Quick open

*Commands > Quick open...* (Ctrl+Shift+O) finds a file or folder by a few letters of its name: the recent files,
frequent folders, the hotlist and the active folder come first, then the [file index](tools.md#file-index) (or the
system's index). The letters need not be next to each other (`qrep` finds `quarterly-report.pdf`), and `docs/rep`
looks for `rep` in folders matching `docs`. Enter opens a file as Enter does in a panel and goes into a folder.
On the command line, `z words` jumps to the most used folder matching the words.

### Panel layouts

*Show > Panels > Layouts* switches between ways of showing the panels: two panels side by side (Ctrl+Alt+1), one panel
(Ctrl+Alt+2), one above the other (Ctrl+Alt+3), four panels (each side split, Ctrl+Alt+4), a panel with Quick View
(Ctrl+Alt+5) and a panel with the folder tree (Ctrl+Alt+6). *Save the layout...* keeps the current one under a name of
your own (it gets a free Ctrl+Alt+7 … 9); *Configuration > Options > Layout* edits and deletes your layouts. A layout
holds no folders: a workspace (*Show > Workspaces*) keeps those. Where a side is split, the split's share is kept.

### Folder notes

A folder's `README.md`, `README`, `readme.txt` or `notes.md` can be shown under its file list (*Show > Folder notes*;
*Configuration > Options > Display*). Markdown notes are drawn with their headings, lists, links and pictures; links to
web pages open in the browser, to folders in the panel, to files in the Lister. Drag the note's top edge to make it
taller, click its arrow to fold it, *Edit* opens it in the editor. *Show > New folder note* makes a `notes.md` in the
current folder and opens it.

## Selecting files

Most operations work on the selected (marked) files, or on the file under the cursor when nothing is selected.

- **Insert** or **Space** marks the file under the cursor and moves down. Space on a folder also calculates its
  size.
- **Shift+Up / Shift+Down** mark while moving.
- **Ctrl+A** (or **Ctrl+Num +**) selects all; **Ctrl+Num -** unselects all.
- **Num +** selects a group by a pattern such as `*.jpg`, **Num -** unselects a group, **Num \*** inverts the
  selection.
- **Alt+Num +** selects all files with the same extension as the file under the cursor.
- **Num /** restores the previous selection.
- With the mouse: Ctrl+click and Shift+click, or drag in an empty area to draw a selection frame.
- By default the **right mouse button marks** files (as in classic two-panel file managers); hold it for a moment to open the
  context menu. This can be turned off in *Configuration > Options > Operation*.

The Mark menu also saves and loads selections, copies file names to the clipboard, and compares the two
panels (*Compare folders*, Shift+F2), which marks the files missing or newer on the other side.

## Basic operations

| Key | What it does |
|---|---|
| F3 | View the file in Lister |
| F4 | Edit the file; Shift+F4 creates a new file |
| F5 | Copy to the other panel |
| F6 | Move to the other panel (or rename) |
| Shift+F6 | Rename in place: the name is edited in the list; Enter renames, Esc gives up, ↑ / ↓ rename and go on to the previous / next file. Clicking once more on the name of the file under the cursor does the same (a moment after the click, so a double click still opens) |
| F7 | New folder (`a/b/c` creates nested folders); Shift+F7 creates it in the other panel |
| F8 or Delete | Delete (to the recycle bin / trash) |
| Shift+Delete | Delete permanently |
| Alt+F4 | Exit |

When you copy or move, a dialog shows the target. You can change the target
folder, or type a new name or a pattern like `*.bak` to rename while copying.

- **Target:** the drop-down lists your kept targets, the other panel and recent targets. **+ F7** (or F7) opens a
  menu: *Add current dir (Position=0)* keeps the target at the top of the list (*Remove current dir* takes it out
  again), and *Directory hotlist* (also Ctrl+D) takes a folder of the hotlist as the target. **Tree** (F10)
  chooses a folder of the target panel from a tree.
- **Only files of this type:** a file filter (`*.jpg *.png`, `| thumbs\` to leave out); the drop-down lists the
  filters used before. **+ F8** (or F8) opens *Find files* over the dialog, searching in the selected folders (or the
  source folder): search by any criteria, then click **Copy the results**. The files found are then copied instead of
  the selection, keeping their folders below the source folder; the filter box shows how many there are. Typing a
  filter again goes back to the selection. The same line shows the size and the number of files and folders
  (folders are counted in the background).
- **Copy NTFS permissions** (Windows) and **Verify** (compare the copy with the original).
- **OK** copies at once, **F2 Queue** adds the files to the queue. A right click on OK or F2 Queue moves instead of
  copying (and copies in the Move dialog).
- **Options >>** opens the advanced options: what to do when a target file exists (ask, overwrite all, skip all,
  overwrite older, rename the copy or the target, copy only larger or only smaller files, rename older targets) (the disk button keeps the
  answer as the default, the pin opens the dialog always with these options), skipping files that cannot be read,
  overwriting read only / hidden / system files without asking, and copying into every folder marked in the
  target panel.

Long jobs show a **progress window**: the state and the percent, where from and to; all files with how many are
done, running, waiting, skipped and failed; the current file; the speed with its recent curve, the time left, the
elapsed time and the files; and the list of files with their state (a failed file with its error; the list folds
away). **Pause** / **Resume** (Space), **Skip file** (the partly copied file is deleted and the job goes on), **Stop
after this file**, **Background** (a small window with a ring; ⤢ shows the details again) and **Cancel** (Esc; asked
first, the partly copied file is deleted). The speed limit can be changed while it runs. With **Close when done** off
the window stays at the end with the summary and **Open destination**.

When a file **cannot be done** (copy, move, delete ...) the job pauses and a question opens over the progress window.
It says where the job is (file 6 of 14), what happened in plain words and what can be done:
- **The file is in use:** the program that has it open is named (Windows); the program's own log of today is
  recognized (skip it). **Retry** after closing that program.
- **You don't have permission:** **Retry as administrator** does it with administrator rights when the job ends
  (the next denied files join without asking); *Properties* opens the file's properties.
- **Not enough space** on the target drive, **the network connection was lost** (it retries by itself after a
  countdown; *Stop retrying*), **the file is not there** (it was moved or deleted meanwhile).

The file with its folder, size and date, and the **technical details** (the operation, the error number and message,
the time; *Copy details*) are shown too. **Skip**, **Retry** (Alt+R), **Stop the operation** (Esc); with **Do the same
for the next errors like this**, Skip skips the later errors of the same kind without asking.

The **queue** window (F2 Queue, *Add to queue* in the Copy and Pack dialogs) runs its jobs in the background, in
their order:

- At the top its state (running, paused, finished) with **Pause all** / **Resume all** (Space), and the progress of
  all the jobs still to do with the speed and the time left.
- **Run 1 / 2 / 3 at a time**: how many jobs run at the same time; **Speed limit** for the whole queue (the running
  jobs share it); **Add the selection** queues the files selected in the active panel (copied to the other panel).
- **Up next**: a card per job (what it does and to how much, from where to where, the number of items and the size),
  the running ones with their progress, the current file, the speed and the time left. Drag a waiting job by its grip
  (or Alt+↑ / ↓ on the selected one) to change the order; each card has its own buttons: pause / resume, **Run next**,
  cancel or remove (Delete).
- **Finished**: done, failed (with the error) or cancelled jobs with the time they ended; **Open destination** shows
  the folder in the active panel; **Clear finished** empties the list.
- At the bottom a count per state and **When done**: do nothing, or close the window.

*Commands > Background transfer manager...* lists every running job.

Jobs not finished when NextCommander closes (or stops without closing) are offered again at the next start: copies
and moves, packing, deleting, checksums, splitting, PDF and picture jobs, encryption and the others. A copy goes on
where it stopped, also on SFTP, FTP and SMB servers; a file already copied whole is not copied again. Passwords are
never kept: a protected archive, PDF or encryption asks for its password again, and deleting for good asks once before
it is queued again.

### The Edit menu

The Edit menu collects the everyday file commands in one place, with their keys: View, Edit, New file,
Open with..., Open as archive, Copy, Move / rename, Rename in place, New folder, New folder in target panel,
Delete, Delete permanently, Copy to clipboard, Cut to clipboard, Paste from clipboard and
Show list file in panel....

### Clipboard

Ctrl+C, Ctrl+X and Ctrl+V copy, cut and paste files, and work together with your system's file manager.
If the clipboard holds a web address, Ctrl+V offers to download it.

*Edit > Clipboard history* (Ctrl+Shift+V) lists what was copied, the latest first: files copied or cut, and text.
Choosing files pastes them into the active panel; choosing a text puts it on the clipboard again. What other programs
copy is kept too while NextCommander runs, except copies a password manager marks as hidden
(*Configuration > Options > History*: the number of entries, and a switch for other programs' copies).

## Right click

- **On Windows**, the context menu of local files is Windows Explorer's own menu, with "Open with",
  "Send to", sharing and the entries of your installed programs. **Shift+right click** opens NextCommander's own
  menu instead. You can turn the Explorer menu off in *Configuration > Options > Operation*
  ("Show the system's context menu").
- **On Linux and macOS**, and for files in archives or on servers, NextCommander's own menu opens.

Remember that with the default settings a short right click marks the file; hold the button to open the menu.
On macOS a right click with the mouse (two fingers, or Ctrl+click) always opens the menu, and Cmd+click marks.

## Drag and drop

- Drag files to the other panel to copy them; hold **Shift** to move them instead.
- Drop on a folder to copy into it, or on a part of the path line to copy into that folder.
- Drag files to and from other programs and your system's file manager. On Linux in a Wayland session (Ubuntu's
  default) the program uses the native Wayland backend, which dragging files out to other programs needs; it is the
  setting *Configuration > Options > Operation > Use the native Wayland backend* (applied after a restart).
- Drop a file on the F8 Delete button to delete it.
- Drop a program on the button bar to make a button for it.

## The command line

Anything you type while a panel has the focus goes to the command line. Press Enter to run it in the current
folder; Shift+Enter runs it in a terminal window that stays open.

- `cd path` changes the folder; `md name` creates a folder.
- Tab completes file and folder names.
- Ctrl+Enter adds the name under the cursor to the command line, Ctrl+Shift+Enter adds the full path.
- The arrow at the end of the line (or Alt+F8) lists your last commands.
- While the AI features are on (Configuration > Operation > AI), `? what you want` + Enter (or *Commands > Suggest a
  command (AI)...*) asks for a command: your description, the shell, the system and NextCommander's own commands are
  sent (shown first; no folder or file names). The suggestion, a shell command or a chain such as
  `nc_SelectAll, nc_Copy`, opens in a window to check and edit, then goes on the command line; it runs only when you
  press Enter.
- The terminal button at the end opens the [built-in terminal](tools.md#built-in-terminal) below the panels (Ctrl+`
  opens it as a page with its tab).

## The assistant (AI)

While the AI features are on (Configuration > Operation > AI), the assistant does what you ask in your own words, in
any language: "select installers older than a year", "move the selected files to the other panel", "zip these as
backup.zip", "what are the biggest files here?", "rename: replace spaces with dashes", "go to the Downloads folder".

The AI features can use Claude, OpenAI, Google Gemini, DeepSeek, Mistral, Groq, xAI (Grok), OpenRouter, a model on
this computer through Ollama, or any other OpenAI-compatible server (Configuration > Operation > AI > *Service*). Each
service keeps its own API key in the password store (*Get a key...* opens the page where it is made); *Get the
models* lists the service's models, or type a model's name.

Before every request, the text that leaves the computer (for speech, the recording's length) is shown, to send or to
cancel. *Show what is sent before every request* (Configuration > Operation > AI) turns that window off: requests are
then sent at once.

- Its panel at the right opens with the **toolbar's assistant button**, **Ctrl+Shift+I** (*Commands > Assistant (AI)*)
  or **Ctrl+K** (which puts the cursor in its box). Requests are typed in the box at the bottom of the panel (the
  command line stays a command line): Enter sends, Shift+Enter starts a new line, ↑ in an empty box brings the last
  request back. Drag the line above the box to make it higher or lower. The line over the box shows the folder and how
  many files are selected.
- **The microphone** beside the box (Ctrl+Space; shown when the chosen service writes speech down: OpenAI, Gemini,
  Groq, Mistral or an OpenAI-compatible server) records what you say; a second click or Enter stops, Esc throws it away.
  The recording goes to the service (asked first, with its length) and the words are added to the box; you send them
  with Enter. Recording needs a microphone; on Linux pw-record, parecord or arecord, on macOS sox or ffmpeg. The
  service's speech model can be changed in Configuration > Operation > AI (*Speech model*).
- **History** (the clock in the panel's header) lists the kept conversations, the newest first; a click reads one back,
  *Delete* removes it, *Clear the history* removes all. They are kept only on this computer.
- Only the two panels' folders and the active folder's names, sizes and dates are sent (shown first, to send or to
  cancel) — never contents. The program then finds the files itself.
- A change (new folder, delete to the Recycle Bin, move, copy, zip, rename) is shown in a card first: what is
  understood (each condition can be taken away with its ×), the files (a rename shows old and new names), notes such
  as files that would be replaced, and the files are marked in the panel. **Enter** (or the card's button) runs it,
  **Esc** cancels it, *Change request* puts the request back to edit. A card's **Undo** reverts the change.
- Selecting, the biggest files, older versions of the same program, comparing the two panels, sorting, the view and
  free space need no confirmation; their cards offer what can be done next (Copy..., Move..., Zip..., Delete...).
- Configuration > Operation > AI, under *Offer the AI features* (off: these are disabled too): *Offer the assistant*,
  ask before every change (default) or only before deleting, moving and replacing, mark the files in the panels before
  a change runs, keep the conversation history.

## Opening files from outside

You can start NextCommander with a folder or a file: `NextCommander C:\Projects` or
`NextCommander report.txt`. If NextCommander is already running, the folder opens in a new tab of the running
window, and a file opens in its folder with the cursor on it. `NextCommander --lister file` opens only the viewer
and `NextCommander --edit file` only the editor.

## Installing apps and packages

- **macOS:** Enter (or a double click) on a `.dmg` attaches it like Finder does and, when it holds an app or an
  installer package, opens the **install window**: the app's own icon, an arrow and the Applications folder. Click
  *Install* or drag the app onto the folder; an app already there can be replaced. Afterwards *Open* starts it and
  *Show in folder* shows it; the switches eject the image and move the `.dmg` to the trash when the window closes. A
  `.pkg` goes to the system's Installer. *Install...* (bold, first in the right-click menu of a `.dmg` / `.pkg`) does
  the same.
- **Linux:** Enter on a `.deb` or `.rpm` opens a window with the package's name, version, description and the version
  installed now. *Install* (or *Update* / *Reinstall*) installs it through apt, dnf, zypper or yum (else dpkg / rpm),
  after the system's password prompt; the output is shown as it comes. A switch moves the package to the trash
  afterwards. Ctrl+PgDn still opens the package to look at its files.

![Installing an app from a disk image](../screenshots/install-app.png)

## Administrator rights

Some files and folders can only be changed with administrator (root) rights, for example program folders or
files of another user. When copying, moving, deleting, renaming or creating a folder fails because access was
denied, NextCommander asks whether to try again with administrator rights. If you agree, your system shows its
own permission dialog:

- **Windows:** the User Account Control (UAC) prompt.
- **Linux:** the desktop's password prompt (polkit).
- **macOS:** the system's authorization dialog.

Only that one operation runs with the higher rights; NextCommander itself keeps running as you.

On a button bar button, a `*` in front of a program name runs that program as administrator.

## Accessibility

- **Screen readers** (Narrator, NVDA, VoiceOver, Orca): the file lists say the file under the cursor (its name,
  folder or file, size, date and whether it is marked) as the cursor moves, also in the brief view and the
  thumbnails; buttons that show only an icon are read out by their tool tip.
- **High contrast:** Configuration > Color theme > *High Contrast* (black on white) or *High Contrast Dark* (white on
  black): every text at least 7:1 against its background, solid lines and a solid cursor bar. With the default
  *Follow the system* they are chosen by themselves while the system asks for more contrast (Windows' contrast
  themes, macOS' *Increase contrast*). The *Monochrome* icon pack draws every icon in the theme's icon color.
- **Keyboard:** F10 (or Alt) opens the main menu with the arrow keys; every command can be found by its name in the
  command palette (Ctrl+Shift+P) and given a key of your own in Configuration > Commands and shortcuts.

## After a crash

NextCommander keeps a note of its tabs and its unfinished jobs while it runs. If it ends without closing (a crash, a
power cut), the next start offers to **restore the session**: the tabs come back and the copies, moves and other jobs
that had not finished are queued again (files that are gone are left out; a copy goes on where it stopped when the
part already copied is the same). Unfinished transfers of a normal exit are offered too, with *Continue* and
*Discard*. Jobs that need a password (packing with a password, encryption) ask for it again; deleting for good is
confirmed once more.

## Next steps

- *Help > Welcome tour* shows the main keys and features again, page by page (it opens by itself at
  the first start).

![The welcome tour](../screenshots/welcome-tour.png)

- [Keyboard shortcuts](keyboard-shortcuts.md)
- [Tools](tools.md)
- [Configuration](configuration.md)
