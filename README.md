# SpaceShift

See every app installed on Windows, where it and its data live, and move any of it to another drive safely, with one-step undo.
SpaceShift also moves your Windows folders (Documents, Downloads…), asks Windows to move Microsoft Store apps, shows your game libraries, and cleans caches and folders that uninstalled apps left behind. English and Arabic (right to left).

SpaceShift was called **Files Save** up to version 1.0. Installing SpaceShift over Files Save replaces it, and your history, settings and undo carry over.

**Version 1.4.** Help in [English](docs/help.md) and [Arabic](docs/help.ar.md), and in the app (Help, bottom left).

## Install

1. Download `SpaceShift-<version>-win-x64.msi` from [Releases](../../releases) (its SHA-256 is in the `.sha256` file next to it).
2. Run it. It installs for all users into `C:\Program Files\SpaceShift` (one administrator prompt) and adds SpaceShift to the Start menu.
3. Windows may show "Windows protected your PC" because SpaceShift isn't code-signed yet: choose **More info > Run anyway**.

Nothing else needs installing: .NET and the Windows App SDK are included. Windows 10 (version 2004 or later) or Windows 11, 64-bit. `sshift.exe`, the command-line version, is installed next to the app.

**Portable:** `SpaceShift-<version>-win-x64.zip` runs from any folder without installing. It has no administrator helper, so to move folders under Program Files you restart it as administrator.

## What it does

- **Home:** drive usage (apps, app data, user folders, other, free), a warning when the system drive runs low, the safe moves that free the most space, and a health summary.
- **Apps:** every desktop and Store app with its icon, location, program and data sizes and a safety rating; search, filters and sorting.
- **App details:** every folder the app uses (Confirmed or Likely), the target drive, and the safety checks, live, before a move. For Store apps, **Move with Windows** asks Windows' own mover to do it.
- **User folders:** move Desktop, Documents, Downloads, Pictures, Music and Videos to another drive the way Windows does it (the Location tab), and move them back. Folders backed up by OneDrive are left alone. Steam and Epic Games libraries are listed with their games and sizes, with how to move them in the launcher.
- **Cleanup:** caches apps rebuild by themselves (browsers, Discord, VS Code, pip, npm, Gradle, Temp, crash dumps…), with a rating, the programs to close first, and Recycle Bin by default. **Look for leftovers** finds folders no installed app seems to use.
- **Uninstaller:** uninstall an app with its own uninstaller (or Windows, for Store apps), then pick what it left behind, such as folders, caches and dead shortcuts, to send to the Recycle Bin. Folders another installed app may use are never shown.
- **Disk map:** scan a drive and see every file as a block sized by the space it takes, with a folder list and file types beside it. Point at a block for its name, path and size; double-click to zoom in. Delete a file or folder from there: it asks first and only ever uses the Recycle Bin.
- **External drives:** USB drives, external disks and memory cards appear when you connect them. Scan one for viruses with Microsoft Defender (and for tricks USB viruses use, such as programs dressed up as photos), see what fills it, or reset it: erase everything and format it anew.
- **History:** every move, undo and cleanup, a link health check, Bring back, and each operation's journaled steps.
- **Settings:** language, theme, Simple or Advanced mode, hash verification, keeping backups, rule updates, **Check for updates**, and **Report a problem**.
- **Updates:** Settings > Updates checks this repository for a newer release. The installed app downloads it, checks that it is signed with the project's key, and runs the installer; the portable copy opens the release page instead.

Interrupted operations are finished or rolled back automatically when the app starts. The last scan shows at once on the next start while a fresh one runs, and apps installed in the past week are marked **New**.

