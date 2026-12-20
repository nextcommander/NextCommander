# Remaining work

## Options not in the Configuration window yet

The items below do not exist yet. They were not added to the window, so that no checkbox does nothing.

### Layout — done
- [x] Flat icons — for the drive buttons.
- [x] Open the breadcrumb automatically on mouse hover.
- [x] Command line only when it has the focus.
- [x] Choice between two separate drive button bars or one shared bar.

### Display — done
- [x] Show the parent folder `[..]` in drive roots too.
- [x] Append `\` to folder names.
- [x] Choice of sort method: natural, alphabetical (considering accents), strict character code order.
- [x] Sorting of folders: always by name / like files (also by date).
- [x] Tree: always load the whole folder tree; Enter in the tree opens the folder in the other panel.
- [x] Help texts: turning off tooltips, volume label in the drive list, showing a file name that does not fit and the description (descript.ion) in a tooltip.
- [-] Old 8.3 names — out of scope: specific to old Windows file systems, no cross-platform counterpart.

### Icons — done
- [x] Icon mode: all associated + EXE/LNK / associated only / standard only / no icons.
- [x] Not loading EXE/LNK icons on network drives and removable disks.
- [x] Custom folder icons (desktop.ini); Explorer's default icons in the "all associated" icon mode.
- [x] Overlay icons (Windows shell overlays).
- [x] `!` mark on hidden/system files; setting to show hidden files dimmed.
- [x] Icon size (16 / 24 / 32 / 48) and horizontal/vertical extra spacing.
- [x] Main menu icon size, icon frame, showing checked items as pressed buttons.
- [x] Take drive icons from the system.
- [-] Special icons of virtual folders (Network etc.) — out of scope: the application has no Windows shell virtual folders.
- [-] Choice of a default icon library (.icl/.dll) — out of scope: built-in icons are vector glyphs (`build/make_menu_icons.py`).

### Font — done
- [x] Dialog scaling (does not scale the main window). "Adapt to large fonts" is always on in Avalonia.
- [x] Main window font and dialog font.

### Color
Since 7 November 2026 colors come only from theme files (default: system colors, dark theme `Themes/dark.json`).
- [x] Text, background, second background (alternating rows), mark, cursor, cursor text, Lister background and text: the `FileList.*`, `Lister.*` keys in the theme file.
- [x] Inverse selection.
- [-] Editing colors one by one in the settings window, inverse cursor, system accent color for the cursor, color sample: replaced by theme files (user request).

### Tabstops/Data Formats
- [x] Show the extension right after the name (the extension column is hidden) or in a separate column.
- [x] Column widths (tab stops) and "name column fills the window width".
- [x] Date, time, thousands and decimal separators.
- [x] Show the century (20xx), 12-hour AM/PM, folder count in the footer.
- [x] Size unit of header/footer (bytes / kbytes / dynamic).

### Folder Tabs
- [x] Tabs on multiple lines; all tabs the same width; title length limit.
- [x] Ask before closing all; double-click closes a tab.
- [x] Ctrl+Up opens the new tab in front; Ctrl+Tab switches to the last used tab.
- [x] Show the tab list with Ctrl+Tab (list mode): while Ctrl is held, Tab/Shift+Tab move through it, releasing Ctrl switches, Esc cancels.
- [x] Open new tabs next to the current tab or at the end.
- [x] Show locked tabs with `*` (closable); drive letter in the tab title; icons on tabs.
- [x] Clicking a tab activates the target panel (as a setting).
- [x] Save the shown file types (filter) separately for each tab (as a setting).

### Custom columns, View mode, Auto switch mode
- [x] "View modes" page in Settings (column sets as JSON; the list editor is in the Show menu).
- [x] List background and tab color depending on the view mode; commands on entering/leaving a mode.
- [x] View mode background in the brief and thumbnail views too.

### Operation
- [x] Move to the system tray when minimized.
- [x] Always go to the root when changing drives (when off, returns to the last used folder on that drive).
- [x] Open with a single click.
- [x] Select only the name (not the extension) when renaming — as a setting.
- [x] Autocomplete paths (path line, copy / move target, command line); append the suggested name automatically.
- [x] Number of lines kept visible below (and above) the cursor (in the detailed view).
- [x] Mouse selection mode: selection with the right button (NC style, context menu by holding for 0.6 s).
- [x] Selection by clicking the icon; apply the selection mode only on touch screens.
- [x] Selection with Num+: files only / folders too.
- [x] Save on exit: folders and tabs, panel views, command line history (separately; "Save settings" writes all of them).
- [-] NTFS daylight saving correction (ignore a 1-hour difference): .NET returns time stamps in UTC, there is no offset to correct.
- [x] Calculate the folder size when selecting with Space (as a setting).
- [x] Subfolder size before copying/deleting: always calculated (a counting pass runs first for the progress), no separate option needed. Use Everything for the folder size (Windows, es.exe; not tried, the application's own file index is used instead).
- [x] File descriptions: character set when writing (automatic / ANSI / DOS / UTF-8 / UTF-16), copy / move / rename descriptions together with the files. The type is detected automatically when reading.

### Pages added later
- [x] Refresh: auto refresh on/off, network and removable drives, excluded folders, refresh when the window gets the focus.
- [x] Log file: copy/move, delete, pack, rename; errors only.
- [x] Log file: FTP / SFTP / WebDAV / S3 operations and unpacking from archives as separate options.
- [x] Ignore list: name, mask or full path; `nc_SwitchIgnoreList`.
- [x] History: length of folder and command line history.
- [x] Zip packer: default compression level.
- [x] Zip packer: names in UTF-8 or the OEM code page; encryption AES-256 / AES-128 / ZipCrypto.
- [x] Misc.: ask before closing (Alt+F4 and closing the window).

### Further options (10 November 2026)
- [x] 7-Zip: compression level, method, solid archive, CPU threads, encrypt names, extra parameters.
- [x] Packer: set the archive date to the newest file's date (local targets).
- [x] Copy/Delete: default answer for existing files (Overwrite, Skip, ...); drag and drop without the Copy dialog.
- [x] FTP: passive mode as the default of new connections; number of retries.
- [x] Thumbnails: disk cache on/off, clear the cache.
- [x] Refresh: no refresh while in the background.
- [x] Log file: rotation daily or by size, number of old files kept.
- [x] Configuration window: changed-from-default marks, Reset page, dependent options greyed out, search in translated texts.
- [x] Copy date/time of directories: always done (no option needed).
- [x] 7-Zip: dictionary size and word size; memory usage estimate.
- [x] Zip: own folder for temporary files; open partial ZIP files (listed and read from the local headers); keep damaged files (bad CRC); 8.3 short names (Windows).
- [x] Copy/Delete: copy buffer, big file mode (write-through, own buffer), compatibility mode for drives (small blocks), copy / move / delete with Windows Explorer.
- [x] Refresh: put files that appear at the end of the list; do not remember these drives on exit.
- [-] Refresh: "update the header / footer only": the list refresh always updates both.
- [x] FTP: transfer type (binary / ASCII / by mask), FTP log file, PORT range and external address, break off a stalled transfer (retried).
- [-] FTP: MODE Z compression (FluentFTP has none).
- [x] Thumbnails: fields under thumbnails, fields by type, thumbnails from Explorer (Windows), IrfanView / XnView nconvert, text file thumbnails; remove the thumbnails of deleted files.
- [x] Log file: skipped files; file system plugin operations.
- [x] History: history thinning as a setting, folder history kept between sessions, frequently used folders (kept / shown, saved on exit).
- [-] History: last visited folder in the middle of the list, own storage place for frequently used folders.
- [x] Ignore list: kept in its own file; add the names selected in the panel (with or without path).
- [x] Misc.: confirmations for non-empty folders, overwriting read-only / hidden / system files, dropping on the F8 button; a sound when an operation ends.
- [x] Fix: Windows properties dialog and network drive dialogs were never reached (the platform classes did not name the interface).
- [-] Edit/View: external viewer for F3 (Associations and Lister plugins cover it); ARJ / LHA / UC2 / ACE packers (obsolete formats).

### Change button bar
- [x] Preview, add / delete / separator / move, icon size, command, parameters, start folder, icon file, name, tooltip.
- [x] "Run minimized" / "Run maximized" (the program's window state; Windows).
- [x] Choosing among the icons in an icon file (exe, dll, icl; stored as `file,index`; Windows).
- [-] "XP style": Avalonia buttons always take the theme's look.

## Connections
- [x] WebDAV (dav://, davs://) and S3-compatible storage (s3://), in the same connection manager as FTP / SFTP.
- [x] Keeping file times on WebDAV and S3: WebDAV PROPPATCH (Nextcloud/ownCloud `lastmodified`, writable `getlastmodified`, IIS `Win32LastModifiedTime`; the one that works is found per server), S3 and Azure `mtime` metadata (same as rclone). The time zone shift on FTP was fixed too.
- [x] S3: virtual-hosted addresses (bucket.host), session token and AWS profiles (~/.aws/credentials, ~/.aws/config).
- [x] Azure Blob Storage (azblob://; account key or SAS).
- [x] SMB/CIFS on every platform with the built-in client (smb://; SMBLibrary, LGPL).
- [x] NFS (user's request, 6 December 2026): NFSv3 exports without mounting (nfs://; LTRData.DiscUtils.Nfs), uid / gid per connection. Tested in code only (paths, numbers, a refused connection); to be tried against a real server (`FM_TEST_NFS`). Not supported: NFSv4-only servers, Kerberos (sec=krb5) and AFP (Apple has left it; no library).
- [x] OpenStack Swift / Rackspace Cloud Files (user's request, 6 December 2026): swift://, Keystone v3 / v2 (API key) / v1 logins, regions, static large objects, times in X-Object-Meta-Mtime. Tested against a fake service (`FakeSwift`); to be tried with a real cloud. Share links as temporary URLs (the account's or container's Temp URL key, the digest from /info) and Keystone v3 application credentials (by id) added the same day.
- [x] Google Drive, OneDrive, Dropbox (gdrive://, onedrive://, dropbox://): OAuth sign-in in the browser (PKCE, localhost:53682). The user registers the application ID with each service (steps in the connection dialog and the README). Tested against a fake API; should be tried with real accounts.
- [x] Google Drive: shared drives and "Shared with me"; OneDrive: SharePoint sites and document libraries (optional). Tested with the fake API.
- [x] Proxy for web requests (Configuration > Operation > Proxy: system / none / manual with user, password and bypass list): WebDAV, S3, Azure, cloud drives and their sign-in, URL downloads, update check.
- [x] FTP, SFTP and SMB through the manual proxy (HTTP CONNECT or SOCKS5): FluentFTP and SSH.NET proxy clients, SMB through a local forwarding port. Tested with fake proxies; to be tried with a real proxy.
- [x] More proxy types (user's request, 17 November 2026): HTTPS (CONNECT inside TLS to the proxy), SOCKS4 / SOCKS4a, SSH tunnel (`SshProxy`: channels of one SSH session, key file or password, the host key asked as for any server) and an automatic configuration script (PAC, `PacScript` in Jint with the usual helper functions). Web requests through HTTPS / SSH / PAC proxies open their connections through `ProxyTunnel` (`ConnectCallback`); FTP through HTTPS / SSH proxies with `FtpTunnelClient`, SFTP through SOCKS4a / HTTPS / SSH with a one-session local port. Tested with fake proxies and a fake SSH connector; to be tried with real proxies and a real PAC file.
- [x] A connection's own proxy (Proxy tab: the program's setting, none, its own), its password in the password store (`proxy:<secret id>`).
- [x] Richer options per connection type (user's request, 17 November 2026): keep-alive and pinned fingerprint (SSH, FTP, TLS types), SFTP request size, FTP listing / server time zone / own active ports / data encryption / TLS version, WebDAV authentication type, S3 storage class / ACL / part size / requester pays, Azure access tier, SMB hidden shares, permanent delete (Google Drive, OneDrive work accounts, Box), Google export format, RDP screen / colors / sound / gateway / redirections / admin session, Telnet terminal type / character set / Backspace / Enter / local echo. The headers, the .rdp file and the FreeRDP arguments are tested; to be tried against real servers.
- [x] Pack dialog: split archives (7-Zip `-v`: name.7z.001 ..., the volume size with units) and self-extracting archives (`-sfx` with the 7z.sfx module next to 7-Zip; .exe). Both for the 7-ZIP packer; not together (7-Zip cannot split an SFX). Tried with 7-Zip on Windows.
- [x] Opening split archives (name.7z.001, name.zip.001 ...) in a panel like a single archive: the volumes are read as one stream (on other providers joined into a temporary copy); read-only. Tried with 7-Zip volumes.
- [x] The Net menu reorganized by connection type (New connection, Saved connections, Connect by address, Network); product icons for connection types.
- [x] One protocol table (`RemoteProtocols`: scheme, aliases, default port, kind) instead of the scheme maps in several places.
- [x] Service presets in the connection dialog (S3: Amazon, Google Cloud Storage, Cloudflare R2, Backblaze B2, Wasabi, DigitalOcean Spaces, Hetzner, MinIO; WebDAV: Nextcloud / ownCloud, Yandex Disk, pCloud, Koofr).
- [x] Shortcuts to the local folders of cloud sync clients (OneDrive, iCloud Drive, Dropbox, Google Drive, Nextcloud, Box, MEGA, pCloud) and to WSL distributions: Computer view, optional drive bar shortcuts (Configuration > Layout).
- [x] SCP (scp://) for SSH servers without SFTP: shell commands for listing and changes (tested in a real POSIX shell), SCP for the data. To be tried against a real server.
- [x] Web server folder listings (http://, https://, read only): Apache, nginx, IIS, lighttpd, Python pages; tried against archive.apache.org and cdn.kernel.org.
- [x] Box (box://): OAuth (client id and secret), upload sessions for big files, times given with the upload. Tested against a fake API; to be tried with a real account.
- [x] Azure Files (azfile://): shares, folders, ranges, renames on the server, SMB times. Tested against a fake API; to be tried with a real account.
- [x] Android over ADB (adb://serial/sdcard): phones as drives (the ADB server's device list, watched with the drives), toybox shell, exec-out / push, free space. Tested with a fake adb over a real shell; to be tried with a phone.
- [x] Connection manager in two panes (folders with color labels, search and filter chips, drag and drop, F2 / Del / Ctrl+D / Ctrl+Z, favorites, connection state; the editor with General / Login / Advanced tabs, the choice of the type as cards or a pasted address, test, connect, connect to a whole folder). The separate connection editor dialog is gone (Net > New connection opens the manager).
- [x] SSH agent login for SFTP / SCP (Windows OpenSSH agent, Pageant, SSH_AUTH_SOCK) and jump hosts (a tunnel through another SSH server); tried against an asyncssh server (tests/servers/sftp_server.py with an authorized_keys file).
- [x] Connection timeout, FTP file name encoding, S3 server-side encryption (SSE-S3, SSE-KMS), AWS SSO profiles (device sign-in, the AWS CLI's token cache), Azure Entra ID sign-in (Blob and Files). SSO and Entra ID are tested against fakes; to be tried with real accounts.
- [x] Importing FileZilla (sitemanager.xml) and WinSCP (WinSCP.ini or the registry) sites with folders, key files, tunnels and saved passwords.
- [x] rclone remotes (rclone://remote/path; a plugin shipped with the program since 15 November 2026, its entry point in the Plugins menu of the button bar): rclone rcd on 127.0.0.1 with a random password, copyfile through temporary files. Tested against a fake rc API; to be tried with a real rclone (FM_TEST_RCLONE=remote runs the test against it).
- [x] RDP (rdp://; user's request, 17 November 2026): a "Remote desktop (RDP)" type in the connection manager (server, port 3389, user, full screen, saved password) that starts the system's client: Windows `mstsc.exe` with a generated .rdp file (the saved password written for the logon session as `TERMSRV/host` through CredWrite, not `cmdkey`), macOS the app that opens .rdp files (Windows App), Linux FreeRDP (`xfreerdp3` / `sdl-freerdp3` / `xfreerdp`, the password on its standard input) or Remmina; without one the user is told what to install. The .rdp file and the FreeRDP arguments are tested; to be tried against real servers on each system.
- [x] SSH, VNC and rsh / rlogin (ssh://, vnc://, rsh:// rlogin://; user's request, 17 November 2026): SSH as a tab of the internal terminal with the SFTP login (password, key, agent, jump host, proxy; tested against tests/servers/sftp_server.py, which has a small shell now), VNC in the system's viewer (TigerVNC / UltraVNC / RealVNC / TightVNC / Screen Sharing / Remmina / KRDC; the arguments are tested, the viewers not tried), rsh / rlogin in the terminal (tested against a fake server on the loopback; to be tried with a real host). rlogin tells the window size when the server asks (its urgent byte) and on every change.
- [x] Serial port consoles (serial://COM3, serial://ttyUSB0:115200; user's request, 17 November 2026): a tab of the internal terminal over System.IO.Ports (speed, data bits, parity, stop bits, flow control, DTR, Backspace / Enter / local echo, character set); the ports found are offered. Tested with a socket in place of the port; to be tried with a real device on each system.
- [x] Document preview in the Lister and Quick View (user's request, 17 November 2026): PDF pages drawn by PDFium (only the pages near the view, Ctrl+wheel zoom), Office Open XML and OpenDocument as HTML (text, headings, lists, tables, sheets with column letters, slides, pictures), other documents through LibreOffice (converted to PDF once, cached). Tested with generated documents and a fake soffice. Tried with real-world files (PDF, docx / xlsx, old doc / xls) and LibreOffice (user, 18 November 2026: works).
- [x] Document preview extras (user's request, 17 November 2026): text search (F7 / F3, the match marked and scrolled to) and selection (drag within a page, Ctrl+A, Ctrl+C) in PDF pages through PDFium's text API; a password prompt for protected PDFs; old Office files (doc, xls, ppt) without LibreOffice through `CompoundFile` (MS-CFB) and their binary formats (Word's piece table, Excel's BIFF8 records with shared strings across CONTINUE, PowerPoint's text atoms). Tested with generated documents (an RC4-encrypted PDF, compound files). Tried with real-world files (PDF, docx / xlsx, old doc / xls) and LibreOffice (user, 18 November 2026: works).
- [x] Document preview (user's request, 18 November 2026): a selection across pages in PDFs (drag past the view's edge scrolls, Shift+click extends); the old formats' formatting: .doc headings (styles 1-9), tables (PAPX: sprmPFInTable / sprmPFTtp, else guessed from the cell marks) and bold / italic / underline / strikethrough runs (CHPX), bold cells of .xls (FONT / XF). Tested with generated documents. Tried with real-world files (PDF, docx / xlsx, old doc / xls) and LibreOffice (user, 18 November 2026: works).
- [x] RDP extras (user's request, 17 November 2026): the active panel's folder shared in the session (FreeRDP `/drive:name,folder`; mstsc shares its drive: `drivestoredirect`); **Files (SMB)** in the connection manager opens the same computer over SMB (a saved SMB connection to that server, else one made from the remote desktop). To be tried against real servers.
- [x] Remote desktop in a tab of the main window (user's request, 18 November 2026): Windows through the system's Remote Desktop ActiveX control (MsTscAx in ATL's AtlAxWin, driven by IDispatch without the .NET COM interop; the control, all settings, the password and Connect tried on this machine without a server), Linux through `xfreerdp /parent-window` in the tab's X11 window. Tried against a real server on Windows (user, 18 November 2026: works); Linux (FreeRDP in the tab) still to be tried; macOS still opens the Windows App.
- [x] Connections (user's request, 18 November 2026): each connection's own log (`logs/connections/<name>.log`: connecting, login, server key, session ends, tests, errors with their causes; the Log tab of the editor, "Show the log" with a server's error, the causes in the terminal and the remote desktop tab); what must be filled in is checked field by field (a red * on required fields, the wrong ones framed in red, Save / Connect / Test show the tab of the first problem, a red ! in the tree); the connection manager is a page with a tab like the maximized terminal; a new connection asks for its name first (1 Name › 2 Type › 3 Settings, a name used by no other connection).
- [x] Linux drive names (user's report, 19 November 2026): the drive list showed the mount point (.NET's DriveInfo.VolumeLabel is the mount point on Linux and macOS) in place of the disk's label; labels now only from Windows' volume labels, lsblk's LABEL then PARTLABEL, without lsblk /dev/disk/by-label. To be checked on Linux.
- [x] Settings backups (user's request, 19 November 2026): the last 7 different settings files that loaded are kept in the settings folder's `backups` (no new copy while nothing changed); a damaged settings file is kept as `.corrupt` and the newest backup that loads is restored, with a message at the start. Configuration > Restore settings from a backup lists them (when, connections, Hotlist entries, the one in use, damaged ones) and restores the one chosen with a restart (the current settings kept as a backup first).
- [x] Remote desktop settings (user's request, 19 November 2026): tabs Display / Local resources / Experience; sound quality, microphone, smart cards, connection speed with the visual effects, Windows key combinations, reconnecting by itself (the .rdp file, the control's AdvancedSettings / SecuredSettings, FreeRDP's arguments). Not yet tried with a real server.
- [x] Remote desktop in a tab, its title bar's options (user's request, 19 November 2026): full screen through the control's FullScreen (OnEnterFullScreenMode / OnLeaveFullScreenMode, the session sized to the screen and back; OnRequestContainerMinimize minimizes the window), fit to the tab (SmartSizing switched live), reconnect. Windows only for the first two; not yet tried with a real server. Linux (FreeRDP in the tab): full screen and fitting are hidden (FreeRDP cannot switch them while it runs).
- [x] Remote desktop in a tab (user's request, 18 November 2026): only the panel's drive shared (IMsRdpClientNonScriptable3's DriveCollection, slots from mstscax.dll's type library); the session's end reason from the control's OnDisconnected event (a hand-made IDispatch sink on IMsTscAxEvents; the reason and GetErrorDescription's text; the state is polled only when the events cannot be had); FreeRDP in a tab follows the tab's size (its X11 windows resized, /dynamic-resolution kept). The drive, the events and the reason text were tried with the real control on Windows without a server; the Linux resizing is still to be tried.
- [x] Telnet (telnet://; user's request, 17 November 2026): a tab of the internal terminal (`TelnetTerminal` on the terminal emulation; ECHO / SGA / BINARY taken, TERMINAL-TYPE xterm and NAWS offered, other options refused). Tested against a server on the loopback; to be tried against a real device.

## Session and terminal features (user's request, 21 November 2026)

Features of session managers and terminals that the connection manager lacked, by value. Out of scope: the
built-in X11 server and XDMCP, Mosh, the built-in servers (TFTP, HTTP, SSH; PC link shares), the Cygwin tools.

- [x] The files of an SSH session over SFTP: *Files (SFTP)* in the connection manager and in the title of an SSH tab of
  the terminal (a saved SFTP / SCP connection to the same server, else the session's login as SFTP: key file, agent,
  jump host, proxy and its saved password); opened in the shell's folder when the shell reports it (OSC 7).
- [x] SSH tunnels: local, remote and dynamic (SOCKS) port forwarding, saved, started / stopped by hand or at start (Net > SSH tunnels..., `TunnelService`, `SshTunnelRunner`; tested with a fake runner, to be tried against a real server).
- [x] Import PuTTY sessions (registry) and MobaXterm's `.mxtsessions`; export connections to a file (without passwords)
  and import such a file (`ConnectionImport.Sessions.cs`; the MobaXterm fields follow a reverse-engineered description
  of version 26.3, Telnet / rsh / FTP by host, port and user only: to be tried with real files).
- [x] Reconnect a remote session that ended: already there (an ended SSH / Telnet tab connects again with Enter).
- [x] Log a terminal session's output to a file (the terminal's **Log** button, or every tab by the setting; plain text, `Core/Text/TerminalLog`).
- [x] Find in the terminal's scrollback (Find / Ctrl+Shift+F: marked matches, older / newer, match case).
- [x] Type into several terminal tabs at once (the terminal's *Type in all* button, a check box per tab).
- [x] Saved commands (snippets) sent to the terminal with a click (the terminal's Snippets menu, the list on the Misc. page).
- [x] Shared credentials: one user / password entry used by several connections (Login / Logins... in the connection editor, `SharedCredential`, the password under `credential:<id>`).
- [ ] SSH agent forwarding: not possible with SSH.NET 2026.0.0 (checked 21 November 2026): its channel messages know only session, x11, direct-tcpip and forwarded-tcpip, so the server's `auth-agent@openssh.com` channel cannot be accepted, nor can `auth-agent-req@openssh.com` be sent. Needs a change in SSH.NET (or another SSH library).
- [x] Split terminal: two or four terminals in one tab (the terminal's Split menu: side by side, one above the other, four).
- [x] Monitor bar of an SSH server: CPU, memory, disk and network through commands over SSH (the terminal's Monitor button; Linux /proc, `ServerStats`; tested with recorded output, to be tried against real servers).
- [x] A connection's own terminal look: font, color scheme, tab color (a production server in red) (`TerminalLook`, the editor's terminal tab).
- [x] Network tools: Wake-on-LAN, ping, port scan (Net > Network tools..., `Core/Net/NetworkTools`).
- [x] Highlighting words such as "error" / "warning" in the terminal output (`HighlightRule`, the list on the Misc. page; the real terminal only, the line console stays plain).

## Internal terminal
- [x] Terminal at the bottom of the window via the button at the end of the command line / Ctrl+` (cmd.exe or $SHELL, redirected input/output). Commands are typed after the prompt, inside the output area.
- [x] Real terminal emulation (Windows ConPTY / Linux, macOS pty; VT100 / xterm screen): colors, programs that draw the screen themselves, Ctrl+C signal. When turned off in the settings, the line console is used. The app was tried on Linux (Ubuntu 26.10) and macOS (M5); on macOS job control (Ctrl+Z) may not work because the shell has no controlling terminal.
- [x] Multiple terminal tabs; choice among the installed shells (cmd, PowerShell, pwsh, Git Bash, WSL, $SHELL).
- [x] Keep the terminal height and the open tabs in the settings.
- [x] Maximize / restore (button in the title bar, double click on the title, `nc_MaximizeTerminal`): maximized, the terminal starts where the panels start. cmd.exe is shown as "Command Prompt".

