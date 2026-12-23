# SpaceShift: Help

How SpaceShift works, what it changes, and what to do if something goes wrong. [العربية](help.ar.md)

## What SpaceShift does

It lists every installed app, shows where the app and its data are stored and how much space they take, and moves them to another drive. Windows and the app keep finding everything at the old path, and every move can be undone.

## What happens when you move a folder

SpaceShift first checks the folder and the target drive. It copies everything with the folder's permissions, checks that the copy matches file by file, then sets the original aside and leaves a link at the old path that points to the copy. Only after the link works is the original deleted. If anything fails before that, the folder is put back exactly as it was.

## Bringing a move back

Open History and choose Bring back next to the move. The data is copied back to its original place, checked, and the copy on the other drive is removed. Changes the app made after the move are kept.

## Administrator permission

Folders in Program Files and ProgramData can only be changed by administrators. When you move one, Windows asks once for permission and a small helper that comes with SpaceShift does the move. The folder goes into "Program Files (Moved)" on the other drive, which only administrators can change, and keeps its permissions. A folder that other users can also change (common in ProgramData) isn't moved with administrator rights, because someone could swap things inside it during the move. The helper checks every folder itself and keeps its own records where only administrators can change them. The portable zip has no helper: there, restart SpaceShift as administrator instead.

## Your Windows folders

Desktop, Documents, Downloads, Pictures, Music and Videos are moved the way Windows itself does it: the files are copied and checked, then Windows is told the folder's new place, so every app finds it there. Folders that OneDrive backs up are left alone; turn off their backup in OneDrive first.

## Store apps and games

Microsoft Store apps are moved by Windows itself; SpaceShift only asks it to. Games are best moved from their launcher (Steam: Settings > Storage), so the launcher keeps updating them. SpaceShift shows where they are and how big they are.

## Cleaning up

Caches are files that apps rebuild by themselves, so removing them is safe; a program may be slower the first time afterwards. Everything goes to the Recycle Bin unless you choose otherwise in Advanced mode, and anything in use is skipped. Folders left behind are never selected for you: check each one before removing it.

## If something goes wrong

If the PC turns off during a move, SpaceShift finishes or undoes it the next time it starts. History checks every moved folder: if a drive got a new letter or a link was changed, choose Repair link. If a drive is missing, reconnect it. To tell us about a problem, use Settings > Report a problem.

## Uninstalling SpaceShift

Moved folders keep working after SpaceShift is removed, because the links are part of Windows. If you want everything back on its original drive, bring the moves back in History before uninstalling. The helper's records stay in the program folder so a later install can still bring moves back.

## Privacy

Your app list, history and settings stay on this PC. SpaceShift downloads the app rules from GitHub once a day, and you can turn that off in Settings. It looks for a new version only when you choose Check for updates. Reporting a problem opens a pre-filled form in your browser with your user name removed; nothing is sent until you submit it.

## Updating SpaceShift

In Settings > Updates, choose Check for updates. If there is a newer version, Download and install fetches it from the project's GitHub page and installs it only if it is signed with the project's key, so nobody else can pass off an installer as an update. SpaceShift closes, the installer opens and Windows asks for administrator permission; your moved folders, history and settings stay as they are. Wait until a move has finished before updating. The portable copy can't update itself: download the new version from the release page instead.

## External drives

Connect a USB drive, external disk or memory card and it appears in External drives. Scan for viruses uses Microsoft Defender, which is part of Windows, and also looks for tricks that USB viruses use, such as programs dressed up as photos. Scanning only reports; nothing is removed unless you choose Remove threats. See what's using space shows the kinds of files and the biggest folders. Reset drive erases everything and formats the drive, and Windows asks for administrator permission. A reset can't be undone. SpaceShift only offers this for drives outside the PC, checks right before erasing that it is still the same drive, and refuses while moved folders or your Windows folders are on it.

## Disk map

Choose a drive in Disk map and select Scan. Every file becomes a block, and the bigger the block, the more space it takes; the colours are file types. Point at a block to see its name, path and size. Click it to find it in the folder list, double-click to zoom in, and right-click to show it in File Explorer. Choose a file type to pick out only those files. The sizes are the space really taken on the disk: a file Windows lists in two places counts once, and files that are only in the cloud or on your phone count as nothing, so the numbers can be lower than in other tools. Hidden from SpaceShift is used space that is in no file SpaceShift may read, such as restore points and folders Windows protects. To delete a file or folder, pick it and select Delete, press the Delete key, or right-click it. SpaceShift asks first, then moves it to the Recycle Bin; the space is free once you empty that. It refuses what Windows, your account or an installed program needs, folders it has moved, and anything the Recycle Bin can't take, because that would be gone for good.

## Uninstalling apps

Choose Uninstall next to an app in Uninstaller. A desktop app is removed by its own uninstaller, so follow the steps in its window; a Store app is removed by Windows together with its data. SpaceShift waits until Windows no longer lists the app, then looks for what was left behind: its install folder, its settings, data and caches, folders you moved with SpaceShift, and shortcuts that lead nowhere. What surely belongs to the app is selected. Folders that are only named like it, or that may hold your own files, are shown but not selected, so look inside first. The selected items go to the Recycle Bin, so you can restore them until you empty it. Folders that another installed app uses, or may use, are not shown. SpaceShift doesn't look in your Documents and doesn't change the Windows registry. A folder moved with administrator rights stays, so bring it back in History before you uninstall its app.
