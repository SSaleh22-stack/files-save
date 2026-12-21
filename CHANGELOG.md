# Changelog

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
