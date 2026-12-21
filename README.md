# Files Save

See every app installed on Windows, where it and its data live, and move any of it to another drive safely, with one-step undo.
Files Save also moves your Windows folders (Documents, Downloads…), asks Windows to move Microsoft Store apps, shows your game libraries, and cleans caches and folders that uninstalled apps left behind. English and Arabic (right to left).

**Version 0.3.0 (public beta).** It works on real PCs, but it's a beta: read what a move does below, and report anything odd.

## Install

1. Download `FilesSave-0.3.0-beta-win-x64.zip` from [Releases](../../releases) (check its SHA-256 against the `.sha256` file if you like).
2. Unzip it to a folder you keep, for example `C:\Tools\Files Save`.
3. Run `FilesSave.exe`. Windows may show "Windows protected your PC" because the beta isn't code-signed yet: choose **More info > Run anyway**.

Nothing else needs installing: .NET and the Windows App SDK are included. Windows 10 (version 2004 or later) or Windows 11, 64-bit.
The same folder has `fsave.exe`, the command-line version.

## What it does

- **Home:** drive usage (apps, app data, user folders, other, free), a warning when the system drive runs low, the safe moves that free the most space, and a health summary.
- **Apps:** every desktop and Store app with its icon, location, program and data sizes and a safety rating; search, filters and sorting.
- **App details:** every folder the app uses (Confirmed or Likely), the target drive, and the safety checks, live, before a move. For Store apps, **Move with Windows** asks Windows' own mover to do it.
- **User folders:** move Desktop, Documents, Downloads, Pictures, Music and Videos to another drive the way Windows does it (the Location tab), and move them back. Folders backed up by OneDrive are left alone. Steam and Epic Games libraries are listed with their games and sizes, with how to move them in the launcher.
- **Cleanup:** caches apps rebuild by themselves (browsers, Discord, VS Code, pip, npm, Gradle, Temp, crash dumps…), with a rating, the programs to close first, and Recycle Bin by default. **Look for leftovers** finds folders no installed app seems to use.
- **History:** every move, undo and cleanup, a link health check, Bring back, and each operation's journaled steps.
- **Settings:** language, theme, Simple or Advanced mode, hash verification, keeping backups, rule updates, and **Report a problem**.

Interrupted operations are finished or rolled back automatically when the app starts. Folders under Program Files need admin rights; the app offers to restart as administrator.

## How a move works

1. **Checks:** the folder isn't a Windows or system folder, a folder shared by many apps, or already a link; the target is an empty folder on an internal NTFS drive with enough space; no program has files open (Restart Manager).
2. **Copy:** attributes, timestamps and directly-set permissions are kept; links inside the folder are recreated, never followed.
3. **Verify:** every file's size (or SHA-256 hash, in Advanced mode) must match.
4. **Swap:** the original is renamed to `<folder>.fsbak-<id>`, and a junction is created at the old path pointing to the copy.
5. **Test:** the link must resolve to the copy and read the same.
6. **Clean up:** the backup is deleted (or kept, in Advanced mode).

Every step is written to a SQLite journal (`%LOCALAPPDATA%\FilesSave\journal.db`) **before** the next one runs. Any failure before step 6 rolls back to the untouched original. After a crash or power cut, recovery finishes or rolls back, deciding from what is actually on disk.

**Undo** copies the data back next to the link, verifies it, swaps the link for the real folder, then removes the copy on the other drive. Changes made after the move are kept.

**User folders** are copied and verified the same way, then Windows is pointed at the copy (`SHSetKnownFolderPath`); no link is left behind. **Store apps** are moved by Windows itself (`PackageManager.MovePackageToVolumeAsync`), which undoes the move on failure. **Cleanup** sends items to the Recycle Bin unless you choose otherwise in Advanced mode, and skips anything in use.

## Privacy

Your app list, history and settings stay in `%LOCALAPPDATA%\FilesSave`. The only network request is a daily download of the app rules from this repository (Settings can turn it off). **Report a problem** opens a pre-filled GitHub issue in your browser with your user name removed; nothing is sent until you submit it.

## App rules

[`rules/apps.json`](rules/apps.json) lists where popular apps keep their data and how safe they are to move. The app only accepts downloaded rules that are signed with the project's key (`rules/apps.json.sig`, ECDSA P-256) and newer than the ones it has. To propose a rule, open an issue or a pull request; a maintainer signs the file:

```powershell
fsave sign-rules rules/apps.json --key <path to the private key>
```

## Command line

```powershell
fsave drives                         # drives, format and free space
fsave scan --sizes                   # every app, its folders, size and rating
fsave show "Discord"                 # one app's folders
fsave check "C:\Path\To\Folder" D:   # safety checks only, changes nothing
fsave move "C:\Path\To\Folder" D:    # moves to D:\Apps\Folder and leaves a link
fsave folders --sizes                # your Windows folders and where they are
fsave move-folder Downloads D:       # moves Downloads to D:\<user name>\Downloads
fsave cleanup --leftovers            # caches and leftovers, with sizes
fsave clean chrome-cache pip-cache   # to the Recycle Bin (add --delete to delete)
fsave games                          # Steam and Epic Games libraries
fsave store-move <package family> D: # asks Windows to move a Store app
fsave history                        # every operation
fsave undo 1                         # bring operation #1 back
fsave health                         # check every moved folder still works
fsave recover                        # finish or roll back interrupted operations
fsave update-rules                   # download newer signed rules
fsave report                         # open a pre-filled problem report
```

## Build from source

Needs the .NET 10 SDK (`build.ps1` uses `D:\Tools\dotnet` when it exists, otherwise `dotnet` on the PATH).

```powershell
.\build.ps1          # build and run the tests
.\release.ps1        # tests, then artifacts\FilesSave-<version>-win-x64.zip
```

| Path | What |
| --- | --- |
| `src/FilesSave.Core/Scanning` | Desktop apps (uninstall registry keys), Store apps (PackageManager), data-folder finder, ratings |
| `src/FilesSave.Core/FileSystem` | Junctions (P/Invoke), never-touch list, tree copy/verify/delete, drives, open-file detection |
| `src/FilesSave.Core/Moving` | Pre-flight checks, move engine, undo, recovery, health check |
| `src/FilesSave.Core/UserFolders` | Known Folder moves with journal and recovery |
| `src/FilesSave.Core/StoreApps` | Store app moves through Windows |
| `src/FilesSave.Core/Cleanup` | Cache list (`cleanup.json`), leftover finder, Recycle Bin |
| `src/FilesSave.Core/Games` | Steam and Epic Games library readers |
| `src/FilesSave.Core/Rules` | Rules loading, signed updates |
| `src/FilesSave.Core/Journal` | SQLite operation journal |
| `src/FilesSave.Cli` | The `fsave` command-line tool |
| `src/FilesSave.App` | The WinUI 3 app (MVVM, English and Arabic in `Strings/*.resx`) |
| `rules/` | The community rules file and its signature |
| `tests/FilesSave.Core.Tests` | Failure and simulated power cut at every step, user folder moves against a fake Windows API, cleanup, game manifests, signed rules, string parity |

## License

Free to download and use, but **not open source**: all rights reserved. The code is public so it can be read and checked; it may not be copied, changed, redistributed or reused. See [LICENSE](LICENSE).

## Not built yet

A separate elevated helper (today the whole app restarts as administrator), a cached scan for instant start, an installer, code signing, and moving games for the launcher.
