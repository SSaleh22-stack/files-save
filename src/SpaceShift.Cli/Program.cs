using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SpaceShift.Core;
using SpaceShift.Core.ExternalDrives;
using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Models;
using SpaceShift.Core.Moving;
using SpaceShift.Core.Scanning;
using SpaceShift.Core.Sizing;
using SpaceShift.Core.Cleanup;
using SpaceShift.Core.Games;
using SpaceShift.Core.Rules;
using SpaceShift.Core.StoreApps;
using SpaceShift.Core.Uninstalling;
using SpaceShift.Core.UserFolders;

namespace SpaceShift.Cli;

public static class Program
{
    private const string Usage = """
        sshift: see where your apps live and move them to another drive safely.

        Usage: sshift <command> [arguments] [options]

        Commands
          drives                          Drives with their format and free space
          scan [--sizes] [--json] [--find <text>] [--no-store]
                                          Every installed app, where it lives and how safe it is to move
          show <app name or id>           One app's folders, with sizes
          traces <app name or id>         What would be looked for after uninstalling an app; changes nothing
          size <folder>                   Size of one folder
          check <folder> <target>         Run the safety checks only; changes nothing
          move <folder> <target> [--hash] [--keep-backup] [--yes]
                                          Move a folder and leave a link at the old path
          history                         Every move, undo and its result
          steps <operation id>            The journaled steps of one operation
          undo <operation id> [--yes]     Bring a moved folder back to where it was
          recover                         Finish or roll back operations that were interrupted
          health                          Check that every moved folder still works

          folders [--sizes]               Your Windows folders (Documents, Downloads...) and where they are
          move-folder <name> <target> [--yes]
                                          Move a Windows folder the way Windows does it (no link left behind)
          cleanup [--leftovers]           Caches that are safe to remove, and folders no app seems to use
          clean <item id>... [--delete] [--yes]
                                          Remove caches by id (to the Recycle Bin unless --delete)
          external                        Connected USB drives, external disks and memory cards
          scan-drive <drive>              Check an external drive for viruses (Microsoft Defender) and USB tricks
          drive-usage <drive>             What fills an external drive
          games                           Steam and Epic Games libraries and their games
          store-move <package family> <drive> [--yes]
                                          Move a Microsoft Store app with Windows' own mover
          update-rules                    Download newer, signed app rules
          report                          Open a pre-filled problem report on GitHub (nothing is sent until you submit it)

          new-rules-key <folder>          (maintainers) Create a rules signing key pair
          sign-rules <apps.json> --key <private.pem>
                                          (maintainers) Write apps.json.sig next to the rules file
          sign-release <installer.msi> --key <private.pem>
                                          (maintainers) Write <installer>.sig, which the app's updater requires

        <target> can be a full folder path, or just a drive such as D: (then D:\Apps\<folder name> is used;
        for move-folder D:\<user name>\<folder> is used).

        Options
          --data <folder>                 Where the journal is kept (default %LOCALAPPDATA%\SpaceShift)
          --hash                          Verify copies by SHA-256 hash, not only by size
          --keep-backup                   Keep the original as <folder>.fsbak-<id> after moving
          --yes                           Don't ask for confirmation
        """;

    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var a = new Args(args);
        if (a.Command is null or "help" or "--help" or "-h" or "/?")
        {
            Console.WriteLine(Usage);
            return a.Command is null ? 2 : 0;
        }

