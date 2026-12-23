# Changelog

## Unreleased

**New**
- **Uninstaller:** a new page that uninstalls an app and then clears away what it leaves behind.
  - A desktop app is removed by its own uninstaller, a Store app by Windows. SpaceShift waits until Windows no longer lists the app.
  - Then it looks for the app's install folder, settings, data, caches, folders you moved with SpaceShift, and shortcuts that lead nowhere. What surely belongs to the app is selected; folders that are only named like it, or that may hold your own files, are not.
  - Everything goes to the Recycle Bin, and History keeps a record. Folders another installed app uses, or may use, are never shown.
- `sshift traces <app>` shows what would be looked for, without changing anything.

**Fixed**
- **Disk map:** after a Store app was moved to a drive, nothing on that drive could be deleted. Now only the drive's WindowsApps folder is protected.
- **App details:** a folder found only by name no longer takes the place of a confirmed folder inside it. Chrome's data, for example, showed as Likely and couldn't be moved in Simple mode.

## 1.3.0

**New**
- **External drives:** a new page for USB drives, external disks and memory cards. A notice offers a scan when one is connected.
  - **Scan for viruses** checks every file with Microsoft Defender and looks for common USB tricks (autorun programs, programs dressed up as documents, shortcuts that run commands, files standing in for hidden folders). It only reports; **Remove threats** lets Defender act.
  - **See what's using space** shows the kinds of files and the biggest folders.
  - **Reset drive** erases everything and formats the drive (exFAT, NTFS, or FAT32 up to 32 GB), quickly or by overwriting it all. Windows asks for administrator permission. Drives that hold moved folders or your Windows folders are refused.
- `sshift external`, `scan-drive` and `drive-usage`.
- **Disk map:** a new page that shows what fills a drive as a map of blocks, one per file, next to a folder list and a list of file types.
  - Point at a block to see the file's name, path and size. Click to find it in the list, double-click to zoom in, right-click to show it in File Explorer or copy its path.
  - Choose a file type to pick out only those files on the map.
  - Sizes are the space really taken: files Windows lists in two places count once, and cloud-only files count as nothing. Used space that can't be read is shown as its own block.
  - **Delete** a file or folder with the button, the Delete key or the right-click menu. After a question it goes to the Recycle Bin, never straight off the disk, and History keeps a record. What Windows, your account or an installed program needs is refused, and so are folders SpaceShift moved and anything the Recycle Bin can't take.

## 1.2.0

**New**
- **Check for updates** in Settings > Updates. The installed app downloads a newer release from GitHub, installs it only if the installer is signed with the project's key (the signature also covers the file name, so an old installer can't be passed off as a new one), and runs the installer after you confirm. It waits while a move is running or unfinished. The portable copy opens the release page instead. Nothing is checked unless you ask.
- The installer's last page has **Open SpaceShift** (ticked), so the app opens again after an update.
- `sshift sign-release` signs a release installer; `release.ps1` does it when `SPACESHIFT_RELEASE_KEY` is set.

**Changed**
- The rules button in Settings is now **Check for new rules**, so it isn't confused with checking for app updates.

## 1.1.0

**Changed**
- **New name and icon:** Files Save is now **SpaceShift**, with a new icon (three usage bars). The program files are `SpaceShift.exe`, `SpaceShift.Helper.exe` and `sshift.exe` (the command line, before `fsave.exe`), and it installs into `C:\Program Files\SpaceShift`. Installing it replaces Files Save.
- Your data moves with it: the first start renames `%LOCALAPPDATA%\FilesSave` to `%LOCALAPPDATA%\SpaceShift` (settings, history, undo), and the first administrator move takes over the helper's journal from `C:\Program Files\Files Save\data`, so earlier administrator moves can still be undone.

**New**
- **What's in Other?** on Home: what the "Other" part of a drive is made of (Windows, the page and hibernation files, program folders, temporary files…).
- Home follows the Simple/Advanced switch.

**Fixed**
- Apps that share one install folder (such as Office products) are no longer offered as separate moves, and the same folder is never recommended twice. Microsoft Office products are marked as not movable.

