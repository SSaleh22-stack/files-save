using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Journal;

namespace SpaceShift.Core.Moving;

public enum LinkHealth
{
    Ok,
    /// <summary>The link is there but the drive or folder it points to is missing.</summary>
    TargetMissing,
    /// <summary>Nothing is at the original path any more.</summary>
    LinkMissing,
    /// <summary>A real folder is back at the original path, usually because an app update reinstalled it.</summary>
    ReplacedByFolder,
    /// <summary>The link now points somewhere else.</summary>
    PointsElsewhere,
}

public sealed record HealthItem(Operation Move, LinkHealth Status, string Detail);

/// <summary>Checks that every completed move still works.</summary>
public static class HealthChecker
{
    public static IReadOnlyList<HealthItem> Check(OperationJournal journal) =>
        journal.List(10_000)
            .Where(o => o.Kind == OperationKind.Move && o.State == OperationState.Completed)
            .Select(Inspect)
            .ToList();

    public static HealthItem Inspect(Operation move)
    {
        var original = move.Source;
        var info = new DirectoryInfo(original);
        if (!info.Exists)
            return new HealthItem(move, LinkHealth.LinkMissing, $"Nothing is at {original} any more");

        var target = Junction.GetTarget(original);
        if (target is null)
            return new HealthItem(move, LinkHealth.ReplacedByFolder,
                $"A real folder is back at {original} (an update may have reinstalled it); the moved copy is still at {move.Target}");

        if (!PathSafety.AreSame(target, move.Target))
            return new HealthItem(move, LinkHealth.PointsElsewhere, $"{original} now points to {target}, not {move.Target}");

        if (!Directory.Exists(move.Target))
        {
            var root = Path.GetPathRoot(move.Target);
            return new HealthItem(move, LinkHealth.TargetMissing,
                $"{move.Target} can't be found. Is drive {root} connected and unlocked?");
        }

        return new HealthItem(move, LinkHealth.Ok, $"{original} → {move.Target}");
    }
}