**Administrator moves:** folders under Program Files and ProgramData need admin rights. Windows asks once, and the helper installed with SpaceShift (`SpaceShift.Helper.exe`) does the move. The folder goes into `<drive>:\Program Files (Moved)`, which only administrators can change, so the link in Program Files can't be redirected by other users. The helper only runs from an administrators-only install folder, only obeys `SpaceShift.exe` from that folder, only moves folders from Program Files and ProgramData into that protected folder, and only when nobody but administrators can change the folder, anything inside it or the folder holding it (folders other users can change, common in ProgramData, aren't moved with administrator rights). It re-checks every path itself (no links anywhere on the way) and keeps its own journal in `C:\Program Files\SpaceShift\data`, which only administrators can change. History shows a copy of each of its operations.

**Resetting an external drive** also needs admin rights and goes through the helper. Only drives connected by USB, FireWire or a card slot count as external, never the disk Windows runs from. The helper looks at the drive again right before erasing: it must be the very drive you confirmed (volume, device serial number, size and contents ID), and `format.com` is given the volume's ID, not its letter. A drive that holds moved folders or your Windows folders is refused. A reset can't be undone.

**Link repair:** History checks every moved folder. When a drive got a new letter, or a link was changed to point elsewhere while the data is still there, **Repair link** points it at the data again without copying anything.

## How a move works

1. **Checks:** the folder isn't a Windows or system folder, a folder shared by many apps, or already a link; the target is an empty folder on an internal NTFS drive with enough space; no program has files open (Restart Manager).
2. **Copy:** attributes, timestamps and permissions are kept: the copy gets the original folder's effective permissions, so it is no more open on the new drive than it was before. Links inside the folder are recreated, never followed, and each folder is held open while it is copied so nothing can be swapped for a link.
3. **Verify:** every file's size (or SHA-256 hash, in Advanced mode) must match.
4. **Swap:** the original is renamed to `<folder>.fsbak-<id>`, and a junction is created at the old path pointing to the copy.
5. **Test:** the link must resolve to the copy and read the same.
6. **Clean up:** the backup is deleted (or kept, in Advanced mode).

Every step is written to a SQLite journal (`%LOCALAPPDATA%\SpaceShift\journal.db`) **before** the next one runs. Any failure before step 6 rolls back to the untouched original. After a crash or power cut, recovery finishes or rolls back, deciding from what is actually on disk.

**Undo** copies the data back next to the link, verifies it, swaps the link for the real folder, then removes the copy on the other drive. Changes made after the move are kept.

**User folders** are copied and verified the same way, then Windows is pointed at the copy (`SHSetKnownFolderPath`); no link is left behind. **Store apps** are moved by Windows itself (`PackageManager.MovePackageToVolumeAsync`), which undoes the move on failure. **Cleanup** sends items to the Recycle Bin unless you choose otherwise in Advanced mode, and skips anything in use.

## Privacy

Your app list, history and settings stay in `%LOCALAPPDATA%\SpaceShift`. The app downloads the app rules from this repository once a day (Settings can turn it off), and asks GitHub for the latest release only when you choose **Check for updates**. **Report a problem** opens a pre-filled GitHub issue in your browser with your user name removed; nothing is sent until you submit it.

## App rules

[`rules/apps.json`](rules/apps.json) lists where popular apps keep their data and how safe they are to move. The app only accepts downloaded rules that are signed with the project's key (`rules/apps.json.sig`, ECDSA P-256) and newer than the ones it has. To propose a rule, open an issue or a pull request; a maintainer signs the file:

```powershell
sshift sign-rules rules/apps.json --key <path to the private key>
```

## Command line