## Tools
- [x] Duplicate files window (Commands > Duplicate files...): search by choosing folders, groups, marking by rule, deleting to the recycle bin / permanently, moving to a folder.
- [x] Folder sizes window (like WinDirStat): tree, extension statistics, treemap; deleting.
- [x] Find files content search: several files read at the same time (local: up to 8, others: 2), the line of the first match under each result (in the file's own encoding), F3 opens the Lister at the match, *Skip binary files*.

### Disk cleanup (user's request, 7 December 2026; the plan in four steps)
- [x] Step 1: the rules of the user's own folders on the three systems (trash, NextCommander's leftovers, browser
  caches, Windows temp / Internet / thumbnail / shader caches, crash dumps and error reports, macOS caches / logs /
  Mail attachments, Linux ~/.cache), the view in place of the other panel, switches kept, caches for good and the
  user's files to the trash (Ctrl+Z), measured again after cleaning.
- [x] Step 2: the system's own space through one administrator / root prompt (the elevated helper gets only rule ids):
  Windows temp, Update downloads, Delivery Optimization, memory dumps, system error reports, Windows.old, the component
  store (DISM), old drivers (`pnputil /enum-drivers`, the newest of each kept, no /force); Linux package caches (apt /
  dnf / pacman), autoremove, old kernels (dnf), the archived journal, disabled snap revisions, /var/crash, rotated logs,
  /var/tmp; macOS /Library/Caches, rotated logs, downloaded updates, Time Machine local snapshots, old DeviceSupport.
  - [ ] To be tried by the user with real rights: the system cleanup on Windows (UAC; DISM, pnputil, Windows.old),
    Linux (pkexec; apt / dnf / pacman, snap, journal) and macOS (snapshots, /Library/Caches).
  - [x] Old drivers could not be deleted even with administrator rights (user's report, 7 December 2026): 13 of the
    15 packages offered on this computer were in use (every version of an extension driver, active together, and an
    older version still installed on its device), and pnputil refuses those. `pnputil /enum-devices /drivers` now
    tells which packages devices use (`ActiveDrivers`, by the lines' shape: any language), and they are never
    offered; of two packages of the same version the one in use stays. Here 2 are left (1.7 GB). Deleting them with
    real rights is still to be tried by the user.
  - [x] Unused Flatpak runtimes (the user's and the system's installation; size not known: flatpak tells it only by
    asking) and pacman's older versions like `paccache -rk2` (the files listed and deleted by the program itself, with
    their .sig), 7 December 2026.
  - [x] Old kernels on apt systems beyond what autoremove lists (`linux.aptkernels`: `dpkg-query`, the running and the
    newest kept with their modules and headers, `apt-get purge`), 7 December 2026.
- [x] Step 3: developer files: node_modules / .next / bin + obj / target / build + .gradle of projects not changed for
  a while (Operation/Disk cleanup: project folders, days), the package caches of NuGet, npm, pnpm, Yarn, pip, Go,
  Homebrew, Gradle, Cargo, Xcode DerivedData and Archives, simulator caches, unavailable simulators, Docker
  (`docker system df` / `system prune --all`).
  - [x] Go's module cache (`go env GOMODCACHE`, removed by `go clean -modcache`) and Python virtual environments
    (.venv / venv with a pyvenv.cfg beside a pyproject.toml, requirements.txt ...), 7 December 2026.
  - [x] CocoaPods (its cache, Pods of old projects), `__pycache__` folders, Android build caches and the system images
    no virtual device uses (the AVDs' config.ini), the caches of older JetBrains IDE versions, 7 December 2026.
  - [ ] To be tried by the user: Docker and the simulators with the real programs (only fakes so far).
- [x] Step 4: large and old files: installers in Downloads older than a number of days, large files of the home folder
  not changed for a long time, iPhone / iPad backups (named by their Info.plist); to the trash, off at first, each item
  with its own switch (Operation/Disk cleanup: the days and the size).
  - [x] The large files from the program's file index when it covers the home folder (`LocalFileIndex.LargeFiles`,
    each file checked on the disk), *Look for copies* (Duplicate files over the home folder from that size, searching
    at once), the item switches kept between runs (2,000 at most) and on the 500 largest items, 7 December 2026.
- [x] By itself (7 December 2026): the safe rules switched on cleaned every day / week / month while the program runs
  (`CleanupAuto`, `MainWindowViewModel.CleanupSchedule.cs`), a strip above the command line with what was freed and
  when the home folder's disk is fuller than a limit (90%).
  - [x] Also while the program is closed (7 December 2026): a launchd agent / systemd user timer / Task Scheduler task
    runs `NextCommander --cleanup` every hour (`CleanupTask`, `Services/CleanupWhileClosed`).
    - [x] A program deleted with the task in place: the task's shell line (`CleanupTask.SelfRemoving`) removes the
      launchd agent / systemd units when the program file is gone; the Windows uninstaller deletes the schtasks task
      (`[UninstallRun]`), 7 December 2026.
    - [x] A portable Windows copy deleted by hand: the task (from XML, `CleanupTask.TaskSchedulerXml`) has an end 30
      days ahead and `DeleteExpiredTaskAfter`; the `--cleanup` runs and the program's starts move the end on when
      fewer than 23 days are left (`CleanupOptions.TaskEnds`), 7 December 2026.
      - [ ] To be tried by the user on Windows: schtasks /XML, the end moved on, the task gone after its end.
    - [ ] To be tried by the user: the task on each system (only fakes in the tests).
- [x] The history (7 December 2026): every cleaning (by hand, by itself, while closed) with its time and the bytes
  freed in `CleanupOptions.History` (30 at most); the view's line of the last one with the last 30 days, *History*.
- [ ] To be tried by the user: the cleanup on Windows and Linux (only macOS and tests so far).
  - [x] Linux, measuring only (10 December 2026, Ubuntu 26.10, nothing deleted): every rule's finding matched the
    system's own tools (Chrome left while it runs, the NuGet caches, disabled snap revisions, no autoremove / old
    kernel / archived journal / rotated logs). Found: `linux.vartmp` took the `systemd-private-*` folders of running
    services (PrivateTmp) when their temp folder had not changed for 30 days; they are left out now.
  - [x] Linux: Docker's rule showed nothing when the user may not use the Docker socket (not in the `docker` group:
    `permission denied`); the row now says so with the command that adds the user to the group
    (`CleanupFinding.Problem`, `CleanupCatalog.DockerPermissionProblem`), 10 December 2026.
  - [x] Linux: the cleanup tried by the user in the program (10 December 2026): it works.
  - [ ] Linux: the systemd user timer (cleaning while the program is closed). Seen on Ubuntu 26.10 (10 December
    2026): the units are in place (`ExecStart` with the self-removing shell line, the program in /opt/nextcommander),
    the timer starts the service every hour and it ends in under a second (the program open, or the weekly cleaning not
    due: the last automatic one 7 December). Still to be seen: a real cleaning while the program is closed (after 14
    December), a `WhileClosed` entry in the history and the strip at the next start.

