# Files Save

See every app installed on Windows, where it and its data live, and move any of it to another drive safely, with one-step undo.
This is **Phase 1 (Prototype)** of the [PRD](https://claude.ai/artifact/Su4US6MYeeC4pHd9vm8bho): the scanner, the move engine with its crash-safe journal, and a command-line tool. The WinUI interface ([Figma designs](https://www.figma.com/design/QvUz0jWxBldz0Dg2QGQr1O)) is Phase 2.

## Build and test

Needs the .NET 10 SDK. On this PC it is installed in `D:\Tools\dotnet`.

```powershell
.\build.ps1
```

## Use

```powershell
$fsave = ".\src\FilesSave.Cli\bin\Debug\net10.0-windows10.0.19041.0\fsave.exe"
& $fsave drives                       # drives, format and free space
& $fsave scan --sizes                 # every app, its folders, size and rating
& $fsave show "Discord"               # one app's folders
& $fsave check "C:\Path\To\Folder" D: # safety checks only, changes nothing
& $fsave move "C:\Path\To\Folder" D:  # moves to D:\Apps\Folder and leaves a link
& $fsave history                      # every operation
& $fsave undo 1                       # bring operation #1 back
& $fsave health                       # check every moved folder still works
& $fsave recover                      # finish or roll back interrupted operations
```

Folders under Program Files or ProgramData need an administrator terminal (the elevated helper comes later).

## How a move works

1. **Checks:** the folder isn't a Windows or system folder or already a link; the target is an empty folder on an internal NTFS drive with enough space; no program has files open (Restart Manager).
2. **Copy:** attributes, timestamps and directly-set permissions are kept; links inside the folder are recreated, never followed.
3. **Verify:** every file's size (or SHA-256 hash with `--hash`) must match.
4. **Swap:** the original is renamed to `<folder>.fsbak-<id>`, and a junction is created at the old path pointing to the copy.
5. **Test:** the link must resolve to the copy and read the same.
6. **Clean up:** the backup is deleted (or kept with `--keep-backup`).

Every step is written to a SQLite journal (`%LOCALAPPDATA%\FilesSave\journal.db`) **before** the next one runs. Any failure before step 6 rolls back to the untouched original. After a crash or power cut, `recover` finishes or rolls back, deciding from what is actually on disk.

**Undo** (`undo <id>`) copies the data back next to the link, verifies it, swaps the link for the real folder, then removes the copy on the other drive. Changes made after the move are kept.

## Layout

| Path | What |
| --- | --- |
| `src/FilesSave.Core/Scanning` | Desktop apps (uninstall registry keys), Store apps (PackageManager), data-folder finder, ratings |
| `src/FilesSave.Core/Rules/apps.json` | Community rules: known apps' folders and how safe they are to move |
| `src/FilesSave.Core/FileSystem` | Junctions (P/Invoke), never-touch list, tree copy/verify/delete, drives, open-file detection |
| `src/FilesSave.Core/Moving` | Pre-flight checks, move engine, undo, recovery, health check |
| `src/FilesSave.Core/Journal` | SQLite operation journal |
| `src/FilesSave.Cli` | The `fsave` command-line tool |
| `tests/FilesSave.Core.Tests` | 56 tests, including failure and simulated power-cut at every step |

## Not in Phase 1 yet

Moving Store apps (Windows' own move API), user folders (Known Folder API), game libraries, the elevated helper, caches/leftover cleanup, and the WinUI app.