```powershell
sshift drives                             # drives, format and free space
sshift scan --sizes                       # every app, its folders, size and rating
sshift show "Discord"                     # one app's folders
sshift traces "Discord"                   # what would be looked for after uninstalling it
sshift check "C:\Path\To\Folder" D:       # safety checks only, changes nothing
sshift move "C:\Path\To\Folder" D:        # moves to D:\Apps\Folder and leaves a link
sshift folders --sizes                    # your Windows folders and where they are
sshift move-folder Downloads D:           # moves Downloads to D:\<user name>\Downloads
sshift cleanup --leftovers                # caches and leftovers, with sizes
sshift clean chrome-cache pip-cache       # to the Recycle Bin (add --delete to delete)
sshift external                           # connected external drives
sshift scan-drive E:                      # viruses (Microsoft Defender) and USB tricks
sshift drive-usage E:                     # what fills an external drive
sshift games                              # Steam and Epic Games libraries
sshift store-move <package family> D:     # asks Windows to move a Store app
sshift history                            # every operation
sshift undo 1                             # bring operation #1 back
sshift health                             # check every moved folder still works
sshift recover                            # finish or roll back interrupted operations
sshift update-rules                       # download newer signed rules
sshift report                             # open a pre-filled problem report
```

## Build from source

Needs the .NET 10 SDK (`build.ps1` uses `D:\Tools\dotnet` when it exists, otherwise `dotnet` on the PATH).

```powershell
.\build.ps1          # build and run the tests
.\release.ps1        # tests, then artifacts\SpaceShift-<version>-win-x64.msi and .zip
.\tools\export-help.ps1   # docs\help.md and docs\help.ar.md from the app's Help strings
```

**Releases for the in-app updater:** the app only installs an update whose MSI is signed with the project's key (the rules key). Set `SPACESHIFT_RELEASE_KEY` to the private key's path before `release.ps1`, which then writes `SpaceShift-<version>-win-x64.msi.sig`, and upload that file with the release. A release without it is still offered, but only as a link to its page.

| Path | What |
| --- | --- |
| `src/SpaceShift.Core/Scanning` | Desktop apps (uninstall registry keys), Store apps (PackageManager), data-folder finder, ratings |
| `src/SpaceShift.Core/FileSystem` | Junctions (P/Invoke), never-touch list, tree copy/verify/delete, drives, open-file detection |
| `src/SpaceShift.Core/Moving` | Pre-flight checks, move engine, undo, recovery, health check |
| `src/SpaceShift.Core/UserFolders` | Known Folder moves with journal and recovery |
| `src/SpaceShift.Core/StoreApps` | Store app moves through Windows |
| `src/SpaceShift.Core/Cleanup` | Cache list (`cleanup.json`), leftover finder, Recycle Bin |
| `src/SpaceShift.Core/Uninstalling` | Running an app's uninstaller, finding and removing what it left behind |
| `src/SpaceShift.Core/DiskMap` | Fast drive scan, block layout and drawing for the disk map |
| `src/SpaceShift.Core/ExternalDrives` | Finding external drives, Defender scan and USB tricks, usage, reset (format) |
| `src/SpaceShift.Core/Games` | Steam and Epic Games library readers |
| `src/SpaceShift.Core/Rules` | Rules loading, signed updates |
| `src/SpaceShift.Core/Updates` | Checking GitHub for a newer release, downloading it, checking its signature |
| `src/SpaceShift.Core/Journal` | SQLite operation journal |
| `src/SpaceShift.Core/Elevation` | The helper's protocol, trust checks and host, and the app's side of it |
| `src/SpaceShift.Cli` | The `sshift` command-line tool |
| `src/SpaceShift.Helper` | `SpaceShift.Helper.exe`, the elevated helper |
| `installer` | The WiX MSI (all users, Program Files) |
| `docs` | Help in English and Arabic, generated from the app's strings |
| `src/SpaceShift.App` | The WinUI 3 app (MVVM, English and Arabic in `Strings/*.resx`) |
| `rules/` | The community rules file and its signature |
| `tests/SpaceShift.Core.Tests` | Failure and simulated power cut at every step, user folder moves against a fake Windows API, cleanup, game manifests, signed rules, string parity |

## License

Free to download and use, but **not open source**: all rights reserved. The code is public so it can be read and checked; it may not be copied, changed, redistributed or reused. See [LICENSE](LICENSE).

## Not built yet

Code signing (`release.ps1` signs everything once a certificate is configured; see the top of that script), a winget listing, and moving games for their launchers.