## Compare and merge (user's request, 25 November 2026)
The plan in phases: [docs/plans/compare-merge.md](plans/compare-merge.md).
- [x] Phase 1, the engine (`Core/Compare`): Myers in linear space (GNU diff's middle snake, divided and conquered, its
  heuristic when a part is too expensive: no more giving up at 10,000 edits), alike lines of a difference side by side
  (`MatchSimilarLines`), options: blank lines, every space, line ends, ignore filters (regex), substitutions; moved lines
  (`DiffLine.MovedTo`), word level in-line differences (`InlineLevel.Word`), `TextDiff.Blocks` / `Hunks`, `DiffMerge`
  (copy differences to the other side), `ThreeWayDiff` (diff3 chunks, merge with conflict markers), `UnifiedDiff`
  (patch written, read, applied with moved hunks found, rejected hunks reported). Tests: `TextDiffTests`.
- [x] Phase 2: the compare window edits both sides in place (`CompareWindow.Merge.cs`: filler lines kept by
  `FillerGuard`, compared again 400 ms after typing with the caret kept, stale results dropped), copies differences
  (Alt+→ / Alt+←, the bar, the margin arrows, all at once), undo / redo of both sides, saves with each file's encoding,
  BOM and line ends (`CompareWindow.Sides.cs`; the format menu of each side), asks on closing, reloads a file changed
  elsewhere, swaps the sides, chooses another file, Find / Go to line. Tests: `CompareMergeTests`.
- [x] Phase 3: compare settings (`Core/Config/CompareSettings`, `AppSettings.CompareOptions`, page Operation/Compare):
  what is ignored, moved lines, alike lines, words / characters, font, line filters and substitutions (`ListEditor`,
  checked as regular expressions), a backup at the first save, an external compare program for two local files; the
  window's switches and its *Compare options* menu change the same settings; `nc_Config <page>` opens a page.
  Tests: `CompareSettingsTests`, `CompareMergeTests`.
- [x] Compare colors in the color themes (user's request, 25 November 2026): keys `Compare.*` (added / removed and their
  marked characters and signs, changed, moved, the current difference, merge conflicts) → `FmCompare*Brush`, the
  design's colors as the defaults in App.axaml; the theme editor's group "Compare and merge"; the windows draw again on
  `ColorThemes.Applied`. Test: `CompareColorsTests`.
- [x] Phase 4: the folder compare is Synchronize directories (the user's choice to merge them, 25 November 2026):
  `SyncOptions.Method` (date and size / content / text with the compare settings: `DirectoryComparer.SameTextAsync`),
  a flat list, presets (`AppSettings.SyncPresets`), the export (`SyncReport` HTML / CSV), the compare window going
  to the next / previous different file (`CompareWindow.Neighbor`, Ctrl+Alt+↓ / ↑) and its saves updating the row
  (`Saved`, `DirectoryComparer.StatusOfAsync`; `SyncDirsView.Compare.cs`). Tests: Core and App `FolderCompareTests`.
- [x] Phase 5: patches and HTML reports in the UI: the compare window's *Save as patch* / *Save as HTML report*
  (`DiffReport`), the folder compare's patch of the different files (new / deleted files with /dev/null, binary ones
  named), `nc_ApplyPatch` (Tools menu; `MainWindowViewModel.Patches.cs`: where each file is (`UnifiedDiff.Candidates`),
  a list with what fits, a preview in the compare window, writing with `TextContent`). Tests: `PatchReportTests`,
  App `PatchTests`.
- [x] Phase 6: 3-way merge (`Core/Compare/ConflictMarkers`: git / diff3 markers found and resolved, a numbered
  merge; `Views/Tools/MergeWindow`: the three files above the result, take left / base / right / both, save in the
  output's format; `nc_MergeFiles` (Tools menu); `IPluginDialogs.ResolveConflictsAsync` and Git's *Conflicts...*
  staging a resolved file). Tests: `ConflictMarkersTests`, App `MergeTests`, `GitActionsTests`.
- All seven phases of the plan are done (25 November 2026).
- [x] Phase 7: hex, picture and document compare (`CompareWindow.Modes.cs`: `CompareMode`; `Core/Compare/HexCompare`
  rows through the same panes, `DocumentText` (OfficeHtml / PDFium text, read-only), `PictureCompareView` +
  `PictureDifference` (SkiaSharp, tolerance, side by side / overlay / difference)). Tests: `HexDocumentCompareTests`,
  App `CompareModesTests`.

## Other
- [x] Multi-volume RAR archives (user's request, 7 December 2026): `name.part1.rar` … and `name.rar` + `name.r00` …
  open as one archive from any volume (`RarVolumes`; SharpCompress reads the volumes as a list, not joined); on a
  server or inside another archive each volume is copied to a temp file. RAR had no tests before: now SharpCompress's
  own test archives (`tests/TestArchives/Rar`, MIT) cover RAR 4 / 5, solid, encrypted files / headers and three sets
  (`RarArchiveTests`). They found that a wrong password for a RAR 4 archive's files was reported as damaged data
  instead of being asked again (fixed: `IsPasswordProblem` takes SharpCompress's `ArchiveOperationException`). Not
  supported: a set whose volumes are encrypted one by one (SharpCompress refuses it).
- [x] Large icons of the thumbnail view on Windows and Linux (done 20 December 2026, user's request): Windows through
  `ThumbnailSources.ShellIcon` (IShellItemImageFactory with SIIGBF_ICONONLY, the worker thread STA; programs, shortcuts
  and icon files by their own path, customized folders (desktop.ini) by theirs), Linux through `Services/Icons/MimeIcons`
  (shared-mime-info's globs2 / icons / generic-icons → icon names → `FreedesktopIconTheme.Find`, now kept by names and
  size). Checked on Windows in a screenshot; Linux tried with made-up mime files only.
- [ ] Distribution through winget, the Microsoft Store, Homebrew and an APT / RPM repository (instead of a Launchpad
  PPA): put off by the user (7 December 2026). Prerequisites (Apple Developer ID + notarization, a Windows code signing
  certificate, Partner Center, license / privacy policy) and the proposed work in `docs/plans/distribution.md`.
- [x] After a delete / rename / paste from Explorer's own right-click menu the panel still showed the old files (user's
  report, 3 December 2026): the shell finishes the operation after the menu returns, and a delete waits on a confirmation
  window that takes the focus. The panel refreshes now and over the next second (quick operations), and again when the
  window gets the focus back, however long the shell's window stays open (`FilePanelView.RefreshAfterShell` +
  `MainWindowViewModel.ShellOperationPending`, consumed in `OnWindowActivatedAsync`).
- [x] Emptying the Recycle Bin got NextCommander quarantined by Trend Micro ("Unauthorized file encryption", user's report,
  3 December 2026): its ransomware guard took the program deleting thousands of files itself for one. Windows'
  PowerShell empties it now (`Clear-RecycleBin`, `WindowsRecycleBin.EmptyCommand`), the shell call in this process only
  without PowerShell. Deleting single items of the trash is still done here. To be tried by the user: empty a full Recycle
  Bin with Trend Micro on; a big delete of the program's own (F8 with thousands of files) may be taken the same way.
- [x] Memory audit (user's request, 3 December 2026), places that could fill the memory: the Windows icons of single
  files (programs, shortcuts, every file with overlay icons) were kept for good (now at most 4,000, the oldest dropped:
  `WindowsShellIconService.MaxFileIcons`); a content search in a file of an archive or a server copied the whole file
  into memory to read it once per encoding, and so did a thumbnail of such a picture (now `Core/Text/SpooledCopy`:
  16 MB in memory, the rest in a temp file deleted on close); merge, patches, the folder compare's patch export, the
  AI's document reading and encode / decode read whole files without a limit (now `Core/Text/LimitedRead`: 64 MB for
  texts, 256 MB to encode, a message instead); the Lister's Office preview read any size (256 MB now) and a file sent to
  LibreOffice from a server or archive whole (now piece by piece); an archive entry of unknown size was kept in memory
  (now a temp file). Checked and bounded already: the thumbnail cache (600), undo (30), finished jobs (100), the
  terminal's scrollback and the line console (400,000 characters), the archive cache (128 MB), the viewers plugin's
  reads, the windows' timers and static events (stopped / left when they close).
- [x] A big Excel workbook in the Lister's Preview took 13 GB and the program stopped answering (user's report, 3 December
  2026): `OfficeHtml` loaded every sheet and the shared strings whole as XML, then showed 500 rows. The sheets are read as
  streams up to the rows shown and only the shared strings those cells use (`ReadSheetCells`, `SharedStrings`; a test
  workbook of 300,000 rows: 382 MB allocated before, now under 200 MB and bounded). Closing the Lister while a document
  is read no longer leaves an unobserved error.
- [x] OpenDocument files and Word documents are read as streams too (6 December 2026): `OfficeHtml.OpenDocument` reads
  content.xml with an `XmlReader` (a text one paragraph at a time, a spreadsheet row by row up to `MaxRows` with the rest
  of each sheet passed over, a presentation page by page), `Word` the body block by block; reading stops where the
  preview is full. A 300,000-row .ods: 116 MB allocated before, under 1 MB now; a 200,000-paragraph .docx: 93 → 49 MB
  (the 4 MB of HTML shown). PowerPoint already read one slide at a time.
- [x] A refresh took the cursor and the marks before the folder was read and put them back after it: moving or marking
  while a (remote, big) folder was read was undone (3 December 2026; found through `AutomationTests`, which failed now and
  then when a run was slow). They are taken when the new list comes in (`PanelViewModel.RefreshAsync`, `PanelRefreshTests`).
- [x] Attachments dragged from a mail program (virtual files: FileGroupDescriptorW + FileContents, which Avalonia 12 gives as
  storage files without a path, but did not take Outlook's) were dropped silently (user's report, 2 December 2026): on
  Windows they are read from the drop's own OLE data object (`Platform/Windows/VirtualFileDrop`: stream, memory block or
  a message's storage as .msg; `Services/DropData` finds the object in Avalonia's drop), elsewhere through Avalonia, and written to
  `%TEMP%/NextCommander/drops/<time>` first (`FilePanelView.SaveVirtualFilesAsync`, folders older than a day removed),
  then copied like files; a refused drag logs the formats it offers. To be tried by the user with Outlook (classic and
  new) and an entry of a ZIP folder in Explorer.
- [x] Check boxes drawn as switches everywhere (`Styles/SwitchTheme.axaml`), and the new tab button as a square button
  like the path row's, with the same background under the mouse (user's request, 2 December 2026).
- [x] Path row by the user's template (2 December 2026): drive box, crumbs with "›", the favorite star, the Locations button, a line, "\" and ".." (order of 3 December 2026); the
  Locations button (an icon; Favorites / Recent / Frequent with a filter) in place of the hotlist and history buttons; the
  free space moved to the status line as a disk chip that opens the drive list. To be looked at by the user before the merge.
- [x] New application icon (dark package) verified on Windows (exe, window, taskbar; the old icon came from Windows' icon cache).
- [x] The taskbar showed Windows' default icon while the window was open (user's report, 28 November 2026): from the one
  256 px PNG Avalonia made a single 171 x 170 icon at 150 %, which the taskbar did not take. Every window now gets the
  .ico with all its sizes on Windows (`App.LoadAppIcon`, a style for every Window): 48 / 24 px at 150 %, measured.
- [x] The taskbar button still lost the icon now and then (user's report, 1 December 2026): Avalonia registers each
  window's class without an icon and answers WM_GETICON only on the UI thread; when Explorer asks again (its button
  made again) while the thread is busy, it falls back to the class icon, finds none and keeps Windows' default. Every
  window's class now gets the program's icon (`Platform/Windows/WindowClassIcon`, from the exe at the window's DPI;
  `App.Initialize` on `WindowOpenedEvent`). Checked: the class icons are set in the built program (the installed one
  had none). To be watched in use.