## 1.0.0

**New**
- **Installer:** an MSI that installs for all users into Program Files, with a Start menu entry and an uninstaller. The portable zip is still available.
- **Administrator helper:** moves under Program Files and ProgramData no longer restart the whole app as administrator. Windows asks once per batch and `FilesSave.Helper.exe` does the move. The helper only runs from the install folder and only obeys `FilesSave.exe` from that folder. It re-checks every path itself and keeps its own journal where only administrators can change it, so editing the app's files can't steer it. Interrupted administrator moves are finished from a notice on Home.
- **Link repair:** when a drive gets a new letter, or a link is changed to point elsewhere while the data is still there, History offers **Repair link**, which points the link at the data again without copying anything.
- **Faster start:** the last scan shows at once while a fresh one runs. Apps installed in the past week are marked **New**, with a filter on the Apps page.
- **Copy path** next to every folder.
- **Help** in English and Arabic, in the app and in `docs/`.
- `release.ps1` signs the app, helper and MSI once a code-signing certificate is configured.

**Security**
- A moved folder now keeps its original effective permissions on the new drive. Before, it took the target drive's permissions, and many drive roots let every user change everything. This affected all moves in earlier versions: moved app data could become readable by other users, and moved program folders writable by them.
- Folders from Program Files and ProgramData go into `<drive>:\Program Files (Moved)`, which only administrators can change, so other users can't redirect the link in Program Files.
- Copying, checking and deleting hold each folder open while working inside it and refuse paths that lead through a link, so a folder can't be swapped for a link during a move. Rollback compares where paths really lead before deleting anything. Moves refuse paths with a link on the way.
- Folders that users other than administrators can change (inside, or the folder holding them; common in ProgramData) are no longer moved with administrator rights, since they could be tampered with during the move.
- The helper only moves folders from Program Files and ProgramData into the protected folder, always keeps permissions, refuses existing targets, checks that its own folder is administrators-only, connects at identification level, and limits message size. Startup hooks are turned off in all Files Save programs.

**Changed**
- The title bar no longer says Beta.

## 0.3.0-beta (public beta)

**New**
- **User folders:** move Desktop, Documents, Downloads, Pictures, Music and Videos to another drive the way Windows does (Known Folder API), and move them back. Copy and verify first; Windows is switched only after the copy checks out; the old copy is removed last. Interrupted moves are finished or rolled back at the next start. Folders backed up by OneDrive are left alone.
- **Store apps:** "Move with Windows" asks Windows' own package mover to move a Microsoft Store app to another drive.
- **Game libraries:** Steam (all library folders) and Epic Games games are listed with their sizes and where they are, with how to move them in the launcher.
- **Cleanup:** 14 known caches with a safety rating, the programs to close first, and Recycle Bin by default; files from the last day in Temp are kept. "Look for leftovers" finds folders in AppData, ProgramData and Program Files that no installed app seems to use and that haven't changed for 3 months (never selected for you).
- **Rule updates:** the app rules can update from GitHub once a day. Only files signed with the project's key and newer than the built-in ones are used.
- **Report a problem:** opens a pre-filled GitHub issue in the browser (app and Windows version, recent errors, user name removed). Nothing is sent until you submit it. Offered when a move fails and in Settings.
- History shows user folder moves, Store app moves and cleanups.
- `fsave`: `folders`, `move-folder`, `cleanup`, `clean`, `games`, `store-move`, `update-rules`, `report`, `new-rules-key`, `sign-rules`.

**Changed**
- The journal gains a `tag` column; journals from 0.2 are upgraded in place.
- Settings explains the one network request (rule updates) and lets you turn it off.

## 0.2.0 (alpha)

The WinUI 3 app: Home, Apps, App details, Move with progress and Cancel, History with health check and Bring back, Settings; English and Arabic; Simple and Advanced modes.

## 0.1.0 (prototype)

Scanner, rules, move engine with journal, undo and crash recovery, and the `fsave` command line.
