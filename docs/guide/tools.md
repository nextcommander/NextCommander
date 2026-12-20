# Tools

[Back to the README](../../README.md)

- [Lister (F3)](#lister-f3)
- [Quick View (Ctrl+Q)](#quick-view-ctrlq)
- [Command palette (Ctrl+Shift+P)](#command-palette-ctrlshiftp)
- [Undo (Ctrl+Z)](#undo-ctrlz)
- [Editor (F4)](#editor-f4)
- [Find files (Alt+F7)](#find-files-altf7)
- [Multi-Rename Tool (Ctrl+M)](#multi-rename-tool-ctrlm)
- [Picture tool](#picture-tool)
- [Map of photos](#map-of-photos)
- [Synchronize directories](#synchronize-directories)
- [Compare by content](#compare-by-content)
- [Duplicate files](#duplicate-files)
- [Folder sizes](#folder-sizes)
- [Disk cleanup](#disk-cleanup)
- [Checksums](#checksums)
- [Split and combine](#split-and-combine)
- [More file tools](#more-file-tools)
- [Selection pools](#selection-pools)
- [Built-in terminal](#built-in-terminal)
- [File index](#file-index)
- [PDF tools](#pdf-tools)
- [Gallery (F11)](#gallery-f11)
- [Music tags](#music-tags)
- [Backup jobs](#backup-jobs)
- [Previous versions](#previous-versions)
- [Remove personal data](#remove-personal-data)
- [Encryption and vaults](#encryption-and-vaults)
- [Text in pictures](#text-in-pictures)
- [Compare archives](#compare-archives)
- [Extra programs](#extra-programs)

## Lister (F3)

Lister shows a file without changing it (only its hex editor, Ctrl+E, changes bytes). The number keys switch between
its views:

| Key | View |
|---|---|
| 1 | Text, with syntax colors for source code and clickable links |
| 2 | Binary (fixed width) |
| 3 | Hex |
| 4 | Image: fit to the window or zoom, rotate with L / R, camera RAW previews |
| 5 | Preview of documents: PDF pages, Word / Excel / PowerPoint and OpenDocument files, HTML, Markdown, RTF |
| 6 | A view added by a plugin (e.g. a photo's metadata: camera, date taken, GPS location with a map link, IPTC / XMP description, every tag) |
| 7 | Audio and video |

![Lister showing source code](../screenshots/lister.png)

- **Encoding:** detected automatically. A / S / U / 8 show the text as ANSI, DOS, UTF-16 or UTF-8; the right-click
  menu lists every code page.
- **Big files** open at once: only the visible part is read.
- **Find:** F7 opens the search bar (case, whole word, regular expression, hex); F3 / Shift+F3 find the next and
  previous match.
- **N / P** go to the next / previous file of the panel (only the selected files, if there are any).
- **W** turns word wrap on and off; Ctrl+mouse wheel changes the font size.
- **F4** edits the file, **F2** reloads it. Lister also reloads by itself when the file changes.
- **Hex editor:** Ctrl+E (or *Edit bytes* in the right-click menu) turns the hex view into an editor. Type hex digits
  in the hex column (two make a byte) or characters in the text column (Tab switches between them); the arrow keys,
  Page Up / Page Down and Home / End move the cursor. Changed bytes are marked in red and written only with
  **Ctrl+S**; Ctrl+Z / Ctrl+Y undo and redo. Typing overwrites bytes; **Insert** switches to insert mode, where typed
  bytes go in before the cursor (and after the last byte at the end of the file; an empty file starts in it).
  **Delete** takes out the byte at the cursor, **Backspace** in insert mode the one before it. Shift with the cursor
  keys (or dragging) selects bytes: Delete removes them, typing or **Ctrl+V** replaces them, and *Fill the
  selection...* in the right-click menu repeats a byte or a pattern (`00`, `DE AD BE EF`) over them. Ctrl+V pastes
  hex digits as bytes in the hex column, other text in the file's encoding. **Ctrl+G** goes to an offset (`0x1F0`,
  `1F0h`, `496`, `+16` from the cursor), also in the hex view without the editor. A file of any size can be edited,
  since only the changes are kept: while its size and order stay, only the changed bytes are written; otherwise the
  file is written again whole (a file on a server or in the cloud always is). The status line shows the mode and how
  much longer or shorter the file is. Leaving the file with changes (closing, N / P, another view) asks whether to
  save them. Not in the Quick View panel.
- **AI** (right-click menu, while the AI features are on, Configuration > Operation > AI): *Summarize*, *Translate*
  (into the program's language) and *Ask about this file...* send the file's name and its text (of a PDF or an Office
  document its text, not its bytes; at most 60,000 characters, 20,000 for a translation); for a picture *Describe the
  picture* sends it (at most 1568 pixels on its longer side) and gives what it shows and the text in it, and *Ask about
  this file...* asks about it. What goes is shown first, to send or to cancel; the answer opens in a window to copy.
- **Previews** of HTML and Markdown do not load pictures from the internet; links open in your browser.
- **Documents** open in the preview (also in the Quick View panel, Ctrl+Q):
  - **PDF:** the pages one below the other; only the pages near the view are drawn, so big PDFs open at once.
    Ctrl+mouse wheel (or Ctrl + / Ctrl -) zooms, Ctrl+0 fits the width again; the status line shows the page.
    **F7** finds text in the pages (F3 / Shift+F3 the next / previous match, which is marked and scrolled to);
    drag with the mouse to select text, also across pages (dragging past the top or bottom scrolls; Shift+click
    extends the selection), Ctrl+A selects the page's text, Ctrl+C copies it (each page's part on a line of its own).
    A protected PDF asks for its password (again when it is wrong).
  - **Word, Excel, PowerPoint** (docx, xlsx, pptx and their macro / template kinds) and **OpenDocument** (odt, ods,
    odp) are read without Office: text with headings, emphasis, lists, tables and pictures; every visible sheet of a
    workbook as a table with column letters and row numbers (dates as dates); the slides with their titles and texts.
    It is a preview of the content, not of the layout; long documents are cut (the end shows "(…)").
  - **Old Office files** (doc, xls, ppt of Office 97-2003): with LibreOffice installed they are converted to PDF
    (the real layout); without it their text is read directly: the document's paragraphs with its headings, tables
    and the bold / italic / underlined / struck-through words, the visible sheets of a workbook (texts, numbers,
    dates, formula results; bold cells), the slides' titles and texts.
  - **Other documents** (Visio, Publisher, WordPerfect, Keynote ...) are converted to PDF by **LibreOffice** when it
    is installed (once: the PDF is kept in the temporary folder); otherwise they show as binary.
  - *Configuration > Edit and view > Open PDF, Office, HTML, Markdown and RTF files with preview* off opens them as
    text / hex; key 5 still shows the preview.
- **Audio and video** play with the VLC player installed on your computer (not included). Play and pause, jump
  10 or 60 seconds, change speed and volume, choose chapters, and continue where you left off.

![Markdown preview](../screenshots/markdown-preview.png)

![Lister in the Dark theme](../screenshots/lister-dark.png)

The hex editor, with the typed bytes marked:

![Hex editor](../screenshots/hex-editor.png)

## Quick View (Ctrl+Q)

Quick View shows the file under the cursor in place of the other panel, and follows the cursor as you move.
Tab moves into the view and back.

The ⇄ button in its title moves it: in place of the other panel, below the file list or right of it. Below or right of
the file list both panels stay; the Quick View is in the active panel and goes with it when you switch panels, and the
line between the list and the view can be dragged. The place is kept (*Configuration > Options > Edit/View > Lister*).

![Quick View](../screenshots/quick-view.png)

![Quick View right of the file list](../screenshots/quick-view-right.png)

## Command palette (Ctrl+Shift+P)

Ctrl+Shift+P (Commands > Command palette...) dims the window and opens a box at its top. Type a few words: it finds
every command (with its menu and shortcut), your macros (with their steps), the Hotlist and the most used folders, and
the saved connections. Each word has to match the title, the name, the menu or the type; the start of a word counts
most, then a part of it, then its letters in order (`nmk` finds *nc_MkDir*); a shortcut typed whole (`f5`,
`ctrl+p`) finds its command. Case and accents do not matter; the letters found are highlighted.

- **Groups:** with nothing typed, what you used last, then a few commands, folders and connections; with words, the
  best match first, then the best of each kind ("Show all" lists every one).
- **Scopes:** All, Commands, Folders, Connections; Tab goes round them, or start with `>` (commands), `/` (folders) or
  `@` (connections).
- **A path** (`D:\Projects`, `\\nas\share`, `~/docs`) offers *Go to* and the folders under it; **an address**
  (`sftp://host`) offers *Connect* (not saved) or *Save as a new connection*; anything else can be searched as a file
  name (*Find files named ...*).
- **Keys:** ↑ / ↓ choose, Enter runs; for a folder Ctrl+Enter opens it in a new tab and Shift+Enter in the other panel;
  for a connection Ctrl+E edits it; for a command Ctrl+C copies its name and Ctrl+K opens *Commands and shortcuts* at it
  to change its key. Esc clears the text, then closes; a click on the dimmed window closes too.

![Command palette](../screenshots/command-palette.png)

## Undo (Ctrl+Z)

Ctrl+Z (Edit > Undo) undoes the last file operation; pressed again it undoes the one before (up to 30). Before it does
anything it says what will be done (which copies are removed, what goes back where, which names come back, files
that cannot be brought back) and asks:

- **Copy**: the copies are removed (into the recycle bin for local files), then the folders the copy made. A file the
  copy overwrote cannot be brought back; its copy is kept and you are told.
- **Move**: everything goes back where it was (renamed back where it can be, else copied back).
- **Rename** and the **Multi-Rename Tool**: the old names come back.
- **Picture tool**: the pictures it made are removed (into the recycle bin for local files); originals it replaced
  come back from the recycle bin.
- **New folder**: the folders are removed while they are still empty.
- **Delete into the recycle bin**: the files come back from it (Windows and Linux; on macOS use the Trash).

Deleting for good, copying through Windows Explorer and operations done again with administrator rights cannot be
undone. While a text box has the focus (command line, quick filter), Ctrl+Z undoes typing as usual. Editing a comment
moved from Ctrl+Z to Ctrl+Alt+Z, copying the folder path from Ctrl+Shift+P to Ctrl+Alt+P.

*Edit > Undo history...* lists every step that can be undone, the newest first, with its time and files. Choosing an
older step and *Undo to here* (Enter) undoes it and every step after it, the newest first; it stops at a step that
cannot be undone, and *Stop* in the strip above the command line stops between steps.

## Editor (F4)

F4 opens the built-in text editor; Shift+F4 creates a new file.

![The editor](../screenshots/editor.png)

- It keeps the file's encoding and line endings; you can change both from its menu or by clicking them in the
  status bar.
- Ctrl+S saves, Ctrl+Shift+S saves under another name or path (servers and archives too), Ctrl+F finds, Ctrl+H
  replaces, Ctrl+G goes to a line. A toolbar under the menu holds the most used commands.
- **Lines:** Ctrl+D duplicates the line (or the selected lines), Ctrl+Shift+K deletes it, Alt+↑ / Alt+↓ move it,
  Ctrl+/ comments it out or back in the way the file's language writes comments, F5 inserts the date and time.
- **Edit > Text:** upper / lower / title case, sort (numbers in their order: "file2" before "file10"), remove
  duplicate lines, reverse, trim trailing spaces, join lines, tabs to spaces and back. They work on the selected
  lines, or on the whole text when nothing is selected; Ctrl+Z undoes each in one step.
- **View:** word wrap, line numbers, spaces and line ends shown as marks, folding of `{ }` blocks and XML elements,
  marks of the lines changed since the last save (green: added, orange: changed, red: deleted above), the
  language of the syntax colors (also by clicking it in the status bar), a column ruler. Ctrl+wheel changes the
  font size. These choices are kept for the next files; their defaults, the tab size and indenting with spaces are
  on the *Edit and view* page of the Configuration window. The bracket next to the cursor and its partner are
  marked.
- **Tools:** format or compact JSON, format XML, Base64 and URL encode / decode (on the selection, else the whole
  text; text that does not parse is left as it is), the next / previous change (Alt+F5 / Shift+Alt+F5), statistics
  (lines, words, characters, bytes). *Files > Compare with saved* shows your changes in the compare window.
- **Read only:** a read-only file (or one in a place that cannot be written) opens read only; Save then offers
  Save as. *Files > Read only* also locks a file you only want to look at.
- Larger files than the limit in the Configuration window (50 MB) are asked about first; they can open in the
  Lister instead. A backup of the previous version (`name.bak`) can be kept at every save.
- **AI** (when the AI features are on): explain the selection, rewrite it by an instruction, fix its mistakes or
  translate it. The proposal is shown beside the current text and replaces it only when you choose *Replace*.
- *View > Font...* picks the editor's font and size (fixed-width fonts first, with a preview); it is kept for the
  next files. The same setting is *Font > Editor font* in the Configuration window; left empty, the editor uses the
  Lister's font.
- It asks before closing with unsaved changes, and warns when another program changed the file.
- It warns and does not save if a character cannot be stored in the file's encoding.
- You can use another editor instead: set it on the *Operation > Edit and view* page of the
  [Configuration window](configuration.md), also per file type (for example a word processor for `*.docx`).
  Binary files open with your external editor or the system's program.

## Find files (Alt+F7)

![Find files](../screenshots/find-files.png)

- **Search for:** a name pattern such as `*.cs *.xaml`, or a regular expression. Add `| obj\ bin\` to skip
  folders: `*.cs | obj\ bin\`.
- **Search in:** one or more folders separated by `;`, or *All drives*. You can limit the depth and search for
  files, folders or both.
- **Content:** find text inside files, also in UTF-16 text and inside Office, OpenDocument and EPUB files.
  Options: case sensitive, whole words, regular expression, *Not containing*, and *Skip binary files* (programs,
  images and archives are not read). Several files are read at the same time. Each result shows the line of its first
  match with its number, and F3 opens the Lister at that match (F3 there goes to the next one).
- **Advanced:** size (`10k`, `2M`), date (`2024-05-01`, or `7d` for the last seven days), attributes, skipping
  hidden folders, searching only in the previous results, and finding duplicates.
- **Results:** each line has the icon of its kind (folder, document, picture, archive ...). F3 views, F4 edits,
  Enter goes to the file, Shift+Enter opens it with its program, Delete moves it to the trash (Shift+Delete deletes
  it permanently), Ctrl+C copies the full path. Several results can be selected with Ctrl and Shift.
  - **Right click** on a result: open it, go to it in the panel, show it in the system file manager, view, edit,
    copy the path or the name, delete, remove it from the list only, and on Windows its properties.
  - **Export...** saves the results as a list of paths (`.txt`, one a line; *LOADLIST* opens it in a panel) or as
    a table for a spreadsheet (`.csv`: path, name, folder, type, size, modified date, and the group when duplicates
    were searched).
  - **Feed to panel** shows all results in a panel, where you can copy, move or delete them like normal files.
- **Saved searches:** save a search and run it again later.
- With the [file index](#file-index) on, name searches answer almost at once. *Use the system's content index* asks
  Windows Search, Spotlight, Baloo or LocalSearch for the text instead of reading every file (only whole words and
  word starts, and only what the system indexes).
- **Search on the server** (Advanced, on by default): on an SFTP or SCP connection the search runs as one `find` /
  `grep` on the server, so only the matches come over the network; the server's matching lines are shown when it
  ends. A server without these programs is searched the usual way.
- **Text in pictures (OCR):** also finds text in pictures and scanned PDFs, read on this computer (see
  [Text in pictures](#text-in-pictures)).
- **Describe the search (AI)**, while the AI features are on (Configuration > Operation > AI): type the search in
  words ("PDFs over 100 MB changed in the last 7 days") and press *Fill in*. Only the description and today's date
  are sent (shown first, to send or to cancel; no folder names); the answer fills in the form, the folders to search
  stay, and the search starts only when you start it.

*Commands > Find files in separate process...* (Alt+Shift+F7) runs a search in its own window while you keep
working.

## Multi-Rename Tool (Ctrl+M)

Renames many files at once. The list shows the old and new names live as you type.

![Multi-Rename Tool](../screenshots/multi-rename.png)

- **Name mask** and **Extension:** build the new name from placeholders. `[N]` is the old name (also parts:
  `[N2-5]` characters 2 to 5), `[E]` the extension, `[P]` the parent folder, `[C]` a counter, `[YMD]` and `[hms]`
  the date and time, `[S]` the size. The `[...]` buttons insert them.
- **Dates:** *Last change* or *Date taken (EXIF)*: with the date taken, `[YMD]` and `[hms]` show when a photo was
  taken (`[YMD]_[hms]` gives `20190701_090807.jpg`); files without one keep their last change, and the card says how
  many have it.
- **Find / Replace with:** replace text in the names, with several terms separated by `|`, regular expressions,
  *First only* and *Include extension*.
- **Case:** lower case, UPPER CASE, First letter upper, Every Word Upper.
- **Counter:** start, step and number of digits.
- Names that would clash, already exist or are invalid are marked and skipped.
- A `/` in the new name moves the file into that subfolder.
- **Undo** reverts the last renaming. Settings can be saved and loaded.
- **Smart presets ▾:** ready rules for common cases: photos by their date taken (`2026-12-20 093015.jpg`, or the day
  with a counter), songs by their tags (`01 Artist - Title`), documents by their title, and tidying names (spaces,
  separators, case). Tags and titles are read in the background; the preview shows *reading...* meanwhile. Fields can
  also be typed: `[ExifDate:yyyy-MM-dd]`, `[Artist]`, `[Title]`, `[Album]`, `[Track:2]`, `[DocTitle]`. A file without
  the value is not renamed.
- **Same names:** what happens when several files get the same name: marked (not renamed), numbered ` (2)`, or a
  counter for each name (`_001`). *Tidy spaces* removes repeated and outer spaces.
- **Regular expressions:** while *Regular expressions* is on, the preview colors each match and its groups, the legend
  says which group is which, *Patterns ▾* inserts common ones (a date, a number, a word ...) and `${1:000}` in the
  replacement pads group 1 to three digits.
- **Describe the rule (AI)**, while the AI features are on (Configuration > Operation > AI): type the rule in words
  ("date first, spaces to underscores, add a counter") and press *Fill in*. The text that would be sent (your rule and
  the first 20 names with their dates) is shown first, to send or to cancel; the answer fills in the options above,
  and the preview shows what they do before anything is renamed.

## Picture tool

Tools > Picture tool resizes, converts and turns the selected pictures (JPEG, PNG, WebP, GIF, BMP, HEIC / HEIF /
AVIF and camera RAW: CR2, CR3, NEF, ARW, DNG, ORF, RW2, RAF, PEF, SRW ...; other files are left out). HEIC and RAW
pictures are read through a program of the system: macOS's own `sips` (Apple's RAW decoder for RAW), elsewhere
`heif-dec` (libheif) or ImageMagick for HEIC, ImageMagick or `darktable-cli` for RAW (without one they are left out);
their data goes along, and with the format kept the new picture is a JPEG. A RAW file is developed with the
program's default settings (white balance as shot), not as a RAW editor would. The settings are kept for the next time. It opens in place of the other panel, like the folder sizes;
the button at the top right (*Maximize*) moves it to a page of its own with a tab, with the pictures and a run going
on, and *Back into the panel* puts it there again. In a narrow, tall panel the settings go under the picture. ✕ or
Esc closes it.

![Picture tool](../screenshots/picture-tool.png)

- **The picture** on the left shows the result (*Before* / *After*, or Space) with notes: taken sideways, already
  small, holds a location; below it its size before and after and the estimated file size. ← / → and the strip go
  through the pictures; × on a picture takes it out of the list. The badges say which will be straightened and which
  keep their size.
- **Size:** Original, 4K, Full HD, HD, Web (the longest side) or Custom: longest or shortest side, width, height,
  percent, or fit in a box. Proportions are always kept; smaller pictures keep their size unless *Enlarge small
  pictures* is on.
- **Format:** keep it, JPEG, PNG, WebP or AVIF, with the quality for JPEG, WebP and AVIF. GIF and BMP are written as
  PNG (an animated GIF: its first frame). AVIF is written by a program of the system: macOS's own, elsewhere avifenc
  (libavif) or ImageMagick; without one the AVIF choice is not shown. The photo data goes along; macOS keeps the author
  in the XMP instead of the EXIF.
- **Turn:** 90° either way, 180°, or **any angle**: type the degrees (clockwise, a negative angle turns to the left,
  decimals allowed) or drag the slider for a crooked horizon. *Cut off the empty corners* (on) keeps the largest upright
  rectangle inside the turned picture; off, the whole picture is kept and the corners are white in a JPEG, transparent
  otherwise. *Straighten photos taken sideways* turns a photo the camera marked as turned (EXIF orientation), so it
  looks right everywhere.
- **Photo data:** what the picture on the stage holds: camera, lens, date taken, exposure, location, program, author,
  copyright and description, and *All data* lists every tag by group (the XMP properties too). *Copy* puts it on the clipboard as text;
  *Export…* writes it to a file, as text, a CSV table (File, Group, Name, Value) or JSON by the extension you choose;
  *Export all…* writes the data of every picture in the list into one file. *Carry the photo data into the new picture* puts
  its EXIF and XMP data into the new picture whatever the formats (JPEG, PNG and WebP, in either direction), with the
  orientation set upright when the pixels were turned and the new pixel size; *Remove the location* (on by default)
  takes the GPS place out first.
  *Change in the new pictures* writes an **author**, a **copyright** and a **description** into every new picture
  (empty fields keep each picture's own; the author and copyright are remembered for the next time), and **Shift the
  date taken** moves the dates taken, digitized and changed by hours or hours:minutes (`+2`, `-1:30`, `+1d 0:00`) for a
  camera whose clock was wrong. A picture with XMP data gets the same values there too (dc:creator, dc:rights,
  dc:description; its dates shifted the same way), so programs that read XMP first, such as Lightroom or Bridge, show
  them. The rest of the data stays as it was; with *Carry the photo data* off, only these go
  into the new pictures. **Write into the originals…** puts the same changes into the selected JPEG, PNG and WebP
  files themselves, without making new pictures: only the data is written, the picture is not encoded again, so
  nothing of its quality is lost (pictures of other formats are left out). It asks first; afterwards *Undo* puts
  the old data back.
- **Save to:** the other panel's folder, next to the original with a suffix (`photo_edited.webp`), or in place of
  the originals (they go to the recycle bin). When names are taken in the other panel the window says how many and
  offers a new name (`… (2)`), overwriting or skipping.

The footer shows the total before and after (an estimate). Ctrl+Enter starts; the strip marks each picture as it is
saved, Stop (or Esc) ends it; closing the tool stops it too. Afterwards *Open folder* shows the folder in the panel, *Undo* puts replaced originals
back, and Ctrl+Z in the main window takes the run back.

## Map of photos

Tools > Map of photos shows the selected photos that have a GPS place (JPEG, HEIC, PNG, WebP, TIFF, camera RAW) as
pins on an OpenStreetMap map; it says how many have no place. Photos close together are one pin with their count
until you zoom in. Like the picture tool it opens in place of the other panel: *Maximize* at the top right moves it to
a page of its own with a tab, *Back into the panel* puts it there again, ✕ or Esc closes it. One such tool is open at
a time: opening the picture tool closes the map, and the other way round.

- Drag the map with the mouse; the wheel, a double click, + and - zoom; the arrow keys move it. *Show all* fits
  every pin again.
- A click on a pin lists its photos below the map with small pictures, by the date taken. A double click, or
  *Show in the panel*, takes the panel beside the map to the photo's folder, puts its cursor on the photo, gives it
  the focus and marks the panel for a moment; from a maximized map it goes back to the files page first (the map
  stays on its tab).
- The map tiles come from OpenStreetMap's servers (so they learn which part of the map you look at), and are kept
  for 30 days in `tiles` of the settings folder (at most 300 MB). Without a connection the map shows the tiles kept
  so far.

## Synchronize directories

*Tools > Synchronize directories...* compares two folders and makes them equal; it is also the folder compare.
It opens in place of the panels as a
page of its own, with a **Synchronize** tab next to the files tab: the files tab takes you back to the panels while the
comparison stays open; the tab's `×`, the `×` at its top right or Esc close it.

![Synchronize directories](../screenshots/synchronize.png)

- **The folders** are at the top, each with its file count and size; the folder button picks one, ⇄ swaps them.
  The comparison runs when the window opens and again with **Compare** (F5) or when an option changes.
- **Compare by** says what makes two files the same: *Date and size*, *Date and size, then the bytes*, *Content
  (bytes)* (every pair is read; the date only tells which one is newer when they differ), or *Text (compare
  settings)*: text files compared as *Compare by content* does with its settings, so files that differ only in line
  ends, spaces or what the line filters leave out count as identical.
- **Options** are chips: *Subfolders*, *Ignore date*, *One-way (left → right)* (right-only files are not copied back),
  *Skip hidden*, *Flat list* (every file with its whole path, no folders), and a file **Mask** (`*.cs *.md`).
- **Presets** keep the two folders and the options under a name (*Save as preset...*), and bring them back with a
  click; **Export** saves the list shown as an HTML report, a CSV file or one **patch** of the different files (the
  left folder the old state, the right one the new; binary files are named only).
- **Tools > Apply patch...** applies a patch (.patch / .diff, also git's): with the cursor on a patch file it goes to
  the other panel's folder, otherwise a patch is chosen for the active panel's folder. A list shows each file of the
  patch and how many of its changes fit (changes are found also where the file has moved on); Enter shows a file's
  result in the compare window, *Apply the patch* writes what fits in each file's own encoding and line ends, and
  tells what did not.
- **Filters** with their counts show or hide *Different*, *Left only*, *Right only* and *Identical* files;
  **Filter by name** narrows the list.
- **The list is a tree**: folders open and close, and show how many changes they hold. Each line has the size and
  date on both sides (the newer date is marked), the status (left only, right only, left newer, right newer,
  different, identical) and the **action**: click it to go to the next action that fits (copy to the right, copy
  to the left, skip, delete); on a folder it sets the action of all its files. ← / → and Delete do the same for
  the line under the cursor; double click (or Enter) compares a file's contents in the compare window. There
  Ctrl+Alt+↓ / ↑ go to the next / previous different file of the list, and saving a file updates its line here.
- **Check boxes** select files (a folder: all its files, Ctrl+A: all). With files selected, a bar offers *Copy →*,
  *Copy ←*, *Skip*, *Delete left*, *Delete right* and *Compare by content* for all of them.
- Below, the plan tells how much goes to each side and how much is deleted. **Synchronize** shows a summary first
  (with the choice to send deleted files to the Recycle Bin), runs the operations and compares again; the files
  made identical are then shown.
- While the AI features are on (Configuration > Operation > AI), the summary has **Sum up the risks (AI)**: what can
  lose data is counted by the program (files deleted, for good or to the Recycle Bin; newer files replaced by older
  ones; copies less than half the size of the file they replace; same time but other contents) and sent with
  relative paths, sizes and dates (shown first, to send or to cancel); the answer says in plain words what to look
  at before *Start*.

## Compare by content

*Files > Compare by content...* compares two files: the two marked files, or the files under the cursor in the
two panels.

![Compare by content](../screenshots/compare.png)

- The bar shows the file, how many differences there are and how many lines were added (+) and removed (−).
- **Split** shows the two files side by side (they scroll together); **Inline** shows one column, the removed lines
  of each difference above the added ones. The left file is tagged *Original*, the right one *Current*.
- Each line has its number in its file and a − / + sign; removed lines are red, added lines green, the changed
  characters inside a line are marked, a missing line on one side is hatched. The code keeps its syntax colors.
- The current difference is framed; the counter shows which one it is (2 / 5). F2 / Shift+F2, Alt+↓ / Alt+↑ (or j / k
  outside the text, or the arrows) go to the next / previous one, around from the last to the first. A click on a line
  of a difference makes it the current one. Lines that are alike sit side by side, even when lines were added above
  them.
- The strip on the right edge shows every difference in its place in the file (green added, red removed, amber
  changed); a click goes there.
- **Ignore case** and **Ignore whitespace** compare again at once. The *⋯* menu's *Compare options* also ignore blank
  lines, line ends (CRLF / LF) or all spaces, mark moved lines (↕), put alike lines side by side and mark the
  differences by words. These are the settings of Configuration › Operation › **Compare** (*Compare settings...*):
  they stay for the next window. There also: line filters (a difference whose lines all match a regular expression is
  shown faintly and not visited, e.g. `^\s*//` for comment lines), substitutions (e.g. version numbers counted as
  equal), the font, a backup (`name.bak`) at the first save, and an external diff / merge program that
  *Compare by content* opens instead for two local files.
- Both sides are edited in place: type in either file and the two are compared again after a short
  pause. The hatched lines stand for lines of the other file and cannot be typed on.
- **Copy a difference to the other side**: Alt+→ (left to right) / Alt+← (right to left), the arrow buttons of the
  bar, or the → / ← arrow in the margin at the first line of each difference. The *⋯* menu also copies every
  difference at once, swaps the sides, loads a file again, finds text (Ctrl+F) and goes to a line (Ctrl+G).
- **Undo / Redo** (Ctrl+Z / Ctrl+Y) go back and forth over both files together; a run of typing is one step.
- **Save** writes the changed files (Ctrl+S the side being edited, Ctrl+Shift+S both), each with its own encoding,
  byte order mark and line ends. The button beside each file name (*UTF-8 · CRLF*) changes how it is written. A file
  that cannot be written there (inside an archive, for one) is marked *Read-only*. Closing with unsaved changes asks
  first; a file another program changes is loaded again (asked first when it has unsaved changes).
- The folder button beside each file name chooses another file for that side.
- **Compare** (F5) reads the files again when nothing is unsaved, otherwise compares the texts as they are now.
- The *⋯* menu saves the differences as a **patch** (a unified diff: the left file the old one, the right one the
  new one) or as an **HTML report** (side by side, the changed characters marked).
- While the AI features are on, the *⋯* menu's **Explain the differences (AI)** sends the differences as a patch with
  the two file names (shown first, to send or to cancel) and says in plain words what changed and why it matters.
- The status line shows the number of lines of both files, the caret's line and column, the language and the
  encoding. Esc closes the window (or the search).
- **Binary files** are shown as hex dumps side by side: 16 bytes a row at the same offset on both sides, the differing
  bytes marked; the rows with differences are visited like any difference (files larger than 8 MB are shown up to
  there).
- **Documents** (Word, Excel, PowerPoint, OpenDocument, older .doc / .xls / .ppt, PDF) are compared by their text:
  paragraphs, table rows (cells separated by tabs), PDF pages marked `── n ──`. Read-only.
- **Pictures** (PNG, JPEG, BMP, GIF, WebP, ICO): side by side, overlaid (a slider between the left and the right one)
  or their difference (the differing pixels red on the faded left picture, with a tolerance for small color
  changes); the status line counts the differing pixels.

## Merge files

*Tools > Merge files...* is a 3-way merge. Mark three files (the common ancestor and the two versions made from it; a
list asks which one is the ancestor): the changes made on only one side are merged by themselves, the places both
sides changed differently are **conflicts**, marked in the result as git marks them. Or place the cursor on a file with
conflict markers (a git merge that stopped) to resolve them in place.

With **two** marked files (or a file under the cursor of each panel) it opens the compare window: without a common
ancestor nothing tells which side changed a line, so each difference is copied to the other side by hand (Alt+← /
Alt+→), both sides can be edited, and *Save* writes them.

- The bar says how many conflicts are left. ↑ / ↓ (Alt+↑ / Alt+↓) go from change to change ("Change 2 of 4"),
  **Next conflict** (F8) to the next one not resolved yet.
- The three files are shown block by block, aligned (the lines a side has not are hatched): changes of the left side
  blue, of the right side purple, the same change on both sides green, conflicts orange. Each change says what the
  result takes: *Auto* (what the merge took by itself) or *Took Left / Base / Right / Both*. A click on a change makes it
  the current one.
- **Take** the **Left** (Ctrl+1), the **Base** (Ctrl+2), the **Right** (Ctrl+3) side or **Both** (Ctrl+4, the left one
  first) for the current change, also for a change the merge took by itself; a resolved conflict goes on to the next
  one. **Undo** (Ctrl+Z) takes a choice back.
- The result below shows each block in the color of where it comes from; an unresolved conflict keeps its markers.
- **Save** (Ctrl+S) writes the result into the first of the two versions (or the file with the markers) in its own
  encoding and line ends; unresolved conflicts stay in it with their markers (the message says how many). Closing with
  unsaved changes asks first. The colors of the merge are in the color themes (keys `Merge.*`).
- The Git plugin's *Conflicts...* opens a conflicted file here and stages it once it is saved without conflicts.

## Duplicate files

*Tools > Duplicate files...* finds files that exist more than once. It opens as a page of its own with a
**Duplicates** tab next to the files tab (like *Synchronize directories*): the files tab takes you back to the
panels while it stays open; its ✕, its tab's × or Esc closes it. **Go to file** and **Feed to panel** show the files.

![Duplicate files](../screenshots/duplicates.png)

- Choose the folders to search (the two panels' folders to start with): each is a chip with ✕; **Add folder** and
  **Panel folders** add more.
- Compare by content, by name and size, or by name only; set a file mask and a minimum size.
- After the search, four numbers sum it up: duplicate groups, duplicate files, the space you could free and the
  files scanned.
- Results come in groups, the group wasting the most space first. Each group shows the file's size, how many copies
  there are and the extra space they take; click its header (or Space / Enter) to fold it, or **Collapse all**.
- Mark files by hand, or with **Smart mark**: keep the newest, oldest, shortest path or longest path in each group,
  and so on. Every file shows *Keep* or *Remove*. Rules always leave at least one copy of each file; you are warned
  if you marked all copies of a group yourself.
- While the AI features are on, **Smart mark** also has **Mark the copies in build output or caches (AI)...**: the
  folders holding duplicates (with how many copies and how much) are sent (shown first); the copies inside the folders
  the AI takes for build output or caches are marked, one copy of every group always stays, and a window lists those
  folders with the reasons. Nothing is deleted until you delete it.
- Then **Move to trash**, **Delete permanently**, **Move to folder**, or **Feed to panel**.
- **Similar pictures** (a way to compare, next to content and names): finds photos that look alike (resized, saved
  again, a burst of shots, small edits) instead of identical files; *Smart mark* then keeps the picture with the most
  pixels and the least compression.

## Folder sizes

*Tools > Folder sizes...* shows what takes up the space in a folder, also on servers and cloud drives. It opens in
place of the other panel and shows the folder of the panel next to it: go to another folder there and it is scanned
anew. *Rescan* (F5) reads it again; the ✕ button or Esc puts the panel back. The **Maximize** button of its title line moves it, scan and all, to a page of
its own with a tab (like duplicate files): both panels are back under the files tab, and *Back into the panel* (the
button in the same place) puts it over the other panel again; its tab's ×, ✕ or Esc close it. On its page, where no
panel is next to it, *Folder...* scans another folder (chosen in the folder tree, on servers too).

![Folder sizes](../screenshots/disk-usage.png)

- **At the top:** the path of the folder shown (click a part to go back up to it), its size, files and folders, a
  **filter** by name (Ctrl+F; it keeps the matching names and the folders down to them), *Folder...* (on its page)
  and *Rescan* / *Stop*.
- **Below it:** the selected file or folder with its size and share, and what can be done with it: **Open in map**
  (zoom into a folder), **Go to largest** (the largest file in it), **Show in panel**, **Open**, **Move to trash**.
  Deleting asks right there (*Keep* / *Move to trash*); Shift+Delete deletes permanently.
- **The tree:** folders and files from largest to smallest. A click on a column header sorts by name, size, file
  count or date, again the other way round. A folder's bar shows the types in it in their colors. ▸ / → open a
  folder, ← closes it; a double click or Enter zooms into a folder (a file: shows it in the panel), Backspace goes up.
- **File types** (right): the categories (video, audio, programs, archives, images, documents, code and data, other)
  with their size and share; ▸ shows their extensions. A click on a category or an extension highlights its files in
  the map, *Show all* ends it.
- **The map** (bottom): every file is a rectangle in the color of its type, sized by how big it is; folders large
  enough have a strip with their name and size. Click a rectangle to find it in the tree; a double click zooms into
  its folder, *Up to ...* goes back. The tooltip and the footer show the item under the pointer.
- **Find build output and caches (AI)**, while the AI features are on: the largest folders of the folder shown (paths
  relative to it, sizes, file counts, dates) are sent (shown first, to send or to cancel). The folders the AI takes for
  build output, caches, temporary files, logs or downloaded packages are listed under the action bar with the reason
  and highlighted in the map; a click selects one. Deleting stays yours (*Move to trash*, asked first).

**In the file list:** with *Configuration > Options > Display > Show folder sizes*, folders show their total size in
the Size column: at once from the [file index](#file-index), and with *Also calculate folders the index does not
cover* the others are added up in the background. The status line and sorting by size use them.

## Disk cleanup

*Tools > Disk cleanup...* finds the space caches, temporary files, logs and the trash take, on Windows, Linux and
macOS, and frees it. It opens in place of the other panel (Maximize gives it a page of its own) and starts looking at
once; the *Scan again* button (or F5) looks again, Esc stops a scan, then closes it. The top line says how much can be freed and how
much space the disk has free; below it, when the last cleaning was, how much it freed, how it was started (by hand,
by itself, while the program was closed) and how much was freed in the last 30 days. *History* lists the last 30
cleanings.

![Disk cleanup](../screenshots/disk-cleanup.png)

- **What it finds**, grouped: the **trash**; **NextCommander**'s own leftovers (its temp copies older than a day,
  thumbnails, map tiles, logs not written for 30 days, the settings folder of the earlier name FileManager); the
  **browsers'** caches (Chrome, Edge, Brave, Firefox, Chromium, Safari: only the cache, passwords, history and cookies
  stay; a browser that is open is left until it is closed); **Windows**: temp files older than a day, the Internet
  cache, the thumbnail and shader caches, crash dumps and error reports; **macOS**: app caches (~/Library/Caches),
  logs and diagnostic reports (~/Library/Logs), Mail's copies of opened attachments; **Linux**: app caches and
  thumbnails (~/.cache).
- **A switch for each.** The safe ones are on at first; the trash, the old settings folder and Mail's attachments
  (*Check first*) are off. The switches are kept for the next time. *Show the files* lists the largest items; a click
  shows one in the panel.
- **Groups come folded.** A folded group says what it found and how much of it is chosen; a click on its name opens
  it (and it stays open when the list is scanned again) or folds it again. The
  switch in its header turns all its rules on or off (in the middle while only some are on), and its last line says
  how much of the group will be deleted.
- **Clean** asks in the bottom line first. Caches and temp files are deleted for good (the trash would free nothing;
  the programs make them again); the user's own files (*To the trash*) go to the trash, and Ctrl+Z brings them back.
  Files in use are left without a question. While it cleans, a bar under the line shows how far it is over
  everything chosen ("1.2 G of 20.4 G"). Afterwards the rules are measured again and the line says how much was
  freed.
- **The system's own space** (marked *Administrator*): **Windows**: the system's temp folder, Windows Update
  downloads, the Delivery Optimization cache, memory dumps and the system's error reports, Windows.old and the setup
  folders of an upgrade, the component store (DISM; its size is not known beforehand) and **old drivers** (the older
  versions of a driver package in the driver store; the newest stays and a driver in use is never removed);
  **Linux**: the package caches (apt, dnf; pacman's older versions, the two newest of each package stay), packages no
  longer needed (`apt-get autoremove`) and old kernels (also those installed by hand, with their modules and headers;
  the running one and the newest stay), Flatpak runtimes no app uses (the system's and your own; their
  size is known only after), the archived journal older than two weeks, disabled snap revisions, /var/crash, rotated
  logs and /var/tmp files older than 30 days; **macOS**: /Library/Caches, rotated system logs, downloaded updates and Time Machine's local
  snapshots. *Show the list* names the packages, drivers or snapshots a program would remove. Cleaning asks for the
  administrator's rights once for all of them; refused, the user's part is still cleaned and the system's stays.
- **Old device support** (macOS): the iOS / watchOS / tvOS / visionOS DeviceSupport folders Xcode copies from every
  device; the two newest of each are kept.
- **Developer files**: the **build output of old projects** (node_modules or .next beside a package.json, bin / obj
  beside a .csproj, target beside a Cargo.toml or pom.xml, build / .gradle of Gradle and Flutter projects, a Python
  virtual environment (.venv / venv) beside a pyproject.toml or requirements.txt, Pods beside a Podfile, __pycache__
  beside Python files; only of projects none of whose files changed for 30 days; the project itself stays), the caches
  of NuGet, npm, pnpm, Yarn, pip, Go (its builds and its modules), Homebrew, Gradle, Cargo and CocoaPods, the caches of
  JetBrains IDE versions a newer one replaced, Android's build caches and the emulator system images no virtual device
  uses, Xcode's build data (DerivedData), archives (to the trash), simulator caches and
  unavailable simulators, and Docker's unused data (stopped containers, images no container uses, the build cache;
  volumes stay). The projects are looked for in the usual folders of the home folder (Projects, Developer, src,
  source/repos ...); *Configuration > Options > Operation > Disk cleanup* sets other folders and the number of days.
- **Large and old files**: installers and disk images left in Downloads for 30 days, files of the home folder of
  500 MB or more not changed for 180 days (hidden folders, ~/Library / AppData, apps, photo libraries, virtual machines
  and files only in the cloud are left out), and iPhone / iPad backups, named by their device and date. They go to the
  trash and are off at first; in their list each file has its own switch, so only the ones picked go, and a file
  switched off stays off the next time. The large files come from the program's file index when it covers the home
  folder (at once), else the folders are read. *Look for copies* opens Duplicate files over the home folder for files
  of that size and up, searching at once. The days and the size are set on the same settings page.
- **By itself**: *Configuration > Options > Operation > Disk cleanup* can clean every day, week or month while the
  program runs (a time missed while it was closed is caught up a few minutes after the start). Only the safe rules
  that are switched on and deleted for good are cleaned so (caches, temp files): never the trash, the files to check
  first, the large files or the system's. A strip above the command line says how much was freed; its button opens
  the disk cleanup, × closes it. *Also while the program is closed* adds a task of the system (a launchd agent on
  macOS, a systemd user timer on Linux, a Task Scheduler task on Windows) that starts the program without a window
  every hour; it cleans when the schedule says so and does nothing while the program is open. What it freed is told
  by the strip at the next start. Switching it off (or the schedule to *Never*) removes the task. When the program is
  deleted with the task still in place, the task removes itself at its next hour (macOS, Linux); on Windows the
  uninstaller removes it, and a task left behind (a portable copy deleted by hand) ends by itself within 30 days: the
  task's own runs and the program's starts make it longer while the program is there.
- **A nearly full disk**: the same strip says when the home folder's disk is fuller than a limit (90% at first),
  once until it is under the limit again. On by default; switched off on the same settings page.
- Nothing outside the folders of a rule is deleted, nor the home folder, Documents, Pictures and the like, nor a
  drive's root; links are not followed.

## Checksums

*Files > Checksum*:

- **Create checksums (MD5/SHA)...:** the algorithm is chosen on cards: MD5, SHA-1, **SHA-256** (recommended: what
  download pages and Linux images publish), SHA-512, BLAKE3 (the fastest), CRC32 (an .sfv file; finds copy errors only)
  and SHA-384 and, where the system supports it, SHA-3. A line under the cards says what each is good for; the old ones
  are marked. The result goes into **one checksum file** (its name follows the algorithm's extension; **…** chooses
  another folder), **a file beside each file**, or **only the clipboard** (no file is written). The **preview** shows
  the lines in the *Standard* format (`hash *name`, read by sha256sum and most tools) or the *BSD style*
  (`SHA256 (name) = hash`, macOS and BSD). **Create** reads the files in the dialog with its progress, then shows the
  checksums (*Copy* copies them); **Done** closes it. An **expected checksum** pasted under the preview is compared
  with the result (*Match* names the file; one of another length offers that algorithm); pasted before, it chooses
  the algorithm of its length when only one has it.
- **Verify checksums:** reads the selected checksum files (md5sum / sha256sum, BSD and SFV lines) in a window of its
  own. On top the **verdict** ("The file is intact", "2 of 12 files have a problem"; the progress while checking,
  **Check again** or F5) with the algorithm, the checksum file and when it was checked. Below, a row per file, the
  problems first: **Damaged** (the checksum differs: the expected and the actual one, the different digits marked),
  **Missing** (listed, not found), **Unreadable** (with the reason, e.g. in use) and **OK**. With more than one file
  the chips filter by state and a box by name (Ctrl+F). A row's buttons show the file in the panel, copy its checksum
  or check it again; a click selects rows (Ctrl+click more). The main button selects in the panel the selected rows,
  else the files with problems, else all of them; **Save report** writes a text file of every result.

## Split and combine

*Files > Split / combine*:

- **Split file...** cuts a big file into parts `.001`, `.002`, … plus a small `.crc` file with the original
  name, size and checksum.
- **Combine files...** puts the parts together again and checks the result against the `.crc` file.

## More file tools

- **Change attributes...** (*Files*): read-only, hidden, system and archive flags, and the modification time,
  also for subfolders.
- **Permissions...** (*Files*): who may do what with the selected items.
  - On Linux, macOS and SFTP: read / write / execute for owner, group and others, the special bits, the octal value,
    owner and group, and for folders everything inside too.
  - A Windows file or folder opens a window of its own. On the left is who has access: the item's own rules, then those
    inherited from the folder above (each user or group once), with a level such as *Modify* or *Deny · Write*. On the
    right is the chosen rule: *Allow* or *Deny*, where it applies (this folder, subfolders, files), the access level, the
    basic rights as check boxes and the advanced rights they include. An inherited rule is changed at the folder above
    (*Open*), or inheritance is turned off here: the inherited rules are then kept as the item's own rules or removed.
  - Also in that window: *Add* (a user or group, offered while typing; an unknown name is said), *Remove*, the owner
    (*Change*, needs administrator rights), and the effective access of the signed-in user.
  - *Also replace on all subfolders and files* makes everything inside lose its own rules and take the folder's.
    Nothing changes before *Apply*; *Reset* undoes the edits.

  ![Windows permissions](../screenshots/permissions.png)

- **Properties...** (Alt+Enter): on Windows the Explorer properties window; elsewhere NextCommander's own window
  with dates, attributes, Unix permissions and the folder size.
- **Calculate occupied space...** (Ctrl+L): total size and file and folder count of the selection.
- **Edit comment...** (Ctrl+Alt+Z): a comment for a file, stored in a `descript.ion` file (the 4DOS format other file managers read too).
  *Show > Display > Comments* (Ctrl+Shift+F2) shows them.
- **Encode / decode:** MIME (Base64), UUE and XXE.
- **Print:** print the file list, or send the selected files to the printer.
- **Associations:** choose which program, or Lister or the editor, opens a file type with Enter.
  Shift+Enter (*Open with...*) offers a list of programs.
- **Background transfer manager...** (*Commands*): running and waiting jobs with their speed and time left;
  pause, stop after the current file, or cancel. *Higher / Lower priority* (in the F2 queue window ▲ / ▼, Ctrl+↑ /
  Ctrl+↓) move a waiting job. Jobs on different disks or servers run side by side (*Configuration > Options > Copy
  and delete > Queued jobs at the same time*, 2 by default); jobs on the same disk wait for each other.
- **Who is using it?** (*Files*): the programs holding the selected file open (Windows' Restart Manager, `lsof` on
  macOS, `/proc` on Linux), with *End the program*.
- **Create link...** (*Files*): a symbolic link (absolute or relative), a hard link or, on Windows, a junction to the
  item under the cursor, in the other panel's folder.
- **System information...** (*Commands*): the program's version, the operating system, computer, user, CPU
  cores, memory, uptime, the settings folder (copy or open it) and every drive with how full it is. **Copy details**
  (Ctrl+C) copies all of it as text for a problem report.
- **Branch View** (Ctrl+B): all files of all subfolders in one list. Ctrl+Shift+B does the same for the selected
  folders only.

## Selection pools

A selection pool gathers files and folders from any places (local folders, servers, archives, phones) into one
list, to work on them together. A pool holds only their paths: nothing is copied.

![Adding files to a pool](../screenshots/add-to-pool.png)

- **Add to pool...** (Alt+Insert, *Mark* menu and the file list's right click menu) adds the selected items. It
  asks which pool: the one used last is first, so Alt+Insert, Enter adds there again; **New pool...** at the end of
  the list makes another one. *Find files* and *Duplicate files* have an **Add to pool**
  button for their results, and a drag onto a panel showing a pool adds to it too, as do F5 and F6.
- *Commands > Selection pools* lists the pools with their item counts, then **Show the pools** (the list of pools)
  and **New pool...** (asks the name and opens the new pool). A pool opens in the panel (`pool:///name`) with
  a **Location** column: the folder each item came from. Two files of the same name from different folders are both
  in it.
- Every command works on the real files: view, edit, copy and move elsewhere, pack, Multi-Rename, checksums ...
  A move or rename done in NextCommander keeps the item in its pool under the new path. Packing two files of the same
  name names the second `a (2).txt` in the archive.
- **Del** / F8 in a pool only takes the items out of it (the files stay; Ctrl+Z puts them back). **Delete the
  files...** (right click, or Shift+Del) deletes the real files after asking. **Empty the pool...** takes every item
  out.
- In the list of pools (`pool:///`), F7 makes a new pool, Shift+F6 renames one and Del deletes pools (their files
  stay). An item deleted by another program leaves the pool at the next listing; one on a server that does not
  answer stays in it and shows again later.
- The pools are kept in `pools.json` in the settings folder.

## Built-in terminal

Press Ctrl+` (or *Commands > Internal terminal*, or the internal terminal button of the button bar) to open the
terminal as a page of its own: a **Terminal** tab appears next to the files tab. Ctrl+` on that page goes back to the
files (the shells keep running) and again to the terminal. Telnet, SSH, rsh and serial sessions open there too.

![The built-in terminal with two tabs](../screenshots/terminal.png)

The terminal button at the end of the **command line** opens it at the **bottom of the window**, below the panels
instead; while it has the focus there, Ctrl+` hides it (the shell keeps running).

*Open in the internal terminal* in the file list's right-click menu opens a new tab of it in the panel's folder (Ctrl+Alt+T
still opens the system's terminal there).

- **Tabs** of the terminal sit next to its title; when there are more than fit, they scroll sideways (with the mouse
  wheel; the active tab is brought into view) and the buttons on the right stay in place.

- It is a real terminal: colors and full-screen programs such as vim, mc, top and less work, and Ctrl+C stops the
  running program.
- It starts in the active panel's folder. **Panel folder** moves it to the current panel folder, **Clear**
  clears the screen, **Stop** restarts the shell.
- **Tabs:** `+` opens another terminal, `▾` lists the installed shells (on Windows cmd, Windows PowerShell,
  PowerShell 7, Git Bash and WSL; elsewhere your shells). `exit` or the tab's `×` closes it.
- Words such as *error*, *failed*, *warning*, *done* are colored in the output (red, amber, green) where the program
  writes them without a color of its own. *Configuration > Misc. > Internal terminal* turns it off and edits the words
  and colors (whole words, case ignored; the first entry that matches wins).
- **Snippets ▾** lists your saved commands: a click types one into the active tab (with Enter, or left on the line
  to finish when *Press Enter after it* is off; with *Type in all* into every checked tab). *Edit saved commands...*
  opens the list on the *Misc.* page of the Configuration window (name in the menu, command, Enter).
- **AI ▾** (while the AI features are on): *Suggest a command...* asks for a command for the tab's shell from your
  description (shown first; no paths) and types the one you accept into the tab without Enter, for you to check and
  run; *Explain the output* sends the end of the tab's output (shown first) and says what the last error means and
  what to try.
- **Monitor** (an SSH tab) shows a bar with its server's CPU, memory and root disk use, the network rates, the load
  and the uptime, read every 3 seconds over a second SSH connection with the session's login (Linux servers: it reads
  /proc; others say there are no counters). Each SSH tab has its own; the bar follows the active tab.
- **Split ▾** shows two tabs side by side or one above the other, or four (two by two): the active tab and the ones
  after it (new shells when there are not enough tabs). The active pane is framed and takes the keys and the buttons;
  a click into another pane makes it the active one, and a tab chosen in the tab strip takes the active pane's place.
  *One terminal* goes back.
- **Type in all** types into several tabs at once: while it is on (● Type in all), each tab has a check box, and the
  keys, pasted text and command lines typed in one tab go to every checked tab as well (e.g. the same command on
  several servers). The terminal's own answers stay with their tab; a tab of the line console takes whole lines.
- **Find** (Ctrl+Shift+F in the terminal) opens a search bar over the output: the matches in the scrollback and on
  the screen are marked, the newest is shown first; Enter (↑) goes to older ones, Shift+Enter (↓) to newer ones, round
  at the ends, and the count shows where you are. **Aa** matches the case. Esc closes it.
- **Log** writes the output of the active tab to a text file from now on (*Log this tab to a file*): plain text
  without colors and control codes, a line with the session and the time at the start and the end. While a tab is
  logged the button shows **● Log** in red and its tip names the file; *Stop logging* ends the file, and so does
  closing the tab. *Open the log folder* shows the folder in the active panel. The files are named after the tab
  (an SSH / Telnet session after its connection) and the time, in `logs/terminal` of the settings folder or the
  folder set on the *Misc.* page, which can also log every new tab.
- Below the panels, drag its top edge to change its height. The □ button (or a double click on its title) makes it a
  page of its own with a **Terminal** tab next to the files tab; the files tab takes you back to the panels while its
  shells keep running. The tab's `×` (or ❐) puts it back below the panels.
- While the terminal has the focus, all keys go to the shell; only Ctrl+` returns to the files. Ctrl+Shift+C / Ctrl+Shift+V
  copy and paste, and a right click copies the selection or pastes. The mouse wheel and Shift+Page Up / Page Down
  scroll back.
- The default shell and the terminal font are set on the *Misc.* and *Display > Font* pages of the
  [Configuration window](configuration.md). The open terminal tabs come back the next time you start
  NextCommander.

*Commands > Open command prompt window* (Ctrl+Alt+T) opens your system's own terminal window in the current
folder instead. It is no longer on the default button bar; *Configuration > Button bar...* can add it.

## File index

NextCommander can keep its own index of your files, so that searches, duplicate files and folder sizes answer
almost at once. It is on by default (*Configuration > Options > Operation > File index*).

- On Windows it indexes all fixed drives, on Linux and macOS your home folder; you can choose other folders and
  leave some out (for example `node_modules`). The trash and system folders are always left out.
- The first scan runs in the background at low priority and can take a few minutes. After that, only changed
  folders are read, and changes are followed while NextCommander runs.
- Finding what changed while NextCommander was closed:
  - By default a folder is read again when its time changed. That happens when something in it was added,
    removed or renamed, but not when only the contents of a file changed; such a file keeps its old size and
    date in the index (searches by name are not affected).
  - **Use the NTFS change journal at start** (Windows, on by default): the disk's own list of changes names the
    folders to read again, including files whose contents changed. It needs no administrator rights. When the
    list cannot tell (another file system, or so many changes that the list has wrapped), the folder times are
    compared.
  - **Check every folder again (hours)**: after this many hours every folder is read again, on any system. This
    takes as long as the first scan; 0 (the default) turns it off.
- The settings page shows the number of files and folders indexed and the last update, and has a **Rebuild**
  button.
- *Find files* uses it with the **Use file index** option. If you have Everything (Windows), plocate (Linux) or
  Spotlight (macOS), Find files can use those too.

## PDF tools

*Tools > PDF tools* (and the file list's menu while PDFs of this computer are selected) merges the selected PDFs into
one, splits them, rotates pages or deletes pages.

- Split, rotate and delete pages show the pages as thumbnails: click a page to choose it, Shift+click for a range,
  Ctrl+A for all of them. The **Pages** box (for example `1-3, 7`) and the thumbnails follow each other; you can also
  type the pages. A split makes one file for each range (empty: one file a page); to rotate, choose the turn above the
  pages and they are shown turned.
- With several PDFs selected, the same pages are used for all of them (the first one is shown).
- A password-protected PDF asks for its password (again when it is wrong); a file whose password is not given is left
  out. Rotated, split and trimmed files keep their password; a merged file has none.
- A file changed in place is replaced and the original goes to the Recycle Bin; Ctrl+Z brings it back.
- **Convert to PDF...** (first in *Tools > PDF tools*): Word, Excel, PowerPoint, OpenDocument, RTF and text files
  become PDFs through LibreOffice (installed through [Extra programs](#extra-programs) when it is missing), into a folder
  or next to each file; an existing PDF is skipped, written over or given a new name. Ctrl+Z removes the PDFs made.

## Gallery (F11)

*Show > Display > Gallery* (F11) shows the pictures, videos and PDFs of the active panel over the whole screen, from
the file under the cursor (only the marked ones when several are marked).

- ← / → or the wheel: previous / next; Home / End: first / last; the strip below shows the neighbors.
- **1 … 7** toggles the tag at that position (the chips at the bottom), **0** clears the tags, **M** marks the file in
  the panel. **Delete** moves it to the trash (a file on a server is deleted after a question); Ctrl+Z brings it back.
- **R** / Shift+R turns a picture a quarter (a JPEG only through its orientation value, without saving the picture
  again), **F** switches between fitting the screen and real pixels, **I** shows the photo's data (camera, date, place).
- **Space** plays a video, PgUp / PgDn turn a PDF's pages.
- **C** compares the picture with the next one (or the two marked ones) side by side; zoom with Ctrl+wheel, both move
  together.
- Similar pictures taken in a row are grouped (a line in the strip), blurry ones have an orange ≈. **G** keeps the
  sharpest of the group and moves the others to the trash after asking; **B** goes to the next blurry picture,
  Shift+B marks every blurry one in the panel; **S** puts similar pictures next to each other.
- Esc closes it; the panel's cursor is on the last picture shown.

## Music tags

*Tools > Edit music tags...* (and the file list's right click menu) edits the tags of MP3, FLAC, Ogg, Opus, M4A, WAV,
AIFF, WMA, APE and WavPack files: title, artist, album, album artist, year, track and disc numbers, genre, comment and
the cover.

- The songs are on the left; the form on the right edits the chosen ones together (a field they differ in says
  *Mixed — leave empty to keep* and stays as it is unless you type). A song with changes has an orange dot, and so
  does each changed field.
- *Swap* exchanges the title and the artist; *Artist* beside the album artist copies the artist; the genre chips set a
  genre with one click.
- *Number the tracks* numbers them in the list's order; *Fill from the file name...* takes the fields from the names
  with a pattern such as `[Track] - [Artist] - [Title]` (a preview shows each song); *Title case* capitalizes words.
- The cover: drop a picture onto the square or click it (*Choose picture…*), *Remove*, *Save as...*.
- Nothing is written before *Save* (Ctrl+S); *Revert* throws the changes away; Ctrl+Z in the panel puts the old tags back. Songs on servers are written
  through a local copy.
- Old tags written in another code page (Turkish letters shown as `Ý` or `Ä°`) are read right and saved right.

## Backup jobs

*Tools > Backups...* keeps named backup jobs: a source folder and a target folder of any place (a local folder, a
disk, a server, a cloud drive).

- **Mirror** makes the target equal to the source (also deleting what is gone); **Backup** only adds and updates.
  Files are compared by time and size, or by content.
- Folders and files can be left out by patterns.
- **Keep replaced and deleted files** in `.nc-versions/<date>` in the target for the days you choose.
- A schedule (hourly, daily at a time, weekly on a day) runs the job by itself; a time missed while the program was
  closed runs at the next start. *Also run while NextCommander is closed* lets the system run it (launchd, systemd,
  Task Scheduler); saved passwords are used, nothing is asked.
- *Run now* (F5), *Edit...* (Enter), *History* (the last 20 runs, with the ones while closed) and *Delete*.

## Previous versions

*Files > Previous versions...* (and the file list's right click menu) lists the earlier copies of the file or folder
under the cursor in the panel, the newest first, as "Versions: name": F3 views one, compare it with the current file,
or F5 copies it back.

- **macOS:** Time Machine's backups (the backup disk connected), and the local snapshots of the startup disk: after a
  question macOS asks for an administrator's password, then the file is copied out of each snapshot (a folder up to
  2 GB).
- **Windows:** the shadow copies (System Protection, restore points).
- **Linux:** Snapper (Btrfs), ZFS and Timeshift snapshots.
- **SMB shares:** the snapshots the server keeps (Windows' "Previous Versions", Samba's shadow copies).

## Remove personal data

*Files > Remove personal data...* (and the file list's right click menu) cleans the selected files, or every such file
of the selected folders, before sharing them. Choose *Only the location* or *All personal data*:

- **Photos** (JPEG, PNG, WebP): the GPS place, or all of the camera's data, comments and text but the orientation;
  HEIC, AVIF, TIFF and camera RAW through exiftool.
- **Office and OpenDocument files:** author, last editor, company, manager, comment and revision authors, custom
  properties, also in embedded documents.
- **PDFs:** the author, creator and other fields of the document's data (the title stays); through qpdf when they are
  in compressed parts.

The originals go to the Recycle Bin and Ctrl+Z brings them back. Files on servers are cleaned through a local copy.
exiftool and qpdf can be installed through [Extra programs](#extra-programs).

## Encryption and vaults

*Files > Encryption*:

- **Encrypt...** / **Decrypt...** the selected files with [age](https://age-encryption.org) (your own key, made the
  first time and kept in the system's password store, or other people's public keys) or with gpg and a password.
  *Copy my public key* puts yours on the clipboard to give to others.
- **New encrypted vault...** makes a vault in Cryptomator's format in the current folder; Enter on a vault folder asks
  its password and opens it in the panel, where files are encrypted as they are copied in. *Lock vaults* closes every
  open vault.

## Text in pictures

*Files > Text in the picture* reads the text of the picture or scanned PDF under the cursor on this computer (macOS'
Vision, Windows' own OCR, or Tesseract) and shows it in the Lister, where it can be copied; the Lister's right click
menu has it too. *Find files* can search this text (*Text in pictures (OCR)*).

## Compare archives

*Files > Archive > Compare archives...* opens [Synchronize directories](#synchronize-directories) on two archives (two
marked archives, an archive under the cursor in each panel, or one archive against the other panel's folder), compared
by content. Zip, 7z and RAR files are compared by the checksums they store, without unpacking. Archives are read-only
there: actions toward them are not offered.

## Extra programs

*Tools > Extra programs...* lists the programs some features use (7-Zip, VLC, FFmpeg, Tesseract, Git, rclone,
LibreOffice, exiftool, qpdf, age, gpg ...), whether each is found, and installs a missing one with the system's
package manager (winget, apt, dnf, zypper, pacman or Homebrew).