- [x] Lister (F3): *Search the web* in the right-click menu (user's request, 1 December 2026): Google, Bing, Yandex for
  the selected text (text view, PDF pages, binary / hex view; shown only with a selection), opened in the system's
  browser (`Core/Tools/WebSearch`, `ListerView.WebSearch.cs`). Tests: Core `WebSearchTests`, App `ListerWebSearchTests`.
- [x] The F4 editor made richer (user's request, 1 December 2026; no tabs, by the user's choice): line commands
  (duplicate, delete, move, comment by language, indent), a Text menu (case, sort, unique, reverse, trim, join,
  tabs <-> spaces), view options kept in the settings (wrap, line numbers, whitespace, folding, change markers,
  ruler, tab size, spaces; Configuration > Edit and view > Internal editor), language picker, bracket matching,
  toolbar, clickable status segments, save as (any provider), read-only files, a large-file question with the
  Lister, name.bak backups, change marks against the saved text and compare with saved, JSON / XML / Base64 / URL
  tools, statistics, AI (explain, rewrite, fix, translate with a preview). Tests: Core `LineOperationsTests`,
  `EditorChangesTests`, App `EditorFeaturesTests`, `EditorMenuIconTests`.
- [x] The richer editor tried by the user in the app (folding in big files, Ctrl+/ on a Turkish keyboard, save as to
  a server, the AI rewrite with a real service): it works (user, 1 December 2026).
- [-] Master password lock with Windows Hello / Touch ID — not planned (user's decision, 20 November 2026; it would need a separate Windows-specific build target of the application).
- [x] plocate tried in a real environment (WSL Ubuntu 24.04, plocate 1.1.19): indexed search results match a folder scan. With several masks (`*.bin *.txt`) nothing was returned because plocate combines patterns with AND; each pattern is now a separate query.
- [x] The application's own file index (Settings > Operation > File index): fast search, duplicate files and folder size without Everything / plocate / Spotlight; search in ~1 million files takes 20–80 ms.
- [-] MSIX package: dropped on 15 November 2026 (user's request); the Inno Setup program covers Windows.
- [x] PC link: two NextCommanders over a USB or Ethernet cable or the network (Net > PC link, Net > Share with PC link): shared folders (read-only possible), TLS, pairing code, finding computers on link-local addresses. Tested with a real server and client on loopback.
- [x] PC link: "Allow through the firewall" (Configuration > Operation > PC link) opens the port in Windows Defender Firewall (every network profile) or ufw / firewalld, with administrator rights (19 November 2026: Windows 11 ↔ Ubuntu 26.10 did not find each other; the Windows log showed only its own searches answered, so the other side's searches never reached it).
- [-] PC link over a USB-C to USB-C cable between ordinary (USB 3) ports: such a cable makes no network between two computers (user's report, 19 November 2026); only USB4 / Thunderbolt ports with networking do. The guide says which cables work.
- [ ] PC link: to be tried with two computers on a direct Ethernet cable, a USB-C / Thunderbolt cable and a USB link cable (Windows, Linux, macOS). Over Wi-Fi (the same network) it works (user, 19 November 2026). Windows 11 and Ubuntu 26.10 did not find each other either way (user, 19 November 2026): the search now also goes out on interfaces Linux reports as "unknown" / "dormant", and each search is logged (logs/connections/PC link.log: probes and answers; the sharing side logs the searches it answered); the guide says how to open the ports in ufw / firewalld. To be tried again.
- [-] PC link over a raw USB cable without a network adapter (old "Easy Transfer" cables in their own mode): needs a USB driver of its own; out of scope.
- [x] The .deb package installs and runs on Ubuntu (17 November 2026). Ubuntu's App Center warns about any .deb that does not come from a repository; `sudo apt install ./NextCommander-....deb` does not. Removing the warning would need an APT repository / PPA, Snap or Flatpak.
- [x] The .rpm package installed on a real Fedora system: it works (user, 21 November 2026).
- [ ] Media playback with VLC should be tried in a real environment.
  - [x] Linux (user, 10 December 2026, Ubuntu 26.10, VLC 3.0.24): VLC was never loaded (libvlc.so.5 only; fixed by a
    resolver, `MediaSupport.UseVersionedLinuxLibrary`). Then on Wayland the video opened in VLC's own window, showed
    twice, and closing that window locked the program; an mp3 showed a large empty video area. Now Wayland draws VLC's
    frames in the Lister (`Views/Lister/VideoFrames`: RV32 callbacks into a bitmap, at most 1920 × 1080) and an audio
    file shows its name instead of the video area. mp3 played fine.
  - [x] Tried by the user on Wayland (26.12.454, 10 December 2026): the video plays inside the Lister, no window of
    VLC's own; an mp3 shows its name.
- [x] macOS checked by the user (3 December 2026): the app and its terminal, the application menu, the DMG, Spotlight,
  the folder and Trash icons, the Samsung phone over MTP, reading .dmg images and the trash in a panel all work.
- [x] DMG packaging on a Mac (3 December 2026, macOS 27.2, Apple silicon): `publish.ps1 -Rid osx-arm64` made the .app,
  the zip and a UDZO .dmg (NextCommander.app + an Applications link) that passes `hdiutil verify`; the app inside has
  libmtp / libusb from Homebrew's bottles at `@loader_path` and an ad-hoc signature that `codesign --verify --deep
  --strict` accepts (no Developer ID / notarization without `MACOS_SIGN_IDENTITY` / `MACOS_NOTARY_PROFILE`).
- [x] mdfind (Spotlight) tried on macOS 27.2 (3 December 2026): the query of `SpotlightIndex` finds what the index has;
  Spotlight itself had left 3 of 19 .csproj files of a project out (written by builds), so an index search can miss
  files Spotlight has not indexed (the same holds for Everything / plocate).
- [x] DMG files in the disk image plugin (user's report, 2 December 2026: opening a DMG ended the program with
  "Unrecognized run type 2147483656"): DiscUtils 1.0.91 reads raw, zlib, bzip2, LZFSE and ADC blocks but not LZMA
  (ULMO) nor the zero-fill blocks of type 0 that every uncompressed UDRO image has. `UdifStream` rewrites the block table
  in memory (type 0 → type 2, LZMA → raw blocks in a virtual region unpacked with SharpCompress' xz when read); every
  error opening a disk is now an `IOException` that the panel reports (an `InvalidDataException` ended the program
  too). Tested with images made by hdiutil (UDRO, UDZO, UDBZ, ULFO, ULMO; a file over several blocks).
- [x] System icons of the user folders (documents, downloads ...): tried on Windows and Linux (icon theme, SVG drawn with Svg.Skia; 14 November 2026); the macOS NSWorkspace icon is right too (user, 1 December 2026; `SystemFolderIconsTests` checks the user folders and both trash images on macOS and writes them with `FM_SCREENSHOT_DIR`, 3 December 2026). The Trash's icon on macOS was a plain folder (the icon of ~/.Trash); since 18 November 2026 it is AppKit's NSTrashEmpty / NSTrashFull image (user's report; checked on a Mac by the user, 18 November 2026: right).
- [x] "Show admin shares": in the network view (drive box `\`) the SMB shares of the machines are listed (Windows); when on, admin shares such as C$, ADMIN$ too.
- [x] SMB shares on Linux / macOS: the machine's "SMB" entry in the network view opens the shares with the built-in client.
- [x] Drive lists refresh by themselves when a USB disk, memory card or phone (as a disk) is plugged in or removed, or a network drive is mapped (`IPlatformService.WatchDrives`, `DriveWatcher`: a cheap signature read every second; Windows: drive letters and media in removable drives, Linux: `/proc/self/mounts` + `/sys/block`, macOS: mount points). A panel on a removed drive goes to the nearest existing folder or home. Tried on Windows (tests) and on Linux with real devices (14 November 2026); on macOS by the user (5 December 2026): works.
- [x] Phones, cameras and players over MTP / PTP as drives (`DriveKind.Phone`). Windows: the system's WPD API through source-generated COM (`Platform/Windows/Wpd`), provider `mtp://<device>/<storage>/...` (`Platform/Mtp/MtpFileSystemProvider`): list, read, write (collected first: MTP needs the size up front), new folder, rename, delete; a move to another folder is copy + delete; file times can only be given with the upload. Linux: the folders gvfs mounts (`$XDG_RUNTIME_DIR/gvfs/mtp:host=...`, `gphoto2:`). Tested with a fake device and the WPD value objects; tried with a real phone on Windows (incl. the phone's Explorer icon and right-click menu) and Linux (14 November 2026).
- [x] MTP on macOS (the system has no MTP) and on Linux desktops without gvfs (KDE uses kio-mtp, no folders): through libmtp (`Platform/Mtp/LibMtp`), loaded when it is installed; the deb / rpm recommend it; `publish.ps1` puts Homebrew's bottles into the .app on any system (`build/macos/bundle_libmtp.py`, 17 November 2026).
- [x] MTP through libmtp works with a real phone on Ubuntu (17 November 2026).
- [x] MTP through libmtp works on macOS (3 December 2026, Apple silicon, macOS 27.2, Samsung phone, the libmtp inside
  the 26.12.111 app): `MtpDeviceTests` (a real device with `FM_TEST_MTP=1`, `FM_LIBMTP` = the app's copy) lists the
  storage, writes / reads 3 MB byte for byte (~170 / ~110 ms), renames and deletes; in the app the phone opened, also
  after unplugging and plugging in again, with ptpcamerad running: the app held the MTP interface (`UsbExclusiveOwner`
  in ioreg), no error in the log. Yesterday's "The device could not be opened" did not come back.
- [ ] MTP still to be tried on an Intel Mac, with a camera, and on a company Mac whose device control may block USB
  devices.
- [x] Right click on a drive (drive buttons, drive list, Computer view): the system's menu of the drive (Windows: Explorer's; the Recycle Bin, Computer and Network entries too). Drive list and Computer view: the label or the kind of the drive ("Local Disk"), the drives' system icons in the Computer view.
- [x] Trash / Recycle Bin in a panel (`trash:///`, `Platform/Trash`): Windows `$Recycle.Bin\<SID>` (`$I` / `$R` pairs), Linux freedesktop.org trash (home and `.Trash-<uid>` of volumes), macOS `~/.Trash` (no put back). Restore, copy / move out, delete for good, empty (`nc_RestoreFromTrash`, `nc_EmptyTrash`). Tested with folder layouts; tried on Linux and macOS (14 November 2026).
- [x] Drive box without "My Documents" (a drive bar shortcut instead); Computer view ordered: drive letters, external disks, phones, the trash; the trash button of the drive bar is an option (Configuration > Layout); system icons for every drive box entry (Windows shell incl. Recycle Bin / This PC / Network / phones by their shell name, Linux icon theme, macOS Finder). Tried on Windows, Linux and macOS, with a phone too (14 November 2026).
- [x] Trash: the original location of deleted items as a column ("Original location", `TrashColumns`): the trash gets its own view mode by itself unless a view mode of the user matches it.
- [x] MTP: free space of the phone's storages in the footer (WPD storage capacity, `IVolumeSpaceProvider`); a phone folder shown in a panel is read again every 3 s (ids only) and the panel refreshes when files come or go (Configuration > Refresh: removable drives). To be tried with a real phone.

## Previous versions and OCR (user's request, 19 December 2026): what is left
- [x] APFS local snapshots (20 December 2026): `Platform/Versions/MacLocalSnapshots` lists them without rights, asks, then one
  script run with the administrator's password mounts each read-only, copies the file out into a temp folder and unmounts
  it again (folders too since 20 December 2026, up to 2 GB by du). Tested with a made-up list and script runner; not tried with real snapshots.
- [x] Previous versions of SMB shares (20 December 2026): FSCTL_SRV_ENUMERATE_SNAPSHOTS on the share's root, the files read at
  "/share/@GMT-…/path" (`SmbSnapshots`, `IPreviousVersionsSupport`); a server refusing the token as a path gets the same
  name with a TWrp create context (`SmbTimeWarp`: SMBLibrary sends none itself, so the CREATE goes through its private send
  and internal wait by reflection; a test fails when an update renames them). Not tried against a real server (impacket's
  test server has no snapshots).
- Time Machine and the Windows shadow copies were not tried on a real backup (this Mac has no Time Machine disk).
- Windows' own OCR (Windows.Media.Ocr) goes through Windows PowerShell 5.1; since 20 December 2026 one PowerShell serves
  every picture (a line protocol, ended after 2 minutes without a picture), so only the first picture waits for its start.
  Tested with a made-up server; not tried on a real Windows.
- The Trash: Put Back is still impossible on macOS (Finder keeps the original places privately).

## Windows and Linux additions (user's request, 19 December 2026): what is left
Written on a Mac and tested with made-up programs only; each needs a try on a real Windows / Linux:
- KDE tags (`user.xdg.tags`): tried with a fake attribute store; Dolphin reading what the program wrote is not checked.
  KDE's comments (`user.xdg.comment`) are not used (comments stay in descript.ion).
- Btrfs (Snapper) / ZFS / Timeshift snapshots as previous versions; Snapper's are often readable by root only.
- OneDrive's "Always keep on this device" / "Free up space" (`attrib +P -U` / `-P +U`).
- "Who is using it?": Windows' Restart Manager, Linux /proc (only the user's own processes without root).
- Create link: Windows needs Developer Mode or administrator rights for symbolic links (junctions work without).
- The job-ended notification: Windows' balloon through Shell_NotifyIcon (not a toast with the app's identity), Linux
  notify-send / gdbus.
- Locked BitLocker (the shell's unlock-bde verb) and LUKS (udisksctl unlock) drives; a locked drive is drawn with a padlock in
  the drive lists since 20 December 2026 (`DriveIconConverter.ItemGlyph` / `GlyphKeyOf`; Windows' shell icon has its own).
- NextCommander as the Linux file manager (org.freedesktop.FileManager1 through Tmds.DBus.Protocol, xdg-mime, Dolphin's
  service menu, a Nautilus script); the bus part has no automatic test (no session bus in the tests).
- Extra programs: winget / apt-get / dnf / zypper / pacman / Homebrew package names may need corrections per release.
- Windows' share window (the shell verb Windows.ModernShare): items of several folders (a search result, a pool) are gathered
  into a temp folder first since 20 December 2026 (`ShareGathering`: files hard-linked, else copied; folders copied).
- The system's content index in Find files: Windows Search (ADODB through Windows PowerShell), LocalSearch / Tracker,
  Baloo, Spotlight; only whole words / word starts, only what the system indexes.

## Clipboard history, quick open, PDF tools, encryption, session restore (user's request, 19 December 2026): what is left
- Encryption was tested with made-up age / gpg programs only (neither is installed on this Mac); a real round trip with
  age 1.x and GnuPG 2.4 is still to be tried, also on Windows and Linux.
- The clipboard history takes what other programs copy since 20 December 2026 (user's request): `Services/ClipboardWatcher`
  (a change number once a second from `Platform/ClipboardChanges`: Windows' sequence number, macOS' changeCount;
  Linux compares the formats and text every 2 s), concealed copies left out (`ClipboardPrivacy`), setting
  `ClipboardWatchOthers`. Left: tried on Windows only; on Wayland the clipboard may be readable only while the window
  has the focus (then a copy made meanwhile is seen at the next look while focused); files cut in other programs are pasted as
  a move since 20 December 2026 (`FileClipboard.CutByOtherProgramAsync`: Explorer's Preferred DropEffect, GNOME's
  x-special/gnome-copied-files, KDE's application/x-kde-cutselection; macOS has no cut of files), not tried on Linux.
- Quick open without the program's own file index falls back to the system's index under the home folder (2,000 at most).
- PDF tools: done 20 December 2026 (user's request): the page picker (`Views/Dialogs/PdfPagesDialog`: thumbnails of the
  first chosen PDF, clicks / Shift ranges / Ctrl+A, the box "1-3, 7" kept in step, the turn chosen in it) for split /
  rotate / delete pages, and protected PDFs (the password asked by `MainWindowViewModel.UnlockPdfsAsync`, again when
  wrong; `PdfJob.Passwords`; PDFium saves an edited copy with the original's security, so a protected split part is
  the original with the other pages taken out; a merge has none). With several PDFs the picker's file box shows the
  pages of any of them (`PdfPagesRequest.FileNames` / `OpenFile`), and the Gallery asks a protected PDF's password
  (`GalleryRequest.AskPassword`, kept while it is open); both since 20 December 2026.
- The session restore takes every job kind back since 20 December 2026 (user's request; `MainWindowViewModel.SessionJobs.cs`
  `DescribeJob` / `RebuildJobAsync`: pack, delete, secure delete, permissions, attributes, downloads, multi-rename (the
  renames not done), checksums, encode, split / combine, test archives, PDF, convert to PDF, encryption, pictures;
  passwords asked again, deleting for good confirmed once); copies to SFTP / FTP / SMB continue (`IResumableWrites`)
  and a target already whole is not copied again. Music tags, tool installs and backups (run again
  through their definition) are kept, and the picture tool's description / date shift too, since 20 December 2026;
  Synchronize runs outside the queue, from its own window, and is not kept; resuming on real servers not
  tried (`tests/servers` with FM_TEST_*).
- [x] Three tests written on a Mac failed on Windows (20 December 2026): `RenameRegexTests` showed a real bug, the
  multi-rename's regex without case did not match "img" to "IMG" under a Turkish culture (ı): `RenameRegex.OptionsFor`
  adds `CultureInvariant`, a test runs under tr-TR; `XdgTagsTests` and `LinuxPackageInstallTests` used "/home" / "/tmp"
  paths that Windows writes as "C:\..." (now `Path.GetFullPath`). Meanwhile a test failing in 1 ms: `UiFixture.Dispose`
  called the dispatcher also for tests that opened no window (plain `[Fact]`s of classes with a fixture); it does so
  only when a window was opened now.

## Improvements of 20 December 2026: what is left
- The Services item "Open in NextCommander" and the Dock menu are not tried in a real session yet (macOS may need `/System/Library/CoreServices/pbs -update` once, and the item can be off in System Settings > Keyboard > Services).
- A resumed copy goes to local targets and, since 20 December 2026, to SFTP / FTP / SMB (`IResumableWrites`).
- Cryptomator vaults are not yet opened in the real Cryptomator (nor a vault of it opened here); a non-ASCII password's normalization is unconfirmed.
- iPhone / iPad: not yet tried with a real device, nor on Linux / Windows; the bundled libraries need macOS 15+.
- Delta copy over SSH: not tried on Linux or with rsync 3 as the local side, nor through jump hosts; pausing a job stops a running rsync with SIGSTOP until it goes on (since 20 December 2026, not tried with a real server); `tests/servers/sftp_server.py` answers exec requests with "not found" (127) since 20 December 2026, so the rsync check falls back at once.
- Multi-rename: the "Leading number → three digits" preset keeps each file's own number since 20 December 2026 (`${1:000}` pads a group with zeros in the replacement).
- Undo history: only tried headless; copy steps list files, moved folders and the folders a copy made; a multi-step undo shows its progress in the strip with Stop since 20 December 2026 (it stops after the operation underway).
- Convert to PDF: a real conversion runs in the tests with LibreOffice installed (20 December 2026), Windows / Linux untried; a PDF written over on a server is kept as a local copy and written back by undo, and the dialog's choices are settings (`ConvertToPdfTarget` / `ConvertToPdfExisting`), both since 20 December 2026.
- Quick Look: the real panel not tried in a real window (the NSApp controller methods, arrow keys / Space / Esc in the panel, Cmd+Y while the panel is key); it follows the active panel, also after Tab to the other one (since 20 December 2026).
- Compare archives: the CRC shortcut not tried with 7z; the compare window refuses saving to a read-only side and says why (since 20 December 2026); an archive entry against a file of this computer reads only the local file, for its CRC (since 20 December 2026).
- Large folders (100,000 files, 20 December 2026): Debug Ctrl+R 2.1 → 0.67 s (the rows of unchanged entries kept). Release: navigation until shown 2.1 → 0.75 s (Finder's / KDE's tags read in the background after the rows are shown, `PanelViewModel.StartTagColors`: they were 1.55 s of it), listing 0.4 s, sorts 0.07-0.15 s, quick filter 0.06-0.1 s, Ctrl+R 0.54 s and a watched new file 0.77 s (both mostly the listing itself, read again whole), 681 bytes per row. A watched local change is patched by the changed names (`INamedChangesWatch`, `PanelViewModel.PatchFromWatchAsync`; more than 500 names or an overflow reads the folder again), and a tagged row keeps the color of the folder's last read tags while they are read again (since 20 December 2026; not measured again). A tag changed in Finder shows at once: the attribute change raises the watcher's Changed (checked on macOS 20 December 2026) and the patched entry's tags are read again.
- Backup jobs: not tried in a real window, against a remote target or with a real schedule; with versions off, the version folders made before go after 30 days (`BackupPlanner.LeftoverVersionDays`, 20 December 2026).
- Folder sizes: a deep change by another program can show an old size up to 10 min; folders the index excludes are not counted; not tried in a real window or on Windows / Linux.
- SSH key manager: Install not tried against a real server; not tried on Windows; Use the key forgets the saved password by a switch (on by default) and Change passphrase is off for a .ppk with a tip naming PuTTYgen (since 20 December 2026).
- Tests of this batch not run after the user stopped them (20 December 2026): the panel / sort / filter / tag tests after the tag cache, the large-folder benchmark's "after" numbers.
- Folder notes: not looked at in a real window (the strip, the grip, links and relative pictures in the HtmlPanel); long lines of a text note wrap (since 20 December 2026); new notes in any writable place (written through its provider since 20 December 2026); fold state and height shared by all panels on purpose; .md and .markdown are Markdown, README.markdown is found too.
- Rename presets: MP4 / Ogg tags untested; PDF XMP titles also in Flate-compressed metadata streams and old .doc / .xls / .ppt titles from their summary information (`PropertySets`) since 20 December 2026; a non-seekable remote file copied whole to read its tags; the preview made again once, not step by step.
- Job queue: devices not tried with real external / network disks or on Windows / Linux; pack, pictures, convert to PDF, secure delete, attributes, permissions, encode, checksums, encryption, personal data, PDF, backups and split / combine name their places, other jobs run alone; the F2 window raises / lowers a waiting job (▲ / ▼, Ctrl+↑ / Ctrl+↓) (since 20 December 2026); the default is now 2 jobs at a time.
- Remote search: not tried against a real server, GNU find only against expected strings, BusyBox not at all; grep finds UTF-8 only (UTF-16 files are not found on the server); GNU grep gives the line of each match it decided (written to the error output, shown when the search ends, since 20 December 2026), other greps none; the server's own errors are shown as it wrote them.
- Gallery: not tried in a real window (full screen on macOS, VLC video, PDFs, wheel, strip clicks); the undo through the trash store on Windows / Linux untested; files of servers are deleted after a question with a local copy for Ctrl+Z (up to 2 GB) and turned through a temp copy, archives refused as read-only; a JPEG without an orientation value gets a small EXIF segment holding one (since 20 December 2026).
- Git badges: not looked at in a real window (badge size over Finder icons, the chip in both themes and the macOS look); the Linux repository watcher only for repositories of up to 1,500 folders (inotify watches each); tool tips in the brief / thumbnail views too (since 20 December 2026).

## User's report (19 December 2026): the drive change did not open the other panel's folder
- [x] The first change to a drive opens the other panel's folder when it is on that drive (since 16 December 2026), but
  it compared the other panel's drive entry: on macOS / Linux the home folder is an entry of its own ("~"), so a panel
  in ~/Documents did not count for the system disk and the root opened. Now by the path (`PanelViewModel.IsOnDrive`);
  a drive's root folder without its closing separator also has its drive (`SyncDriveSelection`, `IsUnder`), so the
  last folder used there is remembered. The drive change tests waited without asserting (`WaitUntilAsync` does not
  fail); they assert now.
- [ ] To be tried by the user on macOS: one panel in ~/Documents, the other choosing Macintosh HD.

## User's request (8 December 2026): each folder remembers its view
- [x] Sorting, view mode, grouping and the column widths dragged in the full view are kept per folder
  (`Core/Config/FolderViews.cs`: `FolderViewStore` in folderviews.json, case-insensitive local keys on Windows / macOS,
  5,000 folders least recently used out); a folder without one shows the defaults, a tab's first folder keeps the
  tab's saved view (`PanelViewModel.FolderViews.cs`, `FilePanelView.FolderViews.cs`: widths read at a header press and
  at the release). Setting `RememberFolderViews` (Operation, Navigation) with the count and Forget all;
  `nc_ForgetFolderView` (Show menu).
- [x] The name column's own width was not kept (user's report, 8 December 2026): while it fills the width its star
  width stays 1 when its edge is dragged, only its drawn width changes. Now its drawn width is kept as a fixed width
  for the folder when no fixed column changed in the drag (a fixed column dragged: the name column keeps filling).

## User's request (9 December 2026): group headers like Explorer's
- [x] Show > Group by drawn like Explorer's in the full and the brief view (`Controls/GroupHeaderDrawing`): no filled
  header, the title (panel font + 2 pt, accent color) with "(count)", a thin line to the right edge and a vector chevron
  on the left; in the full view the header row has `DetailListControl.GroupGap` of space above it (rows have two
  heights now: header indices kept in a sorted array, `RowTop` / `IndexAtOffset` by binary search, so hit testing,
  scrolling and the rubber band stay O(log n)). A click on the chevron (or Left / Right / Enter on the header) folds
  and opens the group; a plain click on the rest selects the group's files (marks elsewhere go; Ctrl+click adds /
  removes them, Shift+click a range; a folded group's marks are kept by `PanelViewModel.SelectGroup`). A double click
  or single-click open no longer folds a group by itself. The thumbnail view does not draw group headers specially.
  Tests: `GroupHeaderTests`, `PanelToolsTests`.

## User's request (9 December 2026): extra columns and grouping by any column
- [x] A right click on the full view's header shows Created, Modified, Kind, Version, Comment and Tags in the folder
  (kept per folder with its view) and groups by the column under the pointer; Show > Group by lists every column the
  panel shows (size ranges, extensions, tag combinations, date groups for date columns, any other value). Plan:
  `docs/plans/folder-columns-grouping.md`. Tests: `FolderViewStoreTests`, `ColumnsAndPluginTests`, `FolderViewTests`,
  `GroupHeaderTests`.
- [ ] To be tried by the user: the Version column on Windows (exe / dll) and with real macOS apps.

## User's report (8 December 2026): Linux, dragging files out does nothing
- [x] Ubuntu 26.10, Wayland session: a drag from a panel to Nautilus / the desktop did nothing. Avalonia's platform
  detection always takes X11, so the program ran through XWayland, and GNOME did not pass its XDND drag on to native
  Wayland programs. The native Wayland backend (Avalonia.Wayland, `wl_data_device.start_drag`, `text/uri-list`, copy /
  move) is now a setting, off by default: `AppSettings.UseWayland` (Operation, Main program; Linux only), or
  `FM_WAYLAND=1` / `0`; read before the window (`SettingsStore.PeekBool`), `UseWaylandWithFallback` falls back to X11
  without a compositor (`Services/LinuxBackend`, the backend in the log). Under Wayland, RDP sessions open in
  FreeRDP's own window (`RemoteDesktopLauncher.WindowsAreX11`) and the window cannot restore its position. Drags out on
  Linux are logged (formats, result) and no longer offer the paths as text besides the files.
- [x] Tried by the user on Ubuntu 26.10 (10 December 2026): through X11 every drag to Nautilus ended "None"; with
  `FM_WAYLAND=1` the drag ended "Copy" and the file arrived. Wayland is now the default in a Wayland session (settings
  version 14 turns it on for older files; the setting turns it off).

## User's report (10 December 2026): Linux Wayland, one delete opened the question 300 times
- [x] A Shift+Del opened the delete question over 300 times, and after the deleting one more question said the files
  were not found. Cause: Avalonia.Wayland's key repeat is a timer of the window that got the key, stopped only by the
  key's release in that window; the release went to the question, so the main window kept getting Shift+Del. The
  repeat is now stopped when a window loses the activation (Avalonia's own `StopKeyRepeat`, reached by reflection) and a
  key reaching a window that is not active is dropped (`LinuxBackend.GuardKeyRepeat`, `DropRepeatOfInactive`).
- [x] Tried by the user on Ubuntu 26.10 (Wayland, 26.12.444): one question each time. The log's "cannot be stopped"
  warning came from a dialog closing (its surface gone, nothing repeating): a missing surface is no failure now, and a
  dropped repeat is logged ("A key repeating into an inactive window was dropped").
- [x] Reported to Avalonia by the user (10 December 2026): https://github.com/AvaloniaUI/Avalonia/issues/23185
  (OnKeyboardLeave should stop the key repeat).
- [ ] Once Avalonia fixes it (a release with the fix): remove `LinuxBackend.GuardKeyRepeat` / `StopKeyRepeat` and
  `WaylandKeyRepeatTests`.

## User's report (23 November 2026)
- [x] Right button selection: held and dragged over the rows, it marks (or, started on a marked file, unmarks) every row
  passed, the cursor following (`FilePanelView.OnRightPaintMoved`); moving off the first row means no context menu.
- [x] A folder that may not be listed but is a link (Windows' compatibility junctions such as "Application Data" in
  ProgramData, which deny listing to everyone) opens its target folder instead of `<Read error!>`
  (`PanelViewModel.ReadableLinkTarget`).
- [x] Duplicate files by content: the sizes, then 4 KB at the start, middle and end of each file (small files read
  whole), then the whole file through BLAKE3 for those still alike; a few files read at a time. Before: the first
  64 KB, then the whole file through SHA-256, one file at a time.
- [x] Sorting by name: files by the name before the extension first ("deneme1.txt" before "deneme1 - Copy.txt").
- [x] Multi-Rename: the placeholder "[N] name" (was "[N] ad", Turkish in the English interface); the letter case
  buttons gave the case chosen before (the button checked first counted, the old one is unchecked only after the event).
- [x] Docker: a `DOCKER_HOST` left behind by another tool (Rancher Desktop's `tcp://localhost:2375`) overrides Docker
  Desktop's context and every command failed with "Docker is not running"; the plugin now runs the command again
  without it, and the message names DOCKER_HOST when it still fails. The installed program (18 November 2026) has no
  Docker plugin yet: it needs a new setup.
- [x] Tried by the user in the app: right button drag with the selection mode on, C:\ProgramData\Application Data,
  duplicates in C:\Windows: they work (user, 1 December 2026). Docker with Docker Desktop works (user, 24 November 2026).

## User's report (24 November 2026): macOS, the program does not open
- [x] A second start that handed its arguments to a running instance ended silently even when that instance's window
  hung or was gone (the pipe listener answers from the thread pool): the running instance now answers once its window
  has shown them (shown again when hidden), and without an answer within 15 s the new start opens its own window.
  Each hand-over is written to logs/start.log (`SingleInstance.TrySend` / `ListenAsync`, `Program.Note`).
- [x] The program opens on the Mac with a new build (user, 1 December 2026). Should it stop opening again: the output
  of starting `NextCommander.app/Contents/MacOS/NextCommander` from Terminal, `pgrep -lf NextCommander`,
  ~/Library/Logs/NextCommander/crash.log and ~/Library/Logs/DiagnosticReports (a signature problem leaves its report
  there, not in the program's log).

- [x] macOS, Samsung phone (24 November 2026): "The device is not connected: SAMSUNG Android" while the phone was in
  the drive list. libmtp searched only when the USB devices changed and kept what it found; a phone coming back under
  a new USB address (file transfer just allowed) was not ready at that one search. Now libmtp searches again every 2 s
  for 15 s after a USB change, and opening a device the last search missed searches once more
  (`LibMtpDeviceSource.Settle`, `IMtpDeviceSource.Rescan`). To be tried on the Mac.

- [x] Undo asks with what it will do (24 November 2026): every undo step has its plan (`UndoStep.Plan`: copies removed
  or to the Recycle Bin, items going back where, names back, folders deleted if empty, replaced files that cannot come
  back), shown before it runs (`MainWindowViewModel.UndoQuestion`); Edit > Delete securely... right below Delete
  permanently (user's request).

## Disc images (user's request, 21 November 2026)
- [x] ISO files open like an archive in a panel (Enter on an .iso): browse, view, copy out, search inside, compare,
  checksum; read-only. Read with DiscUtils (MIT; `Vfs.Archive/DiscImage`): UDF when the image has it (DVD / Blu-ray),
  else ISO 9660 with Joliet names. Tested with images built by DiscUtils' CDBuilder; to be tried with real CD, DVD and
  Blu-ray images (Rock Ridge names of Linux images, hybrid ISO / UDF images).
- [x] Packing into a new .iso (the pack dialog's ISO: ISO 9660 + Joliet with DiscUtils' CDBuilder; files up to 4 GB).
- [x] Mounting an image through the system (Files > Archive > Mount / Unmount disc image: Windows Mount-DiskImage,
  Linux udisks, macOS hdiutil; `Platform/DiskImages`). Tried on Windows with a real mount (`FM_TEST_MOUNT=1`); the
  Linux and macOS commands are tested with recorded output; Linux: a real mount with `FM_TEST_MOUNT=1` passes (10 December
  2026, Ubuntu 26.10: udisksctl loop-setup / mount, the file read, unmounted and the loop device gone; a real hybrid
  ISO not tried yet). macOS: a real mount with
  `FM_TEST_MOUNT=1` passes (3 December 2026, macOS 27.2: hdiutil attach, the file read, detached again). Unmount also
  works from the image's own drive, where mounting leaves the panel (user's report and check, 3 December 2026): the
  panel goes back to the image file first.
- [x] Other images DiscUtils reads: VHD / VHDX / VMDK / VDI / DMG as the disk image plugin (read-only, 22 November 2026); Windows mounts .vhd / .vhdx.
- [x] Disk image plugin and Windows mounting of .vhd / .vhdx (consent dialog, drive letters): tried by the user with
  real disks (28 November 2026): they work. Tested with disks made by DiscUtils too.
- [x] macOS: Enter on a .dmg mounts it like Finder (seen in Finder's sidebar) and opens its volume with the cursor on
  its app; Ctrl+PgDn still browses it without mounting. Files > Archive > Install application (`nc_InstallApp`; also
  the file list menu on a .dmg / app / .pkg): the app copied into /Applications (~/Applications when not writable) with
  ditto, the same app there replaced after a question (the old one to the trash), a .pkg opened in Apple's Installer,
  then Unmount (and trash the image) / Keep (user's request, 5 December 2026). Tested with a real .dmg made by
  hdiutil create (mount, install, replace, unmount). Since the same day the right click's Install... opens an install
  window like Finder's image window (the app's icon, an arrow, Applications; drag or Install, progress, the Replace
  question in the window, Open / Show in folder, eject and trash switches; screenshots with `FM_SCREENSHOT_DIR`).
- [x] macOS 27 deprecates hdiutil (5 December 2026): the release .dmg (`build/publish.ps1`) and the test images are
  made with `diskutil image create from` where the system has it (an APFS volume), else hdiutil; the warning it
  prints is left out of mount errors. The plugin's DMG test keeps hdiutil (HFS+: DiscUtils does not read APFS).
- [x] macOS: Eject from the panel (user's request, 5 December 2026): the file list's right click (the volume under the
  cursor or the panel's), the drive buttons' and the drive box's menu, Files > Archive; `diskutil eject`, `diskutil
  unmount` for network shares (`Platform/MacOS/MacVolumes`). Tested with a real disk image; the drive button's menu
  tried by the user (5 December 2026): works.
- [ ] Mounting at run time still uses hdiutil (attach / info / detach / imageinfo / isencrypted, the license answer
  on its input): `diskutil image` has no list of attached images and no license step. Move over when Apple removes
  hdiutil or `diskutil image` gains them.
- [x] macOS .dmg: a license agreement and an encrypted image tried with real images (7 December 2026,
  `DmgMountTests.Real_encrypted_and_licensed_images_mount` with `FM_TEST_MOUNT=1`: hdiutil create + udifrez). It found
  two faults: `imageinfo` of an encrypted image waited for the password (now `-stdinpass` there too), and the password
  ended by a new line before the license's answer was refused (hdiutil reads it up to a NUL); a wrong password is
  asked again (three times).

## Shipped plugins (22 November 2026)
- [x] Plugin settings drawn by the program (`IConfigurablePlugin`): **Configure...** in the plugins window tried by
  the user on Windows (22 November 2026).
- [x] Secret settings (`PluginSettingKind.Secret`, password store): the GitHub / GitLab repositories plugin keeps its
  access tokens as secrets (25 November 2026).
- [x] GitHub / GitLab repositories plugin: tokens typed in the settings and used, tried by the user in the app
  (28 November 2026): they work.
- [x] GitHub / GitLab repositories plugin: a private repository, a self-hosted server, Open in browser and Clone on
  Linux / macOS tried by the user (28 November 2026): they work.
- [x] Docker: volumes tried by the user on Windows (22 November 2026). Containers, files in and out, a stopped
  container (read-only through docker cp) and the container menu are tested against a real Docker (`FM_TEST_DOCKER=1`).
- [x] Docker: the container menu (start / stop / restart / pause / resume) and a stopped container tried by the user
  in the app (24 November 2026): they work.
- [x] Viewers: CSV / TSV table, JSON tree and programs (.exe / .dll) tried by the user on Windows (22 November 2026).
- [x] Viewers: XML / YAML trees, .eml / .msg, .epub, .ipynb, certificates, fonts, .vcf / .ics and the other shipped
  plugins tried by the user in the app (28 November 2026): they work.
- [ ] Kubernetes plugin to be tried in the app with a real cluster (contexts, namespaces, pods, files in and out, logs,
  describe, delete, rollout restart). Tested with a fake kubectl (a real pod with `FM_TEST_K8S=1`).
- [x] SQLite plugin with real databases: user's report (28 November 2026): in a table's folder the data seemed
  missing; the CSV / JSON were listed with size 0 (made only when read), now with their real sizes, counted once
  per database time (`Sizes`, up to `SizedRowsLimit` rows). Tried again by the user: the rows come.

## Performance (user's request, 30 November 2026)

Measured with 20,000 local files (`FM_PERF_FILES=20000`, `Phase1Tests.Local_folder_timings`) and the start's steps
(`FM_STARTUP_TIMING=<file>`, a published ReadyToRun build in portable mode).

- [x] Folder lists: the link target read only for reparse points (listing 3.2 s → 0.15 s), the sort without new strings
  (`ISpanComparer`), the grid's rows kept between lists (`RowList`: ~250 ms per listing → a few ms), the sorted order
  kept while the entries and the order stay, the quick filter of big lists after a pause, watched refreshes one at a
  time with at most 2 s of waiting, free space and folder sizes off the UI thread.
- [x] Start: hidden tabs listed when first shown, the language without parsing every file, the settings' JSON metadata
  made at build time (106 → 34 ms).
- [x] The grid's first rows, the icon part: drawn by one control (`Controls/FileIconControl`: type or system icon, link
  mark, hidden "!") instead of a Panel with a Path, an Image, a PathIcon and a TextBlock; pixel for pixel the same
  (compared on screenshots, also with a junction and system icons). The start's two listed panels (published, ReadyToRun,
  median of 8 starts): 866 → 798 ms. 1 December 2026.
- [x] The grid's first rows, the rest: the full view is drawn by the program itself (`Controls/DetailListControl`, like the
  brief view; the DataGrid and `RowList` are gone from the file panel, 9 December 2026; plan and decisions:
  `docs/plans/detail-list.md`). 20,000 local files, `Local_folder_timings`, a drawn frame of the full view 8-12 ms
  (brief 6-9 ms, thumbnails 6-10 ms), the UI jobs after a rebuild of the full view 7-14 ms, bind-through of `Items`
  directly (no row copies); 3,000 files, one frame 12 ms (headless software drawing). The DataGrid package and its theme stay
  for the Lister's table viewer (Viewers plugin).
- [x] The main window's XAML (6 December 2026, measured on an M-series Mac, published, median of 8 starts): 85 → 72 ms.
  Each side made a second file panel for a split that is mostly never used; it is made when the side is first split
  (`PanelSideView.FilePanel2`, `PanelCreated`, `MainWindow.WirePanel`). What is left, measured: the main menu's 243
  items ~12 ms (making them when a menu first opens would touch everything that walks the menu: the hotkeys' gestures,
  page availability, macros, scripts, translations, the tests), the function keys / command line / drive bar ~20 ms,
  each side ~10 ms. The run-time compiler is not the cause (a few methods, ~1 ms: the timing file now shows it). Before
  the XAML, `Window`'s own constructor (the native window) takes ~55 ms; after it the first layout and drawing ~110 ms.
- [x] The main menu's items made after the first frame (7 December 2026): `Views/MainMenuItems.axaml` holds every
  top menu's items but Start; the window's top menus hold a placeholder until `MainWindow.EnsureMenus` moves them in
  (posted at background priority from `Opened`, or at once when a menu opens, when its icons are set, or when
  something walks the menu: `RunsOnThisPage`, `CommandCategories`, the page availability, `Menus` for the named ones).
- [x] The menu icons (55-75 ms at the start) are set when each top menu first opens (`MainWindow.EnsureMenuIcons`;
  a settings change clears them and they are set again at the next opening). 1 December 2026.
- [x] The drive list: read once for both sides (it was read per side); on Windows the letters come first
  (`IPlatformService.GetDriveLetters`, with the last list's labels and sizes, `WithKnownDetails`) and the full list
  (labels, free space, phones, ADB) from a worker (`MainWindowViewModel.RefreshDriveListsAsync`). Linux / macOS read
  the full list at once as before. 1 December 2026.
- [x] Git columns: `--untracked-files=normal`; an untracked folder is one record and its files take its state (git
  still lists the ignored files inside one by one). With 20,000 untracked files git itself took the same time, but the
  column no longer reads 20,000 records every 3 s and scans them for every folder. 1 December 2026.
- [x] The assistant history is written a second after a change, on a worker (`AssistantHistory.Flush` at exit).
- [x] The brief / thumbnail views (measured with `Local_folder_timings`, 20,000 files): a brief view's Render took
  4.6 ms for 39 names, 3.5 of them in `DrawText` (a FormattedText lays its lines out again at every draw); now each
  drawn item's `TextLayout` is kept until its text, look or width changes (`Controls/RenderedItems`): 0.9 ms. Only the
  items drawn in the last frame are watched for changes (not every item of the folder). 1 December 2026.
- [x] Icons are asked from a little above the cursor on (`PanelViewModel.FromCursor`): a folder returned to with the
  cursor far down no longer waits for the icons above it (one by one for programs, shortcuts, overlay icons).
- [x] The file index's memory (user's report, 1 December 2026: 1 GB while idle with C:\ indexed, 2.9 million entries):
  the nodes packed (`LocalFileIndex.Store.cs`: no string per name, no list per folder, no doubled array). The same
  index file: heap 416 → 189 MB, loading 1.9 → 0.6 s; the published program after its start 1,125 → 538 MB working
  set. A query decodes the names: `*.pdf` over 2.9 million names 60 → 115 ms.
- [x] MTP: a watched folder is read again after the interval or five times the last reading, at most a minute
  (`MtpFileSystemProvider.NextWatchDelay`): a big DCIM folder no longer keeps the device busy all the time. The
  device's own events (WPD / libmtp) are not used.

## Memory and CPU (an audit of the code, user's request, 4 December 2026)

Found by reading the code (Core, remote providers and plugins, the UI, the platform and the file index); the ones
marked "seen" were checked again in the code. The first group is the one with little code and a large effect.

First group:
- [x] SQLite plugin: `WriteJson` never flushes its `Utf8JsonWriter`, so a table's whole JSON stays in memory (also
  when a table folder is only listed: its size is counted by writing it). Seen. Done: flushed every 64 KB.
- [x] File index: `_dirty` is set after every folder read even when nothing changed, so the index (~120 MB at 2.9M
  entries) is written again every 5 minutes; its own save fires the watcher. Seen. Done: dirty only on a real change; the index's own folder is left out.
- [x] Streams of unknown size copied whole into memory, trusting `entry.Size` (an .xz inside an archive reports 0):
  `RandomAccessSource.OpenAsync` (Lister), `CompareWindow`, `EditorWindow` (open, reinterpret), `DirectoryComparer`
  (text compare). Seen (`RandomAccessSource`). Done: the Lister spills past 64 MB into a temp file whatever the size says; the others read through a limit (editor 512 MB, compare 64 MB; folder compare falls back to comparing bytes).
- [x] `FilePanelView`: the `ThumbnailCaptionsChanged` handler is added on every DataContext change and never removed. Seen. Done: a named handler, removed with the others.

Memory (done 4 December 2026):
- [x] Archive containers are kept for the whole session (`ArchiveFileSystemProvider._containers`; `Forget` has no
  caller): each keeps its index, up to 128 MB of `SequentialCache` and, for remote / nested archives, a temp copy. Seen.
  Done: an archive not used for 2 minutes, with no file of it open and no change waiting, lets go of its index,
  decoded entries and temp copy (`ArchiveContainer.Trim`, a timer in the provider); the password is kept.
- [x] Lister / Quick View decode pictures at full size (`ListerView` `new Bitmap(stream)`): ~200 MB for a 50 MP photo,
  again on every cursor stop in Quick View. Seen. Done: decoded to at most 16 MP (`Controls/Pictures.Decode`); the
  image view keeps the picture's own size, so 100 % and the status stay true.
- [x] PDF pages at 600 % on a Retina screen: ~1 GB a page (`PdfView.DrawVisible`). Done: a page is drawn with at most
  16 MP (`PdfView.PagePixels`) and stretched beyond it (tiles not done).
- [x] .msi packages: the whole file and each cabinet copied into arrays (`MsiPackage`, `MsiDatabase.Stream`). Done:
  `CompoundFile.Open(length, ReadAt)` reads through positional reads, `Extents` gives a stream's file ranges, the
  cabinets are read in place (`PartsBlob`).
- [x] Web server listings: `ResponseContentRead` before the HTML check, no size limit; `LineAround` searched the whole
  page per link, the anchor regex had no timeout. Done: headers first, the page read up to 32 MB, a link's line looked
  for within 2000 characters, a 5 s regex timeout, at most 200 listings kept.
- [x] S3 / Azure: every listing page kept as an `XDocument` until the end; recursive delete listed the whole prefix
  first; S3 multipart copied each part again for its hash. Done: pages streamed (`IAsyncEnumerable`), recursive
  deletes delete page by page while listing, the part hashed in place. Moves still collect the names first (a target
  inside the prefix would be listed again).
- [x] Unbounded caches: Git columns and Git trees, Kubernetes pods, Google Drive / OneDrive / Box path → id maps,
  HTTP listings, MTP folder lists, `Localizer._cache`, the comment column's descript.ion files. Done: emptied at a size
  (`Core/Collections/CacheBounds.Bound`).
- [x] File index: removed entries were never reused or compacted; a search built a path for every match of the whole
  index. Done: `Compact` makes the store again without them after a save when they are a quarter or more (only while
  no scan runs); `Query` walks a match's parents up to the folder's entry, can be cancelled.
- [x] Terminal: the pending output had no limit. Done: 4 M characters, the older half dropped from a line start
  (`TerminalScreen.TrimPending`); the line console keeps its last 400,000.
- [x] Office content search read XML parts of up to 64 MB as strings with several copies. Done: read through
  `XmlReader`, 32 M characters of text at most (an HTML part that is no XML falls back to the old way).
- [x] JavaScript file systems: files pass as base64 JSON; `http(...)` read bodies without a limit. Done: bodies up to
  64 MB, writes up to 256 MB, write()'s `base64` / `text` made only when the script reads them. The base64 passing
  itself stays (the scripts' interface).
- [x] Copy jobs kept a record of every copied file while the last 100 jobs are kept. Done: only the last 5 finished
  jobs keep it (`FileJob.ReleaseRecords`; the undo history has its own copy).
- [x] Picture compare: four full-size copies, the old difference image not disposed. Done: decoded once as BGRA, the
  difference drawn into one reused bitmap (no PNG), the view disposed when the window shows other files or closes.
- [x] PC link server: no connection limit; an unpaired peer could send a 64 MB hello. Done: 64 connections, a hello of
  at most 64 KB within 20 s. No idle timeout: the client's pool cannot tell a connection the server closed, so its
  next request would fail.

CPU:
- [x] FTP: `GetEntryAsync` lists the whole parent every time: copying N files into one folder is O(N²). Seen. Done:
  one MLST where the server has it, else the parent's listing kept 5 s and dropped at every change.
- [x] Archives: every entry opened reopens the archive (headers again, tar / partial zip decompressed up to it):
  copying N entries out is O(N²). Zip commits wait only 800 ms, so a long copy into a zip rewrites it many times; a
  failing commit retries every 800 ms forever. Done: opened archives kept for the next entry (`HandlePool`, let go
  at a change, a commit, a new password), a partial zip read once front to back (`SequentialCache`), no commit while
  a file is being written into the zip, a failed commit tried again later and later, 8 times.
- [x] A watched folder with 50k+ files that keeps changing: the panel rebuilds every row on the UI thread every 2 s
  (`PanelViewModel.RebuildItems`); update only the changed entries. Seen. Done: a watched change keeps the entries that did not change
  with their rows (texts, columns, icons), and an unchanged listing rebuilds nothing.
- [x] Linux / macOS: the drive list (`GetDrives`: lsblk, free space of network mounts, ADB, libmtp) may be read on the
  UI thread at a drive change; Linux counts any change of /proc/self/mounts (Docker, snaps) as one. Done: read on a
  worker; the Linux signature leaves out pseudo, container and snap mounts, mount options and loop devices.
- [x] Docker, a stopped container: one file's entry runs `docker cp` of its whole parent tree. Done: the first tar
  header of the item's own `docker cp`, the process stopped after it.
- [x] File index: a watcher overflow checks every folder of the root; a changed file lists its whole folder again; the
  flush has no maximum wait under constant changes. Done: a changed file updates its own size and time,
  overflows check a root at most once a minute, the flush comes at most 10 s after the first change.
- [x] Trash: every listing sizes every deleted folder recursively and does not use the size. Done: folders are
  not sized.
- [x] Checksum verification window: no virtualization (10-15 controls per entry, all rebuilt per keystroke). Done: the
  rows in a virtualized list; a selection repaints the rows shown, the list stays.
- [x] Folder sizes filter, Synchronize directories' tree: everything walked and rebuilt per keystroke / expand. Done:
  the filters wait for a pause in typing; a fold changes its rows in place; the sync tree decides what is shown once
  per node and puts the lines in with one reset.
- [x] Terminal, compare / merge margins, hex view, treemap: `FormattedText` made on every frame (keep `TextLayout`s). Done:
  `Controls/TextLayoutCache` keeps the layouts a frame used for the next one.
- [x] Picture compare's tolerance slider: a full diff and a PNG encode on the UI thread per tick. Done: the diff
  runs on a worker, the ticks meanwhile folded into one more run.
- [x] F4 editor: change marks and folding of the whole text after every typing pause on the UI thread. Done: computed
  on a worker from a copy of the text; a result for an older text is dropped.
- [x] Git columns: `git status --ignored=matching` again every 3 s per repository, a folder's state by a linear scan. Done:
  on Windows / macOS a watcher keeps a status (and HEAD) up to a minute while the repository is quiet; a row's state
  by set lookups; a read slower than the 3 s is no longer thrown away and run again for ever.
- [x] ADB polled every second (a 300 ms timeout when its server is not running); WPD COM objects left to the GC. Done: a
  server that did not answer is asked again after 15 s; the WPD objects of a listing, a transfer, a device check and a
  closed device are released at once.

## Feature ideas (to be evaluated)

Proposed on 23 November 2026 at the user's request. Undo (Ctrl+Z), the command palette (Ctrl+Shift+P) and the Quick
View below / right of the file list from the same list are done; the first six of "File management" were made on
24 November 2026 (user's request):

File management
- [x] Saved workspaces (Show > Workspaces): the tabs of both panels (view mode, sorting, filters), the active panel and
  the terminal (closed / below / maximized, its shells) under a name; Ctrl+Shift+1...9 given to new ones; the list with
  keys in Display > Folder tabs (`Core/Config/Workspace`, `MainWindowViewModel.Workspaces.cs`, `HotkeyMap`).
- [x] Rules (Commands > Rules, settings page Operation > Rules): arriving files moved / copied once nothing writes to
  them (a download renamed from .part counts), folders synchronized every day at a time (one way: nothing deleted; a
  missed night at the next start), through the job queue; logs/rules.log (`Core/Automation`).
- [x] Tags and color labels (Mark > Tags): kept by full path in tags.json of the settings folder (works the same on
  every system and on servers; the program's copy / move / rename take them along, a file moved by another program
  loses them); the name in the first tag's color, a "Tags" custom column, a filter by tag; the tags (names, colors) in
  Display > Color (`Core/Tags/TagStore`).
- [x] Saved searches as folders (Commands > Saved searches): a search saved in Find files opens in the panel as a list
  of its results, searched again on every refresh.
- [x] A side split into two file panels (Show > Panels: side by side, one above the other, four panels); the panel
  with the focus is its side's active tab; kept between sessions (`TabSideViewModel.FirstPane` / `SecondPane`).
- [x] Delete securely (Edit menu): overwritten with random data (1-7 passes, Operation > Copy and delete), renamed,
  emptied, deleted; local files only; the warning says it is not reliable on SSDs / flash (`SecureDeleteJob`).
- [x] Tried by the user: these six in the app (a rule with a real download, four panels on a big screen): they work (user, 1 December 2026).
- [x] Permissions editor (Files > Permissions...; 24 November 2026): Unix mode (owner / group / others, the special
  bits, the octal value) with owner and group, for everything inside folders too, on Linux / macOS (stat / chown) and
  SFTP (numbers: the server gives no names); Windows access lists (rules added and removed, inherited ones shown, the
  owner) on local files (`Core/Vfs/Permissions`, `IPermissionSupport`, `PermissionsJob`, `PermissionsDialog`).
- [x] Permissions over SCP and in Docker containers / volumes (28 November 2026): stat in their shell (owner and group by
  name), chmod (five octal digits) / chown / chgrp (`PosixShell.PermissionsCommand` / `ParsePermissions` /
  `ChangePermissionsCommand`). Tested with a fake docker and the commands in a real shell.
- [x] Permissions on SMB shares (28 November 2026): the server's security descriptor (owner, DACL) read and written
  (`SmbAcl`, `SmbFileSystemProvider.Permissions.cs`) in the Windows permissions window. Users: well-known groups by
  name, accounts this Windows computer can name (its domain), else the SID; a rule's user typed the same ways or as a
  SID. Inheritance off / on (the parent's inheritable rules made again); "Also replace on all subfolders and files" is
  not offered on SMB (it would walk the whole tree). Tested in code (descriptors written to bytes and read back).
- [ ] To be tried by the user: permissions on a real SMB share (Windows server, Samba, a NAS).
- [x] SMB: names of the server's own accounts through the server (28 November 2026): LsarOpenPolicy2 / LookupSids /
  LookupNames / Close over IPC$ \PIPE\lsarpc, NDR by hand (`SmbLsa`, `LsaMessages`; SMBLibrary's `NamedPipeHelper` and
  RPC PDUs). Checked byte for byte against impacket's encoding of the same calls; a server without LSA (or not for
  this login) falls back to SIDs, written to the connection log.
- [ ] To be tried by the user: account names from a real server's LSA (Windows, Samba, a NAS): the test
  `SmbLsaTests.A_real_servers_lsa_names_accounts` with `FM_TEST_SMB_LSA=host|DOMAIN\user|password` (this computer refuses
  anonymous logins).
- [ ] To be tried by the user: permissions over SCP against a real server and in a real Docker container.
- [x] Permissions on macOS (owner by name) tried by the user (5 December 2026): they work.
- [ ] To be tried by the user: permissions on Linux (owner by name) and against a real SFTP server.

Media and documents
- [x] Batch picture operations: resize, convert, rotate, rename by the EXIF date (6 December 2026): Tools > Picture
  tool (`nc_PictureTool`; JPEG / PNG / WebP / GIF / BMP in, JPEG / PNG / WebP out through SkiaSharp; the camera's
  orientation applied, EXIF kept for JPEG → JPEG; into the other panel, next to the original with a suffix, or in
  place with the original to the Recycle Bin; Ctrl+Z) and Multi-Rename's *Date taken (EXIF)* for `[YMD]` / `[hms]`.
  HEIC and camera RAW since 7 December 2026 (below), through a program of the system.
- [x] The picture tool after the user's template (6 December 2026): preview before / after, the strip, size presets and
  modes, quality slider, removing the location, EXIF in WebP too, taken names as chosen, the estimate, the run in the
  window. AVIF as an output since 7 December 2026 (below).
- [x] HEIC / HEIF / AVIF read by the picture tool through the system's converter (sips, heif-dec, ImageMagick) and
  kept as JPEG; the photo data written into the selected JPEG / PNG / WebP originals without encoding them again
  (*Write into the originals…*, Undo). 7 December 2026.
- [x] AVIF as an output of the picture tool (7 December 2026): SkiaSharp 3.119 cannot write it, so the picture is made
  as a PNG with its photo data and handed to sips (macOS), avifenc or ImageMagick (`SystemPictureConverter.ToAvifAsync`);
  the choice is shown only where one of them is installed.
- [x] Camera RAW read by the picture tool the same way (sips on macOS, ImageMagick / darktable-cli elsewhere), kept
  as JPEG. 7 December 2026.
- [ ] To be tried by the user: real RAW files (no camera RAW on this Mac; a hand-made DNG is refused by Apple's
  decoder): that sips' JPEG is upright once (its pixels and its orientation tag agree), with ImageMagick on Windows /
  Linux; `FM_TEST_RAW=<file>` runs the test with one.
- [x] The picture tool in place of the other panel like the folder sizes, Maximize to a page with a tab and back
  (user's request, 6 December 2026); the settings under the picture in a narrow, tall panel.
- [x] The map of photos the same way (user's request, 6 December 2026): both are `IPanelTool`s in one slot over the
  other panel (`MainWindow.PanelTool.cs`), one at a time.
- [x] Map view of photos with GPS data (6 December 2026): Tools > Map of photos (`nc_PhotoMap`; the selected
  photos only, the user's choice) in the program's own map control over OpenStreetMap tiles (kept 30 days in
  `tiles` of the settings folder), close pins grouped, a pin's photos listed with small pictures, Show in the panel.
  Tested with fake tiles; to be tried with real photos and the real tile server.
- [x] Picture compare: two pictures side by side, overlaid or as their difference (the compare window, 25 November
  2026).
- [x] Hex editor: the Lister's hex view made editable (6 December 2026): Ctrl+E in the Lister window, overwriting only;
  the changes kept beside the file (`Core/Text/ByteEdits` + `EditedSource`), Ctrl+S writes a local file in place (only
  the changed runs) and a file elsewhere whole through its provider; undo / redo, unsaved changes asked about on leaving.
- [x] Hex editor: inserting and deleting bytes, filling or pasting a selection, going to an offset (6 December 2026):
  `ByteEdits` became a piece table; a changed size writes the file again whole (a temp file, copied back into it).

Connections and cloud
- [x] Copy a share link (Files > Copy share link..., also in the file list's own menu; 28 November 2026):
  `IShareLinkSupport`. S3 gets a presigned GET URL (`S3Signer.Presign`, checked against the AWS documentation's
  example; the session token of a profile goes along). Azure Blob / Files get a read-only service SAS signed with the
  account key (`AzureSigner.ServiceSas`); blobs with an Entra ID sign-in get a user delegation SAS. A connection that
  logs in with its own SAS makes none. Each of these lasts 1 hour, 1 day or 7 days. Google Drive (anyone, else the
  Workspace domain), OneDrive (anonymous, else organization), Dropbox (create, or the link already there) and Box
  (open, else company) get the service's own view link. The window warns, then makes the links, shows them and copies
  them. Tested against fakes; the S3 server test downloads through the link.
- [ ] To be tried by the user: share links with real accounts (S3 / an S3-compatible service, Azure with the key and
  with Entra ID, Google personal and Workspace, OneDrive personal and work, Dropbox (the app needs sharing.write), Box).
- [x] A guide for the services' own application ids (28 November 2026): the new connection's Application step for
  Google Drive / OneDrive / Dropbox / Box (console, steps with values to copy, reuse another connection's
  application, Try the sign-in with known errors explained), Azure's Entra ID choice with the optional application
  and tenant, the editor's Set up the application..., GitHub / GitLab Get a token... (`PluginSetting.GuideUrl`).
  Client secrets moved from settings.json into the password store; the wizard now asks Google for its client
  secret too (it was missing). Tested with fakes and headless.
- [ ] To be tried by the user: the Application step against the real consoles (do the console addresses and the
  steps' names still match the services' pages; Try the sign-in with Google, OneDrive personal / work, Dropbox,
  Box); an old settings file with a Google / Box client secret moves it into the password store at the start.
- [x] Kubernetes pods as a plugin (on the model of the Docker plugin; 25 November 2026: `Plugin.Kubernetes`).
- [x] Git plugin with writing (24 November 2026): stage, unstage, discard, show changes, file history, commit, switch /
  new branch in the Plugins menu and the file list's own menu (`GitActions`; new plugin contracts `IPluginFolderActions`
  and `IPluginDialogs`).
- [x] Git, more (24 November 2026): fetch, pull, push (upstream on agreement), merge a branch, conflicts listed, finish /
  abort merge (`GitActions.Remote.cs`, `GitTool.RunFullAsync`; credentials from git's helper, SSH with BatchMode).
- [x] Push and pull against a real server work (user, 1 December 2026).
- [x] Settings kept in sync between computers through a folder of the user's own (a cloud connection's or a synced
  local one), 7 December 2026: `Core/Config/SettingsSync`, `MainWindowViewModel.SettingsSync.cs`, Configuration >
  Sync settings; no passwords.
  - [ ] To be tried by the user: two real computers through a cloud connection.
  - [x] Tried against the local FTP / SFTP / WebDAV / S3 / SMB test servers (7 December 2026,
    `Settings_travel_through_a_remote_folder`): FTP hung on closing the note, a remote stream closed synchronously
    on the UI thread (`StreamWriter`); `LeaseStream.Dispose` now closes on the pool.
  - [x] The parts chosen per computer (7 December 2026): Configuration > Operation > Sync settings
    (`SettingsSyncOptions.KeptHere`; fingerprints per part in the note, `SettingsSync.Fingerprint` / `Outgoing`).
  - [x] The folder on that page (user's report, 7 December 2026: the desktop had been chosen unnoticed): shown with
    Change... (the folder tree) and Stop syncing; a local folder no sync client keeps is warned about there and in
    the confirmation (`SettingsSync.SeenElsewhere`, `MainWindowViewModel.SyncClientFolders`).

Automation and extending
- [x] Macro recording (Commands > Record macro; 24 November 2026): the commands run from menus, keys, buttons and the
  command line (only the outer ones: `CommandRegistry.Executing`) saved as a uc_ command.
- [x] Macros repeat everything between start and stop (user's report, 1 December 2026: only one command came out, the
  rest was done in the panels): the panels' state before each command and at the end as steps (`nc_FocusSide`,
  `nc_CdTree` relative where it can be, `nc_MarkNames`, `nc_FocusName`), the dialogs' answers as the commands'
  parameters (copy / move, new folder, rename also typed in the list, pack without a password, selection pattern;
  `Core/Commands/StepParameters`, the other panel as `<other>`, an unchanged suggestion as `auto`); deleting still
  asks. Steps kept as a list (`ButtonDefinition.Steps`, run by `CommandRegistry.ExecuteStepAsync`: commas in a
  parameter no longer split it). Not recorded: Enter on a file (it opens a program), the multi-rename window,
  drag and drop between programs. Tests: Core `StepParametersTests`, App `AutomationTests`.
- [x] A session typed on the keyboard (↓ Enter, ↓ Ins, F5, Backspace, F7, Tab, Shift+F6 typed in the list) recorded
  and replayed in another pair of folders (1 December 2026, `AutomationTests.A_session_typed_on_the_keyboard_...`).
  It found a fault: a long command (copying) told its end only after the user had gone on, so Backspace and Tab
  were taken as the command's doing and lost. Folders and the active side are now steps the moment the user changes
  them (`PanelViewModel.Navigated`, `ActiveSide`, told apart from a command's changes by
  `CommandRegistry.IsRunningCommand`); the cursor and the marks the user changed are written before the next command.
- [x] Macros listed and deleted (user's request, 25 November 2026): Tools > Macros (Record macro at its top, the macros:
  `ButtonDefinition.IsMacro` or an older one's "Macro: " tooltip), nc_Macros (`Views/Dialogs/MacrosDialog` after the
  user's template: search, steps, copy the command ID, delete asked in the window), nc_DeleteMacro (the uc_ command, its
  keys and buttons; `CommandRegistry.Unregister`). Command palette first in the Commands menu.
- [x] Most frequently used folders after the user's template (25 November 2026): `Views/Dialogs/FrequentFoldersDialog`
  (search with the letters in order, rank, kind icon, score bar, Del with Undo through `FrequentDirectories.Restore`,
  Enter / Shift+Enter / Ctrl+Enter, a typed path when nothing matches).
- [x] Scripting (24 November 2026): JavaScript commands (`scripts/*.js`, nc_RunScript, Commands > Scripts; the `nc`
  object of `Services/ScriptRunner`) and columns (`scripts/columns/*.js`, `Core/Scripting/ScriptColumnProvider`);
  docs/guide/scripts.md.
- [x] File systems written in JavaScript (24 November 2026): `scripts/filesystems/*.js` with list / read (write, mkdir,
  remove, rename optional) and `http(...)`, opened from the saved connections (`Core/Scripting/ScriptFileSystemProvider`,
  loaded as the plugin "JavaScript file systems" in `App.LoadPlugins`).
- [x] Git writing in a real repository works (user, 1 December 2026).
- [ ] To be tried by the user: a JavaScript file system against a real web service.
- [ ] Plugin catalog: finding, installing and updating plugins from inside the program (put off by the user,
  24 November 2026: no catalog is published yet; where it is read from is to be decided).

Usability
- [x] Accessibility (7 December 2026): high-contrast themes (`high-contrast.json`, `high-contrast-dark.json`,
  `ColorTheme.HighContrast`: solid lines / cards / cursor through `DesignColors.ApplyHighContrast`, the class
  `highcontrast` on every window for the cursor text; "follow the system" takes them while the system asks for more
  contrast), screen readers (`Controls/FileListAutomationPeer` for the brief view and the thumbnails, `AccessibleNames`
  for icon-only buttons; `AccessibilityTests` checks every visible button of the main window and its pages has a
  name), the keyboard (F10 `nc_ShowMainMenu`).
- [ ] To be tried by the user: a real screen reader (Narrator / NVDA on Windows, VoiceOver on macOS, Orca on Linux)
  with the file lists, the menus and the dialogs; whether the cursor's name change is read in every view.
- [x] A short tour at the first start showing the main shortcuts (6 December 2026): six pages (panels, marking, the
  function keys, tabs and places, finding, more) with the keys the commands have now; Help > Welcome tour shows it again
  (`nc_WelcomeTour`, `Services/WelcomeTour`, `Views/Dialogs/WelcomeTourWindow`). Settings of an older version do not
  show it (version 13).

## AI support (ideas, to be evaluated)

- [x] More services (user's request, 29 November 2026): besides Claude and Ollama, OpenAI, Google Gemini, DeepSeek,
  Mistral, Groq, xAI, OpenRouter and any OpenAI-compatible address, through one client (`Core/Ai/OpenAiCompatibleClient`,
  the table `AiProviders`); a key per service in the password store, models listed from the service or typed.
- [x] Tried by the user with real services (structured answers, pictures in the Lister, Get the models): Ollama and
  Google AI Studio (Gemini) work (user, 1 December 2026).

Collected on 19 November 2026 at the user's request; nothing decided yet. The idea throughout: AI fills in the options of
the existing tools or makes suggestions; what changes files still goes through the tools' own preview and confirmation.

Suggested start (small, results visible at once, no risk; they build the groundwork for the rest: provider setting,
key storage, sending a request, preview):
- [x] Multi-rename: a rule described in words ("date first, spaces to underscores, add a counter") becomes the
  rename options (mask, search / replace, regex, counter); the user checks it in the preview. Done 28 November 2026
  (`MultiRenameWindow.Ai.cs`, `Core/Ai/AiTasks.RenameRule`).
- [x] Connection errors: "Explain" next to "Show the log" reads the connection log and the error's causes and says in
  plain words what to change. Done 28 November 2026 (`MainWindowViewModel.ExplainConnectionErrorAsync`).
- [x] Tried by the user with a real service: they work (user, 1 December 2026). The groundwork is there for the rest: Configuration > Operation > AI (service, Claude model with
  prices, API key in the password store, Ollama address and model, Test), `Services/AiService` (the text shown before
  it leaves: `AiSendDialog`; the use and cost under every answer).

Low risk, high value:
- [x] Find files (Alt+F7): a search described in words ("PDFs over 100 MB changed in the last 7 days") fills in the
  search form; the program itself searches. Done 29 November 2026 (`FindFilesWindow.Ai.cs`, `AiTasks.SearchRule`;
  only the description and today's date are sent).
- [x] Language editor: suggest translations for missing keys (keeping `{0}` holes and menu access keys); the user
  accepts them. Done 29 November 2026 (`LanguageEditorDialog.Ai.cs`, `AiTasks.SuggestTranslations`: 40 texts a
  press, answers without a placeholder left out, marked and listed to be checked before Save).

Understanding content:
- [x] Lister / preview: summarize, translate or answer questions about a PDF, Office or text file; describe images,
  read text in them (OCR). Done 29 November 2026 (the Lister's right-click menu, `ListerView.Ai.cs`; documents through
  `DocumentText`; pictures as PNG at most 1568 px, `AiRequest.Image` for Claude and Ollama; `AiTasks.Lister.cs`).
- [x] The Lister's AI tried by the user with a real service: it works (user, 1 December 2026).
- [x] Compare window: explain the differences of two versions in plain words. Done 29 November 2026 (the *⋯* menu,
  `CompareWindow.Ai.cs`, `AiTasks.ExplainDifferences`: the patch, at most 12,000 characters).
- [x] These three tried by the user with a real service: they work (user, 1 December 2026).
- [x] Meaning-based search ("rental contracts", "2025 invoices") on top of the program's own file index (summaries or
  a vector index of the contents). Done 5 December 2026 (Find files, the AI card's By meaning: the form's criteria choose
  up to 1,000 text files and documents, their text (64 KB, 12 parts of ~1,200 characters) becomes vectors through an
  embedding service (Operation/AI, Search by meaning: Ollama or LM Studio on this computer by default, OpenAI or another
  address asked first), kept per model in `semantic/` of the settings folder (30,000 parts at most), so only new or
  changed files are read again; the 30 closest shown with the part that came closest).
- [ ] To be tried by the user: the search by meaning with a real embedding model (Ollama's nomic-embed-text or one in
  LM Studio; only a fake client so far).
- [x] The search by meaning on the program's own file index (`LocalFileIndex`) instead of the form's files, kept up to
  date in the background. Done 5 December 2026 (Operation/AI, Search by meaning: Keep an index of these folders in the
  background, Documents / Desktop / Downloads by default; a service on this computer only, a minute after the start and
  every 15 minutes, the newest 20,000 text files and documents, the paths from the file index when it covers a folder,
  hidden and build / package folders left out, deleted files forgotten; Find files answers from it when the folders
  searched are inside these folders: only the question is sent).
- [x] Find files' other criteria (sizes, dates, depth) with the background index. Done 5 December 2026
  (`FileSearcher.MatchesWithoutReading`: the folders, depth, excluded folders, name pattern or regex, kind, size, time
  and attributes; a search by contents or for duplicates still reads the files).
- [x] File comments: suggest descript.ion comments for the selected files. Done 5 December 2026 (`nc_SuggestComments`,
  Files > Suggest comments (AI)...: names, sizes, dates, the comments now, the first 4 KB of text files, one picture as
  a picture; a list to change, the switched-on ones saved, Ctrl+Z puts the earlier comments back).

Tidying up:
- [x] Folder sizes / duplicate files: point out what is probably build output or cache; deleting stays the user's
  choice, to the Recycle Bin. Done 29 November 2026 (`DiskUsageView.Ai.cs`: the 200 largest folders, relative paths,
  the findings listed and highlighted in the map; `DuplicatesView.Ai.cs`: Smart mark marks the copies in the folders
  found, one copy of each group kept; `AiTasks.FindCleanupFolders`).
- [x] Downloads folder: a plan of folders by kind and content, carried out by the move job with a preview. Done
  5 December 2026: the assistant's `organize` intent ("İndirilenler klasörünü düzenle"), `AiTasks.OrganizeFolder`
  (names, kinds, sizes, dates, the subfolders there), a card with the folders and their files, always asked; Run makes
  the folders and moves the files, one undo step puts everything back and removes the folders it made.
- [ ] To be tried by the user: organizing with a real model (the live test
  `A_local_model_organizes_the_downloads_folder` has not run yet: LM Studio was off).
- [x] Synchronize directories: sum up the risks of the plan ("12 files deleted for good, 3 of them newer on the right").
  Done 29 November 2026 (the summary before Start, `SyncDirsView.Ai.cs`; the risks counted by `AiTasks.SyncRisks`,
  only the facts with relative paths are sent).
- [x] These two tried by the user with a real service: they work (user, 1 December 2026).

Commands and help:
- [x] Command line / internal terminal: a shell command or a chain of `nc_` commands from a description, shown before
  it runs; explain a shell's error message. Done 29 November 2026 (`? description` / `nc_SuggestCommand` on the
  command line, the terminal's **AI ▾** menu; `AiTasks.SuggestCommand` / `ExplainTerminalOutput`; the suggestion is
  only put on the line or typed without Enter).
- [x] These tried by the user with a real service: they work (user, 1 December 2026).
- [x] Settings search in plain words ("dark theme", "deleted files not to the Recycle Bin") goes to the setting.
  Done 5 December 2026 (`SettingsView.AiSearch.cs`: Enter or Ask the AI when the words find nothing; up to three
  settings shown with a note, nothing changed).
- [x] Help: answer "how do I ..." questions from the user guide (docs/guide). Done 5 December 2026: the assistant's
  `howTo` intent; the guides are built into the program (`Services/Guides`, Turkish sections by index), the sections
  found by words (`Core/Help/GuideIndex`) go with the question, the answer offers the command and its sources.
- [ ] To be tried by the user: how-to answers with a real model (the live test
  `A_local_model_answers_how_to_questions_from_the_guide` has not run yet: LM Studio was off).
- [x] The assistant after the user's main-window template (29 November 2026): a panel at the right (Ctrl+Shift+I, the
  toolbar's button; its own resizable prompt box at the bottom, Ctrl+K; the conversation history), requests in words become plans (select, go, sort, view, biggest, free
  space, older versions, compare, new folder, delete to the Recycle Bin, move, copy, zip, rename, undo); changes are
  shown in a card, marked in the panel, run after the user agrees and undone from the card; only folder paths and the
  active folder's names, sizes and dates are sent (`MainWindowViewModel.Assistant.cs`, `Views/AssistantPanel`,
  `Views/MainWindow.Assistant.cs`, `Core/Ai/AssistantPlan.cs`, `AiTasks.Assistant`).
- [x] The assistant: voice input (the template's microphone, Ctrl+Space; user's request, 29 November 2026) through the
  chosen service: `audio/transcriptions` (OpenAI, Groq, Mistral, OpenAI-compatible servers) or Gemini's chat with
  `input_audio`; recorded by `Platform/Audio/AudioRecorder` (Windows winmm; Linux pw-record / parecord / arecord; macOS
  sox / ffmpeg); asked before the recording leaves, the words put into the box, not sent.
- [x] Voice input with Claude, DeepSeek, xAI, OpenRouter or Ollama chosen (they take no audio): a local Whisper model.
  Done 5 December 2026 (Operation/AI, Speech to text: whisper-cli with a ggml model file, mlx_whisper, or an
  OpenAI-compatible speech server; `Core/Ai/LocalWhisper`; a local engine asks nothing: the recording stays here).
- [ ] To be tried by the user: a real whisper-cli / mlx_whisper (none was installed here; only a fake program so far).
- [ ] To be tried by the user: the microphone with a real key on Windows, Linux and macOS (only fakes so far).
- [x] The assistant tried by the user with a real service: it works (user, 1 December 2026).
- [x] Local models (user's request, 5 December 2026): LM Studio (`localhost:1234/v1`) and MLX (`mlx_lm.server`,
  `localhost:8080/v1`) as services without a key; tried by the user on a Mac with Qwen (5 December 2026): both work
  (MLX after it got `json_schema` instead of `json_object`, which mlx_lm.server refuses).
- [x] Theme editor: a theme from a description ("navy, high-contrast dark theme"); the readability checks are there.
  Done 5 December 2026 (`ThemeEditorDialog.Ai.cs`: the box at the top of the side panel, `AiTasks.DescribeTheme` with
  the theme keys and what they color; the colors that fail a check moved toward white or black until they pass; Undo
  takes the colors from before; nothing saved until Save).

Design rules (to keep with the project's rules):
- Off by default; before file contents leave the computer, show what is sent; files of remote connections and chosen
  folders can be left out.
- Provider: the Claude API or a local model (e.g. Ollama); the API key in the password store (`SecretStore`), under
  the master password.
- AI never acts by itself: it fills in options or suggests; changes go through the existing previews and confirmations.
- Every feature is an `nc_` command (menu icon, a key in every language file); settings in `AppSettings` with a
  Configuration page; no JSON for the user.
- The use (cost) of a request is visible; without a connection the program works as before.

## Music tags, gallery compare, settings changes, command palette (user's request, 20 December 2026): what is left
- Settings changes: passwords / AI keys / plugin secrets typed in the window are never listed or recorded (on purpose); the nav row shows how many settings differ from the default (20 December 2026); not looked at in a real window.
- Command palette: the Assign button and the hint strip not tried in a real window; the threshold is a setting (History page, `ShortcutHintAfter`, since 20 December 2026); commands with a parameter are never counted (a shortcut is assigned to a command's name, so counting `nc_PanelLayout two` apart needs a decision first).
- Gallery bursts: runs are neighbors in the gallery's order (S gathers similar pictures together first, 20 December 2026; the measurements are kept on the disk in picturequality.bin since then); after R the picture is measured again (20 December 2026); not tried in a real window (group line, scroll sync, title buttons).
- Music tags: every format of `MusicTagWriter.Extensions` is written and read back in the tests (MP3, FLAC, WAV, AIFF, Ogg Vorbis, Opus, WavPack, Monkey's Audio, WMA made by hand; m4a by afconvert on macOS); upload back only tested with a fake provider; an undo writes back the exact artists / album artists / genres it read (`MusicTagValues.Lists`, since 20 December 2026); not opened in a real window.
- `MusicTagsLookTests` never showed its window before 20 December 2026 (the hook hands it over unshown), so it read no texts; it shows it now and found the song count untranslated (fixed).

## Sidebar, gallery grouping, personal data (user's request, 20 December 2026): what is left
- Sidebar editing was tried in a real window (menus, Open in New Tab, dragging favorites, drops, AirDrop's window, Remove from Sidebar); dropping onto the Trash was not, to keep test files out of the user's real Trash.
- Gallery S (group similar): not tried in a real window; the disk cache is saved every 200 measurements and when the gallery closes.
- Remove personal data: files of other places are cleaned through a local copy and written back (`RemotePersonalDataJob`, Ctrl+Z writes the originals back; their folders are searched too since 20 December 2026, 2,000 folders at most, links not followed); archives are refused (read-only); PDF titles are kept; custom properties, ODF user fields and embedded Office documents (word/embeddings, ODF objects) are cleaned since 20 December 2026, old binary OLE objects have their summary properties' people blanked in place (`CompoundFile.FileExtents`, `PersonalData.CleanCompoundProperties`; the title kept; since 20 December 2026); the session restore brings local cleanings back; not tried in a real window.

## Panel layouts, personal data through exiftool / qpdf (user's request, 20 December 2026): what is left
- exiftool and qpdf are run by the tests only as fakes (neither is installed here): to be tried with real HEIC / RAW photos and a compressed PDF.
- Panel layouts: the split sides' shares are kept (dragged at the splitter, saved with the settings and in layouts) and the own layouts are edited on the Layout page since 20 December 2026; not looked at in a real window.
- Share > More on macOS: the message now says why it failed; the user's case is still to be seen.

## iCloud Drive as in Finder (user's request, 20 December 2026): what is left
- Not tried with a real iCloud Drive (the Mac it was written on has none): a third-party container takes the `NSUbiquitousContainerName` its installed app declares (XML read directly, binary through plutil; since 20 December 2026), else its id's last part.
- The download ring's share is read from the bytes on the disk (st_blocks); whether iCloud fills the file in place while it downloads is not known (no iCloud Drive here): otherwise the ring only turns.

## User's report (20 December 2026): Trash, Share, AirDrop, Macintosh HD: what is left
- Restore / Ctrl+Z from the macOS Trash know the places of the program's own moves (recorded since 26.12.639) and of Finder's moves only with Full Disk Access (.DS_Store); items trashed by older versions or by other programs cannot be put back. Not tried with the real Trash (tests use a folder).
- Windows Share: when the shell's "Windows.ModernShare" verb is not taken by name, its menu item is invoked by id; not tried on Windows. The macOS Share > More... worked in a real window (both the menu bar and the file list menu); the failure the user saw was not reproduced.
- The sidebar's drag feedback, Macintosh HD (always the root) and AirDrop (sends the selection) were checked in a real window / headless tests.

## Backups while the program is closed (user's request, 20 December 2026): what is left
- A real `--backup` run started by launchd / systemd / schtasks has not been tried (fakes only).
- Remote and cloud targets while closed not tried against real servers; the plugins are loaded by the task only when a job uses a place of theirs (20 December 2026, not tried with a real rclone / Docker); with a master password remote jobs fail while closed, saying so (the password cannot be asked).
- Two task processes saving settings.json at the same moment: their read, merge and save are serialized by `SettingsStore.WithFileLock` (settings.lock) since 20 December 2026; the program's own saves take it too, waiting up to 2 s (since 20 December 2026).
