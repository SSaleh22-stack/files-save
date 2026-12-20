using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using FilesSave.Core;
using FilesSave.Core.FileSystem;
using FilesSave.Core.Journal;
using FilesSave.Core.Models;
using FilesSave.Core.Moving;
using FilesSave.Core.Scanning;
using FilesSave.Core.Sizing;

namespace FilesSave.Cli;

public static class Program
{
    private const string Usage = """
        fsave: see where your apps live and move them to another drive safely.

        Usage: fsave <command> [arguments] [options]

        Commands
          drives                          Drives with their format and free space
          scan [--sizes] [--json] [--find <text>] [--no-store]
                                          Every installed app, where it lives and how safe it is to move
          show <app name or id>           One app's folders, with sizes
          size <folder>                   Size of one folder
          check <folder> <target>         Run the safety checks only; changes nothing
          move <folder> <target> [--hash] [--keep-backup] [--yes]
                                          Move a folder and leave a link at the old path
          history                         Every move, undo and its result
          steps <operation id>            The journaled steps of one operation
          undo <operation id> [--yes]     Bring a moved folder back to where it was
          recover                         Finish or roll back operations that were interrupted
          health                          Check that every moved folder still works

        <target> can be a full folder path, or just a drive such as D: (then D:\Apps\<folder name> is used).

        Options
          --data <folder>                 Where the journal is kept (default %LOCALAPPDATA%\FilesSave)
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
                "size" => Size(a),
                "check" => Check(a),
                "move" => await MoveAsync(a, cts.Token),
                "history" => History(a),
                "steps" => Steps(a),
                "undo" => await UndoAsync(a, cts.Token),
                "recover" => Recover(a, quietWhenNothing: false),
                "health" => Health(a),
                _ => Unknown(a.Command),
            };
        }
        catch (UsageException ex)
        {
            Ui.Error(ex.Message);
            Console.WriteLine("Run 'fsave help' for usage.");
            return 2;
        }
        catch (UnauthorizedAccessException ex)
        {
            Ui.Error(ex.Message);
            Console.WriteLine("Folders under Program Files and ProgramData need an administrator terminal.");
            return 1;
        }
    }

    private static int Unknown(string command)
    {
        Ui.Error($"Unknown command '{command}'.");
        Console.WriteLine("Run 'fsave help' for usage.");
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
        var apps = new AppInventory().Scan(includeStoreApps: !a.Flag("no-store"));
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
        Console.WriteLine($"{apps.Count} apps in {watch.Elapsed.TotalSeconds:0.0} s. Use 'fsave show <name>' for an app's folders.");
        return 0;
    }

    private static async Task<int> ShowAsync(Args a, CancellationToken ct)
    {
        var query = a.Positional(0, "app name or id");
        var apps = new AppInventory().Scan();
        var matches = apps.Where(x => x.Id.Equals(query, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0)
            matches = apps.Where(x => x.Name.Equals(query, StringComparison.OrdinalIgnoreCase)).ToList();
        if (matches.Count == 0)
            matches = apps.Where(x => x.Name.Contains(query, StringComparison.OrdinalIgnoreCase)).ToList();

        if (matches.Count == 0)
        {
            Ui.Error($"No app matches '{query}'.");
            return 1;
        }
        if (matches.Count > 1)
        {
            Console.WriteLine($"{matches.Count} apps match '{query}':");
            foreach (var m in matches.Take(20)) Console.WriteLine($"  {m.Name}   ({m.Id})");
            Console.WriteLine("Use the full name or the id in brackets.");
            return 1;
        }

        var app = matches[0];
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
        Console.WriteLine("Move a folder with: fsave move \"<path>\" D:");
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
        Recover(engine, quietWhenNothing: true);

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
            : "The original is deleted only after the link works. You can undo it later with 'fsave undo'.");
        if (!Confirm(a, "Move it?")) return 1;

        var watch = Stopwatch.StartNew();
        var result = await engine.MoveAsync(source, target, options, ProgressPrinter(watch), ct);
        Ui.ClearProgress();
        return Report(result, "fsave undo " + result.OperationId);
    }

    private static async Task<int> UndoAsync(Args a, CancellationToken ct)
    {
        if (!long.TryParse(a.Positional(0, "operation id"), out var id))
            throw new UsageException("The operation id must be a number (see 'fsave history').");

        using var journal = OpenJournal(a);
        var engine = new MoveEngine(journal);
        Recover(engine, quietWhenNothing: true);

        var move = journal.Get(id);
        if (move is null)
        {
            Ui.Error($"Operation {id} not found.");
            return 1;
        }
        Console.WriteLine($"Bring back {move.Source}");
        Console.WriteLine($"     from {move.Target}");
        if (!Confirm(a, "Bring it back?")) return 1;

        var watch = Stopwatch.StartNew();
        var result = await engine.BringBackAsync(id, ProgressPrinter(watch), ct);
        Ui.ClearProgress();
        return Report(result, null);
    }

    private static int Recover(Args a, bool quietWhenNothing)
    {
        using var journal = OpenJournal(a);
        return Recover(new MoveEngine(journal), quietWhenNothing);
    }

    private static int Recover(MoveEngine engine, bool quietWhenNothing)
    {
        var items = engine.Recover();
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
                o.Kind == OperationKind.Move ? "Move" : "Bring back",
                Bytes.Format(o.Bytes),
                o.State.ToString(),
                Ui.Trim($"{o.Source} → {o.Target}", 90),
            }));
        Console.WriteLine();
        Console.WriteLine("Undo a completed move with 'fsave undo <#>'. See every step with 'fsave steps <#>'.");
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
            return Path.Combine(char.ToUpperInvariant(t[0]) + @":\", "Apps", leaf);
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
                Console.WriteLine($"See 'fsave steps {result.OperationId}'.");
                return 1;
            default:
                Ui.Warn(result.Message);
                Console.WriteLine($"See 'fsave steps {result.OperationId}'.");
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
    private static readonly HashSet<string> ValueOptions = ["data", "find"];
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