        using var cts = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cts.Cancel();
            Ui.Warn("Cancelling… (a move in progress is rolled back)");
        };

        try
        {
            return a.Command switch
            {
                "drives" => Drives(),
                "scan" => await ScanAsync(a, cts.Token),
                "show" => await ShowAsync(a, cts.Token),
                "traces" => Traces(a, cts.Token),
                "size" => Size(a),
                "check" => Check(a),
                "move" => await MoveAsync(a, cts.Token),
                "history" => History(a),
                "steps" => Steps(a),
                "undo" => await UndoAsync(a, cts.Token),
                "recover" => Recover(a, quietWhenNothing: false),
                "health" => Health(a),
                "folders" => Folders(a),
                "move-folder" => await MoveFolderAsync(a, cts.Token),
                "cleanup" => await CleanupAsync(a, cts.Token),
                "clean" => Clean(a, cts.Token),
                "external" => External(),
                "scan-drive" => await ScanDriveAsync(a, cts.Token),
                "drive-usage" => DriveUsage(a, cts.Token),
                "games" => Games(),
                "store-move" => await StoreMoveAsync(a, cts.Token),
                "update-rules" => await UpdateRulesAsync(cts.Token),
                "report" => ReportProblem(),
                "new-rules-key" => NewRulesKey(a),
                "sign-rules" => SignRules(a),
                "sign-release" => SignRelease(a),
                _ => Unknown(a.Command),
            };
        }
        catch (UsageException ex)
        {
            Ui.Error(ex.Message);
            Console.WriteLine("Run 'sshift help' for usage.");
            return 2;
        }
        catch (UnauthorizedAccessException ex)
        {
            Ui.Error(ex.Message);
            Console.WriteLine("Folders under Program Files and ProgramData need an administrator terminal.");
            return 1;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            Ui.Error(ex.Message);
            return 1;
        }
    }

    private static int Unknown(string command)
    {
        Ui.Error($"Unknown command '{command}'.");
        Console.WriteLine("Run 'sshift help' for usage.");
        return 2;
    }

    // ---------------------------------------------------------------- read-only commands

    private static int Drives()
    {
        Ui.Table(
            ["Drive", "Type", "Format", "Free", "Size", "Label"],
            Volumes.All().Select(v => new[]
            {
                v.Root, v.DriveType.ToString(), v.Format ?? "—",
                v.IsReady ? Bytes.Format(v.FreeBytes) : "—",
                v.IsReady ? Bytes.Format(v.TotalBytes) : "not ready",
                v.Label ?? "",
            }));
        return 0;
    }

    private static async Task<int> ScanAsync(Args a, CancellationToken ct)
    {
        var watch = Stopwatch.StartNew();
        var apps = new AppInventory(RulesUpdater.LoadBest()).Scan(includeStoreApps: !a.Flag("no-store"));
        if (a.Option("find") is { } find)
            apps = apps.Where(x => x.Name.Contains(find, StringComparison.OrdinalIgnoreCase)
                                   || (x.Publisher?.Contains(find, StringComparison.OrdinalIgnoreCase) ?? false)).ToList();

        bool sizes = a.Flag("sizes");
        if (sizes)
        {
            int total = apps.Sum(x => x.Locations.Count);
            await AppInventory.MeasureAsync(apps, 4, new InlineProgress<int>(n => Ui.Progress($"Measuring folders {n}/{total}")), ct);
            Ui.ClearProgress();
            apps = apps.OrderByDescending(x => x.TotalSizeBytes ?? 0).ToList();
        }

        if (a.Flag("json"))
        {
            Console.WriteLine(JsonSerializer.Serialize(apps, JsonOut));
            return 0;
        }

        Ui.Table(
            sizes ? ["App", "Type", "Folders", "Size", "Rating", "Install folder"] : ["App", "Type", "Folders", "Rating", "Install folder"],
            apps.Select(x =>
            {
                var cells = new List<string>
                {
                    Ui.Trim(x.Name, 38),
                    x.Kind == AppKind.Store ? "Store" : x.Scope == AppScope.User ? "Desktop (you)" : "Desktop",
                    x.Locations.Count.ToString(),
                };
                if (sizes) cells.Add(Bytes.Format(x.TotalSizeBytes));
                cells.Add(RatingText(x.Rating));
                cells.Add(Ui.Trim(x.InstallLocation ?? "—", 60));
                return cells.ToArray();
            }));
        Console.WriteLine();
        Console.WriteLine($"{apps.Count} apps in {watch.Elapsed.TotalSeconds:0.0} s. Use 'sshift show <name>' for an app's folders.");
        return 0;
    }

    /// <summary>The one app the person means, or null after saying why there isn't one.</summary>
    private static InstalledApp? FindApp(string query, IReadOnlyList<InstalledApp> apps)
    {
        var matches = apps.Where(x => x.Id.Equals(query, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0)
            matches = apps.Where(x => x.Name.Equals(query, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0)
            matches = apps.Where(x => x.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        if (matches.Count == 0)
        {
            Ui.Error($"No app matches '{query}'.");
            return null;
        }
        if (matches.Count > 1)
        {
            Console.WriteLine($"{matches.Count} apps match '{query}':");
            foreach (var m in matches.Take(20)) Console.WriteLine($"  {m.Name}   ({m.Id})");
            Console.WriteLine("Use the full name or the id in brackets.");
            return null;
        }
        return matches[0];
    }

    private static async Task<int> ShowAsync(Args a, CancellationToken ct)
    {
        var apps = new AppInventory(RulesUpdater.LoadBest()).Scan();
        if (FindApp(a.Positional(0, "app name or id"), apps) is not { } app) return 1;
        await AppInventory.MeasureAsync([app], 4, null, ct);

        Console.WriteLine();
        Ui.Heading(app.Name);
        Console.WriteLine($"  {string.Join(" · ", new[] { app.Publisher, app.Version is null ? null : "Version " + app.Version, app.Kind == AppKind.Store ? "Store app" : "Desktop app", app.InstallDate?.ToString("d MMM yyyy") }.Where(s => !string.IsNullOrEmpty(s)))}");
        Console.WriteLine($"  Id: {app.Id}");
        Console.Write("  Rating: ");
        Ui.Rating(app.Rating);
        Console.WriteLine($"  {app.RatingReason}");
        Console.WriteLine($"  Total: {Bytes.Format(app.TotalSizeBytes)}");
        Console.WriteLine();

        Ui.Table(
            ["Folder", "Kind", "Confidence", "Size", "Path"],
            app.Locations.Select(l => new[]
            {
                l.IsLink ? "linked" : "",
                l.Kind.ToString(),
                l.Confidence.ToString(),
                Bytes.Format(l.SizeBytes),
                l.IsLink ? $"{l.Path} → {l.LinkTarget}" : l.Path,
            }));
        if (app.Locations.Count == 0) Console.WriteLine("  No folders found for this app.");
        Console.WriteLine();
        Console.WriteLine("Move a folder with: sshift move \"<path>\" D:");
        return 0;
    }

    /// <summary>The app is still installed, so this shows its folders as they are now, not only what an uninstaller would leave.</summary>
    private static int Traces(Args a, CancellationToken ct)
    {
        var apps = new AppInventory(RulesUpdater.LoadBest()).Scan();
        if (FindApp(a.Positional(0, "app name or id"), apps) is not { } app) return 1;
        using var journal = OpenJournal(a);
        var scan = new AppTraceFinder(app, apps, journal).Find(ct);

        Console.WriteLine();
        Ui.Heading(app.Name);
        Console.WriteLine("  Uninstaller: " + (app.Kind == AppKind.Store ? "Windows (Store app)"
            : !UninstallCommand.IsOffered(app) ? "none; Windows doesn't offer to remove it"
            : UninstallCommand.Parse(app.UninstallCommand) is { } command ? $"{command.Program} {command.Arguments}" : "missing"));
        Console.WriteLine();
        Ui.Table(
            ["Selected", "Kind", "Confidence", "Size", "Path"],
            scan.Traces.Select(t => new[] { t.IsSuggested ? "yes" : "", t.IsShortcut ? "Shortcut" : t.Kind.ToString(), t.Confidence.ToString(), Bytes.Format(t.Bytes), t.Path }));
        if (scan.Traces.Count == 0) Console.WriteLine("  Nothing that is only this app's was found.");
        foreach (var move in scan.AdminMoves) Ui.Warn($"{move.Source} was moved to {move.Target} with administrator rights; bring it back first (operation {move.Id}).");
        return 0;
    }

    private static int Size(Args a)
    {
        var path = a.Positional(0, "folder");
        var size = FolderSizer.Measure(path);
        Console.WriteLine($"{Bytes.Format(size.Bytes)}  ({size.Files:N0} files, {size.Directories:N0} folders{(size.Inaccessible > 0 ? $", {size.Inaccessible} unreadable" : "")})");
        return 0;
    }

    private static int Check(Args a)
    {
        var source = a.Positional(0, "folder");
        var target = ResolveTarget(source, a.Positional(1, "target"));
        var result = PreflightChecker.Check(source, target, OptionsFrom(a));
        PrintChecks(result);
        Console.WriteLine();
        if (result.Passed) Ui.Ok($"Ready to move to {target}.");
        else Ui.Error("Not ready. Nothing was changed.");
        return result.Passed ? 0 : 1;
    }

    // ---------------------------------------------------------------- changing commands

    private static async Task<int> MoveAsync(Args a, CancellationToken ct)
    {
        var source = PathSafety.Normalize(a.Positional(0, "folder"));
        var target = ResolveTarget(source, a.Positional(1, "target"));
        var options = OptionsFrom(a);

        using var journal = OpenJournal(a);
        var engine = new MoveEngine(journal);
        Recover(engine, quietWhenNothing: true, journal);

        Console.WriteLine($"Move {source}");
        Console.WriteLine($"  to {target}");
        Console.WriteLine();
        var preflight = engine.Check(source, target, options);
        PrintChecks(preflight);
        Console.WriteLine();
        if (!preflight.Passed)
        {
            Ui.Error("Not moved: fix the failed checks first. Nothing was changed.");
            return 1;
        }

        Console.WriteLine($"This copies {Bytes.Format(preflight.SourceBytes)}, verifies it{(options.Verify == VerifyMode.Hashes ? " by hash" : "")}, then replaces the folder with a link to the copy.");
        Console.WriteLine(options.KeepBackup
            ? "The original is kept as a backup."
            : "The original is deleted only after the link works. You can undo it later with 'sshift undo'.");
        if (!Confirm(a, "Move it?")) return 1;

        var watch = Stopwatch.StartNew();
        var result = await engine.MoveAsync(source, target, options, ProgressPrinter(watch), ct);
        Ui.ClearProgress();
        return Report(result, "sshift undo " + result.OperationId);
    }

    private static async Task<int> UndoAsync(Args a, CancellationToken ct)
    {
        if (!long.TryParse(a.Positional(0, "operation id"), out var id))
            throw new UsageException("The operation id must be a number (see 'sshift history').");

        using var journal = OpenJournal(a);
        var engine = new MoveEngine(journal);
        Recover(engine, quietWhenNothing: true, journal);

        var move = journal.Get(id);
        if (move is null)
        {
            Ui.Error($"Operation {id} not found.");
            return 1;
        }
        if (move.Kind == OperationKind.MoveStoreApp)
        {
            Ui.Error("Windows moved this Store app. To move it back, use Settings > Apps > Installed apps > the app > Move.");
            return 1;
        }
        Console.WriteLine($"Bring back {move.Source}");
        Console.WriteLine($"     from {move.Target}");
        if (!Confirm(a, "Bring it back?")) return 1;

        var watch = Stopwatch.StartNew();
        var result = move.Kind == OperationKind.MoveUserFolder
            ? await new UserFolderMover(journal).BringBackAsync(id, ProgressPrinter(watch), ct)
            : await engine.BringBackAsync(id, ProgressPrinter(watch), ct);
        Ui.ClearProgress();
        return Report(result, null);
    }

    private static int Recover(Args a, bool quietWhenNothing)
    {
        using var journal = OpenJournal(a);
        return Recover(new MoveEngine(journal), quietWhenNothing, journal);
    }

    private static int Recover(MoveEngine engine, bool quietWhenNothing, OperationJournal? journal = null)
    {
        var items = engine.Recover().ToList();
        if (journal is not null)
        {
            items.AddRange(new UserFolderMover(journal).Recover());
            items.AddRange(StoreAppMover.Recover(journal));
        }
        if (items.Count == 0)
        {
            if (!quietWhenNothing) Ui.Ok("Nothing to recover: no operation was interrupted.");
            return 0;
        }
        foreach (var item in items)
        {
            if (item.To == OperationState.NeedsAttention) Ui.Warn($"#{item.OperationId}: {item.Message}");
            else Ui.Ok($"#{item.OperationId}: {item.Message}");
        }
        return items.Any(i => i.To == OperationState.NeedsAttention) ? 1 : 0;
    }

    private static int History(Args a)
    {
        using var journal = OpenJournal(a);
        var ops = journal.List(100);
        if (ops.Count == 0)
        {
            Console.WriteLine("Nothing moved yet.");
            return 0;
        }
        Ui.Table(
            ["#", "When", "What", "Size", "Result", "From → To"],
            ops.Select(o => new[]
            {
                o.Id.ToString(),
                o.CreatedUtc.ToLocalTime().ToString("d MMM HH:mm"),
                o.Kind switch
                {
                    OperationKind.Move => "Move",
                    OperationKind.BringBack => "Bring back",
                    OperationKind.MoveUserFolder => "Move " + o.Tag,
                    OperationKind.MoveStoreApp => "Move Store app",
                    OperationKind.Cleanup => "Clean up",
                    OperationKind.ResetDrive => "Reset drive",
                    OperationKind.Recycle => "Delete",
                    _ => o.Kind.ToString(),
                },
                Bytes.Format(o.Bytes),
                o.State.ToString(),
                Ui.Trim($"{o.Source} → {o.Target}", 90),
            }));
        Console.WriteLine();
        Console.WriteLine("Undo a completed move with 'sshift undo <#>'. See every step with 'sshift steps <#>'.");
        return 0;
    }

    private static int Steps(Args a)
    {
        if (!long.TryParse(a.Positional(0, "operation id"), out var id))
            throw new UsageException("The operation id must be a number.");
        using var journal = OpenJournal(a);
        var op = journal.Get(id);
        if (op is null)
        {
            Ui.Error($"Operation {id} not found.");
            return 1;
        }
        Console.WriteLine($"#{op.Id} {op.Kind}: {op.Source} → {op.Target}  [{op.State}]");
        foreach (var step in journal.Steps(id))
            Console.WriteLine($"  {step.AtUtc.ToLocalTime():HH:mm:ss}  {step.State,-16} {step.Message}");
        return 0;
    }

    private static int Health(Args a)
    {
        using var journal = OpenJournal(a);
        var items = HealthChecker.Check(journal);
        if (items.Count == 0)
        {
            Console.WriteLine("No moved folders to check.");
            return 0;
        }
        foreach (var item in items)
        {
            if (item.Status == LinkHealth.Ok) Ui.Ok($"#{item.Move.Id} {item.Detail}");
            else Ui.Error($"#{item.Move.Id} {item.Status}: {item.Detail}");
        }
        int broken = items.Count(i => i.Status != LinkHealth.Ok);
        Console.WriteLine();
        Console.WriteLine(broken == 0 ? $"All {items.Count} moved folders work." : $"{broken} of {items.Count} need attention.");
        return broken == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- Windows folders

    private static int Folders(Args a)
    {
        using var journal = OpenJournal(a);
        var list = new UserFolderMover(journal).List(a.Flag("sizes"));
        Ui.Table(
            ["Folder", "Where", "Size", "Note"],
            list.Select(f => new[]
            {
                f.Folder.ToString(), f.Path, f.SizeBytes is { } s ? Bytes.Format(s) : "",
                f.BackedUpByOneDrive ? "Backed up by OneDrive" : f.IsDefault ? "" : "Already moved",
            }));
        return 0;
    }

    private static async Task<int> MoveFolderAsync(Args a, CancellationToken ct)
    {
        var name = a.Positional(0, "folder name (Desktop, Documents, Downloads, Pictures, Music or Videos)");
        if (!Enum.TryParse<UserFolder>(name, ignoreCase: true, out var folder))
            throw new UsageException($"'{name}' isn't one of Desktop, Documents, Downloads, Pictures, Music, Videos.");
        var targetArg = a.Positional(1, "target").Trim().Trim('"');
        var target = targetArg.Length is 2 or 3 && targetArg[1] == ':'
            ? UserFolderMover.SuggestTarget(folder, targetArg[..2].ToUpperInvariant())
            : PathSafety.Normalize(targetArg);
        var options = OptionsFrom(a);

        using var journal = OpenJournal(a);
        var mover = new UserFolderMover(journal);
        Recover(new MoveEngine(journal), quietWhenNothing: true, journal);

        Console.WriteLine($"Move your {folder} folder to {target}");
        Console.WriteLine();
        var preflight = mover.Check(folder, target, options);
        PrintChecks(preflight);
        Console.WriteLine();
        if (!preflight.Passed)
        {
            Ui.Error("Not moved: fix the failed checks first. Nothing was changed.");
            return 1;
        }
        Console.WriteLine($"This copies {Bytes.Format(preflight.SourceBytes)}, verifies it, then tells Windows the folder's new place.");
        if (!Confirm(a, "Move it?")) return 1;

        var watch = Stopwatch.StartNew();
        var result = await mover.MoveAsync(folder, target, options, ProgressPrinter(watch), ct);
        Ui.ClearProgress();
        return Report(result, "sshift undo " + result.OperationId);
    }

    // ---------------------------------------------------------------- cleanup

    private static async Task<int> CleanupAsync(Args a, CancellationToken ct)
    {
        Ui.Progress("Measuring caches…");
        var caches = Cleaner.FindCaches(ct: ct);
        Ui.ClearProgress();
        Ui.Heading("Caches");
        Ui.Table(
            ["Id", "Cache", "Size", "Rating", "Note"],
            caches.Select(c => new[]
            {
                c.Id, c.Name, Bytes.Format(c.Bytes), RatingText(c.Rating),
                c.RunningProcesses.Count > 0 ? "Close " + string.Join(", ", c.RunningProcesses) + " first" : Ui.Trim(c.Note, 60),
            }));
        Console.WriteLine($"Total {Bytes.Format(caches.Sum(c => c.Bytes))}. Remove with: sshift clean <id> [<id>...]");

        if (a.Flag("leftovers"))
        {
            Ui.Progress("Looking for leftovers…");
            var apps = await Task.Run(() => new AppInventory(RulesUpdater.LoadBest()).Scan(), ct);
            var leftovers = new LeftoverFinder(apps).Find(ct);
            Ui.ClearProgress();
            Console.WriteLine();
            Ui.Heading("Folders no installed app seems to use (check each one before removing it)");
            Ui.Table(
                ["Folder", "Size", "Last changed"],
                leftovers.Select(l => new[] { l.Paths[0], Bytes.Format(l.Bytes), l.LastModifiedUtc?.ToLocalTime().ToString("d MMM yyyy") ?? "" }));
        }
        return 0;
    }

    private static int Clean(Args a, CancellationToken ct)
    {
        var ids = a.AllPositional().ToList();
        if (ids.Count == 0) throw new UsageException("Name at least one cache id (see 'sshift cleanup').");
        var caches = Cleaner.FindCaches(ct: ct).ToDictionary(c => c.Id, StringComparer.OrdinalIgnoreCase);
        var unknown = ids.Where(i => !caches.ContainsKey(i)).ToList();
        if (unknown.Count > 0) throw new UsageException("Unknown or empty cache id: " + string.Join(", ", unknown));
        bool recycle = !a.Flag("delete");
        var chosen = ids.Select(i => caches[i]).ToList();
        Console.WriteLine($"Remove {string.Join(", ", chosen.Select(c => c.Name))} ({Bytes.Format(chosen.Sum(c => c.Bytes))})" +
                          (recycle ? " to the Recycle Bin?" : " permanently?"));
        if (!Confirm(a, "Continue?")) return 1;

        using var journal = OpenJournal(a);
        int failures = 0;
        foreach (var item in chosen)
        {
            var op = journal.Create(OperationKind.Cleanup, string.Join("; ", item.Paths), recycle ? "Recycle Bin" : "Deleted",
                new MoveOptions(), tag: item.Id);
            journal.SetDetails(op.Id, bytes: item.Bytes, files: item.Files);
            var result = Cleaner.Clean(item, recycle, ct);
            if (result.Error is not null)
            {
                journal.Advance(op.Id, OperationState.Rejected, result.Error);
                Ui.Error($"{item.Name}: {result.Error}");
                failures++;
                continue;
            }
            var message = $"Removed {Bytes.Format(result.BytesRemoved)}" + (result.ItemsSkipped > 0 ? $"; {result.ItemsSkipped} item(s) in use were skipped" : "");
            journal.Advance(op.Id, OperationState.Completed, message);
            Ui.Ok($"{item.Name}: {message}");
        }
        if (recycle) Console.WriteLine("The space is freed when the Recycle Bin is emptied.");
        return failures == 0 ? 0 : 1;
    }

    // ---------------------------------------------------------------- external drives

    private static int External()
    {
        var drives = ExternalDriveFinder.List();
        if (drives.Count == 0)
        {
            Console.WriteLine("No external drive is connected.");
            return 0;
        }
        Ui.Table(["Drive", "Name", "Device", "Connection", "Format", "Free", "Size"],
            drives.Select(d => new[]
            {
                d.Root, d.Label ?? "", d.Product ?? "", d.Connection.ToString(), d.IsReadable ? d.Format ?? "" : "can't be read",
                d.IsReadable ? Bytes.Format(d.FreeBytes) : "", Bytes.Format(d.IsReadable ? d.TotalBytes : d.DeviceBytes),
            }));
        return 0;
    }

    private static ExternalDrive ExternalArg(Args a)
    {
        var name = a.Positional(0, "drive");
        return ExternalDriveFinder.Get(name) ?? throw new UsageException($"{name} isn't an external drive (see 'sshift external').");
    }

    private static async Task<int> ScanDriveAsync(Args a, CancellationToken ct)
    {
        var drive = ExternalArg(a);
        Ui.Progress($"Checking {drive.Root}…");
        var report = await DriveSafetyScanner.ScanAsync(drive, ct);
        Ui.ClearProgress();
        switch (report.Virus.Status)
        {
            case VirusScanStatus.Clean: Ui.Ok("Microsoft Defender found no threats."); break;
            case VirusScanStatus.ThreatsFound: Ui.Error($"Microsoft Defender found {report.Virus.Threats.Count} threat(s)."); break;
            case VirusScanStatus.Unavailable: Ui.Warn("Microsoft Defender is off or not installed: scan this drive with your own antivirus."); break;
            default: Ui.Error("The virus scan didn't finish: " + report.Virus.Error); break;
        }
        foreach (var t in report.Virus.Threats) Console.WriteLine($"  {t.Name}: {string.Join(", ", t.Files)}");
        foreach (var s in report.Suspicions) Ui.Warn($"{s.Kind}: {s.Path}");
        if (report.UnreadableFolders > 0) Console.WriteLine($"{report.UnreadableFolders} folder(s) couldn't be read by SpaceShift.");
        return report.IsClean ? 0 : 1;
    }

    private static int DriveUsage(Args a, CancellationToken ct)
    {
        var drive = ExternalArg(a);
        var report = DriveContents.Measure(drive.Root, new InlineProgress<long>(n => Ui.Progress($"{n} files")), ct);
        Ui.ClearProgress();
        Console.WriteLine($"{Bytes.Format(drive.UsedBytes)} used of {Bytes.Format(drive.TotalBytes)}, {report.Files} files");
        Ui.Table(["Kind", "Size"], report.ByGroup.Select(g => new[] { g.Key.ToString(), Bytes.Format(g.Value) }));
        Console.WriteLine();
        Ui.Table(["Biggest", "Size"], report.Items.Take(15).Select(i => new[] { i.Path, Bytes.Format(i.Bytes) }));
        return 0;
    }

    // ---------------------------------------------------------------- games and Store apps

    private static int Games()
    {
        var libraries = GameLibraryScanner.Scan();
        if (libraries.Count == 0)
        {
            Console.WriteLine("No Steam or Epic Games library found.");
            return 0;
        }
        foreach (var lib in libraries)
        {
            Ui.Heading($"{lib.Launcher}: {lib.Path}");
            Ui.Table(["Game", "Size", "Folder"],
                lib.Games.Select(g => new[] { g.Name, g.SizeBytes is { } s ? Bytes.Format(s) : "", g.InstallPath }));
            Console.WriteLine();
        }
        Console.WriteLine("Move games with the launcher itself so it keeps updating them:");
        Console.WriteLine("  Steam: Settings > Storage > pick the game > Move.  Epic Games: uninstall, then install to the new drive and choose the existing files to verify.");
        return 0;
    }

    private static async Task<int> StoreMoveAsync(Args a, CancellationToken ct)
    {
        var family = a.Positional(0, "package family name (see 'sshift show <app>')");
        var drive = a.Positional(1, "drive, e.g. D:");
        if (!Confirm(a, $"Ask Windows to move {family} to {drive}?")) return 1;
        using var journal = OpenJournal(a);
        var watch = Stopwatch.StartNew();
        var result = await StoreAppMover.MoveAsync(journal, family, drive, ProgressPrinter(watch), ct);
        Ui.ClearProgress();
        return Report(result, null);
    }

    // ---------------------------------------------------------------- rules and reports

    private static async Task<int> UpdateRulesAsync(CancellationToken ct)
    {
        var current = RulesUpdater.LoadBest();
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("SpaceShift/" + AppInfo.Version);
        var result = await RulesUpdater.CheckAsync(http, current.Version, ct: ct);
        if (result.Error is not null)
        {
            Ui.Warn("Couldn't update the rules: " + result.Error);
            return 1;
        }
        if (result.Updated) Ui.Ok($"App rules updated to version {result.Version}.");
        else Ui.Ok($"App rules are up to date (version {current.Version}).");
        return 0;
    }

    private static int ReportProblem()
    {
        var url = ProblemReport.BuildIssueUrl("Problem: ", "(Describe what you were doing and what went wrong)", LastErrors());
        Console.WriteLine("Opening a pre-filled report in your browser. Nothing is sent until you press Submit there.");
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        return 0;
    }

    private static string? LastErrors()
    {
        var log = Path.Combine(Path.GetDirectoryName(OperationJournal.DefaultPath)!, "errors.log");
        if (!File.Exists(log)) return null;
        var lines = File.ReadAllLines(log);
        return string.Join(Environment.NewLine, lines.Skip(Math.Max(0, lines.Length - 40)));
    }

    private static int NewRulesKey(Args a)
    {
        var folder = PathSafety.Normalize(a.Positional(0, "folder for the key files"));
        Directory.CreateDirectory(folder);
        var privatePath = Path.Combine(folder, "rules-signing-private.pem");
        if (File.Exists(privatePath)) throw new UsageException($"{privatePath} already exists; not overwriting it.");
        var (privatePem, publicBase64) = RulesUpdater.CreateKey();
        File.WriteAllText(privatePath, privatePem);
        File.WriteAllText(Path.Combine(folder, "rules-signing-public.txt"), publicBase64);
        Ui.Ok($"Private key: {privatePath} (keep it secret; never commit it)");
        Ui.Ok($"Public key:  {publicBase64}");
        return 0;
    }

    private static int SignRules(Args a)
    {
        var rules = PathSafety.Normalize(a.Positional(0, "rules file"));
        var key = a.Option("key") ?? throw new UsageException("--key <private.pem> is required.");
        var data = File.ReadAllBytes(rules);
        RulesDatabase.FromJson(Encoding.UTF8.GetString(data)); // must parse
        var signature = RulesUpdater.Sign(data, File.ReadAllText(key));
        File.WriteAllText(rules + ".sig", signature);
        Ui.Ok($"Signed: {rules}.sig");
        return 0;
    }

    private static int SignRelease(Args a)
    {
        var file = PathSafety.Normalize(a.Positional(0, "installer"));
        var key = a.Option("key") ?? throw new UsageException("--key <private.pem> is required.");
        var signature = SpaceShift.Core.Updates.ReleaseSignature.Sign(file, File.ReadAllText(key));
        // Check it against the key built into the app, so a release is never signed with the wrong key.
        using (var check = File.OpenRead(file))
        {
            if (!SpaceShift.Core.Updates.ReleaseSignature.Verify(Path.GetFileName(file), check, signature, RulesUpdater.PublicKey))
                throw new UsageException("That key isn't the project's key: the app would refuse this update.");
        }
        File.WriteAllText(file + ".sig", signature);
        Ui.Ok($"Signed: {file}.sig");
        return 0;
    }

    // ---------------------------------------------------------------- helpers

    private static readonly JsonSerializerOptions JsonOut = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static OperationJournal OpenJournal(Args a)
    {
        var dir = a.Option("data");
        var path = dir is null ? OperationJournal.DefaultPath : Path.Combine(PathSafety.Normalize(dir), "journal.db");
        return new OperationJournal(path);
    }

    private static MoveOptions OptionsFrom(Args a) => new()
    {
        Verify = a.Flag("hash") ? VerifyMode.Hashes : VerifyMode.Sizes,
        KeepBackup = a.Flag("keep-backup"),
    };

    /// <summary>"D:" or "D:\" means D:\Apps\&lt;folder name&gt;; anything else is the full target folder.</summary>
    internal static string ResolveTarget(string source, string target)
    {
        var t = target.Trim().Trim('"');
        if (t.Length is 2 or 3 && char.IsLetter(t[0]) && t[1] == ':' && (t.Length == 2 || t[2] is '\\' or '/'))
        {
            var leaf = Path.GetFileName(PathSafety.Normalize(source));
            var folder = ProtectedContainer.IsSystemLocation(source) ? ProtectedContainer.FolderName : "Apps";
            return Path.Combine(char.ToUpperInvariant(t[0]) + @":\", folder, leaf);
        }
        return PathSafety.Normalize(t);
    }

    private static bool Confirm(Args a, string question)
    {
        if (a.Flag("yes")) return true;
        if (Console.IsInputRedirected)
        {
            Ui.Error("Add --yes to confirm when input is redirected.");
            return false;
        }
        Console.Write($"{question} Type yes to continue: ");
        var answer = Console.ReadLine();
        bool ok = string.Equals(answer?.Trim(), "yes", StringComparison.OrdinalIgnoreCase);
        if (!ok) Console.WriteLine("Cancelled. Nothing was changed.");
        return ok;
    }

    private static IProgress<MoveProgress> ProgressPrinter(Stopwatch watch)
    {
        long last = -1000;
        return new InlineProgress<MoveProgress>(p =>
        {
            if (watch.ElapsedMilliseconds - last < 200 && p.BytesDone < p.BytesTotal) return;
            last = watch.ElapsedMilliseconds;
            double pct = p.BytesTotal == 0 ? 100 : 100.0 * p.BytesDone / p.BytesTotal;
            double secs = Math.Max(watch.Elapsed.TotalSeconds, 0.001);
            Ui.Progress($"{p.Stage} {pct,5:0.0}%  {Bytes.Format(p.BytesDone)} of {Bytes.Format(p.BytesTotal)}  {Bytes.Format((long)(p.BytesDone / secs))}/s");
        });
    }

    private static int Report(MoveResult result, string? undoHint)
    {
        switch (result.State)
        {
            case OperationState.Completed:
                Ui.Ok(result.Message);
                Console.WriteLine($"Operation #{result.OperationId}." + (undoHint is null ? "" : $" Undo with: {undoHint}"));
                return 0;
            case OperationState.Rejected:
                Ui.Error(result.Message);
                if (result.Preflight is { } p) PrintChecks(p);
                return 1;
            case OperationState.NeedsAttention:
                Ui.Error(result.Message);
                Console.WriteLine($"See 'sshift steps {result.OperationId}'.");
                return 1;
            default:
                Ui.Warn(result.Message);
                Console.WriteLine($"See 'sshift steps {result.OperationId}'.");
                return 1;
        }
    }

    private static void PrintChecks(PreflightResult result)
    {
        foreach (var c in result.Checks)
        {
            if (c.Passed) Ui.Ok($"{c.Name}: {c.Detail}");
            else if (c.Severity == CheckSeverity.Warning) Ui.Warn($"{c.Name}: {c.Detail}");
            else Ui.Error($"{c.Name}: {c.Detail}");
        }
    }

    private static string RatingText(Rating rating) => rating switch
    {
        Rating.Safe => "Safe",
        Rating.Caution => "Caution",
        Rating.NotMovable => "Not movable",
        Rating.Moved => "Moved",
        _ => rating.ToString(),
    };
}

internal sealed class UsageException(string message) : Exception(message);

/// <summary>Minimal argument parser: a command, positional arguments, --flags and --name value options.</summary>
internal sealed class Args
{
    private static readonly HashSet<string> ValueOptions = ["data", "find", "key"];
    private readonly List<string> _positional = new();
    private readonly HashSet<string> _flags = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _options = new(StringComparer.OrdinalIgnoreCase);

    public string? Command { get; }

    public Args(string[] args)
    {
        for (int i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (arg.StartsWith("--", StringComparison.Ordinal) && arg.Length > 2)
            {
                var name = arg[2..];
                if (ValueOptions.Contains(name))
                {
                    if (i + 1 >= args.Length) throw new UsageException($"--{name} needs a value.");
                    _options[name] = args[++i];
                }
                else
                {
                    _flags.Add(name);
                }
            }
            else if (Command is null)
            {
                Command = arg.ToLowerInvariant();
            }
            else
            {
                _positional.Add(arg);
            }
        }
    }

    public bool Flag(string name) => _flags.Contains(name);

    public string? Option(string name) => _options.TryGetValue(name, out var v) ? v : null;

    public IReadOnlyList<string> AllPositional() => _positional;

    public string Positional(int index, string what) =>
        index < _positional.Count ? _positional[index] : throw new UsageException($"Missing {what}.");
}

internal static class Ui
{
    public static void Heading(string text)
    {
        Console.ForegroundColor = ConsoleColor.White;
        Console.WriteLine(text);
        Console.ResetColor();
    }

    public static void Ok(string text) => Line("  ✓ ", text, ConsoleColor.Green);
    public static void Warn(string text) => Line("  ! ", text, ConsoleColor.Yellow);
    public static void Error(string text) => Line("  ✗ ", text, ConsoleColor.Red);

    public static void Rating(Rating rating)
    {
        Console.ForegroundColor = rating switch
        {
            Core.Models.Rating.Safe => ConsoleColor.Green,
            Core.Models.Rating.Caution => ConsoleColor.Yellow,
            Core.Models.Rating.NotMovable => ConsoleColor.Red,
            _ => ConsoleColor.Cyan,
        };
        Console.Write(rating);
        Console.ResetColor();
        Console.WriteLine();
    }

    private static void Line(string mark, string text, ConsoleColor color)
    {
        Console.ForegroundColor = color;
        Console.Write(mark);
        Console.ResetColor();
        Console.WriteLine(text);
    }

    public static void Progress(string text)
    {
        if (Console.IsOutputRedirected) return;
        var width = Math.Max(20, Console.WindowWidth - 1);
        Console.Write("\r" + (text.Length > width ? text[..width] : text.PadRight(width)));
    }

    public static void ClearProgress()
    {
        if (Console.IsOutputRedirected) return;
        Console.Write("\r" + new string(' ', Math.Max(20, Console.WindowWidth - 1)) + "\r");
    }

    public static string Trim(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    public static void Table(string[] headers, IEnumerable<string[]> rows)
    {
        var data = rows.ToList();
        var widths = headers.Select((h, i) => Math.Max(h.Length, data.Count == 0 ? 0 : data.Max(r => r[i].Length))).ToArray();
        Console.ForegroundColor = ConsoleColor.DarkGray;
        Console.WriteLine(string.Join("  ", headers.Select((h, i) => h.PadRight(widths[i]))).TrimEnd());
        Console.ResetColor();
        foreach (var r in data)
            Console.WriteLine(string.Join("  ", r.Select((c, i) => c.PadRight(widths[i]))).TrimEnd());
    }
}
