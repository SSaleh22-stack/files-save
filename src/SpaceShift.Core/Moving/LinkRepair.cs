using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Journal;

namespace SpaceShift.Core.Moving;

public enum RepairAction
{
    /// <summary>The drive got a new letter: point the link at the same folder on the new letter.</summary>
    FollowDriveLetter,
    /// <summary>The link points somewhere else but the moved data is still where it was moved to: point it back.</summary>
    PointBack,
}

public sealed record RepairPlan(RepairAction Action, string NewTarget, string Detail);

/// <summary>Fixes moved folders whose link broke, when the data can still be found. Never copies or deletes data.</summary>
public static class LinkRepair
{
    /// <summary>What can be done for a broken link, or null when only the person can fix it (reconnect a drive...).</summary>
    public static RepairPlan? Plan(HealthItem item, Func<string, string?>? rootForVolume = null)
    {
        var move = item.Move;
        switch (item.Status)
        {
            case LinkHealth.TargetMissing:
            {
                rootForVolume ??= Volumes.RootForVolumeGuid;
                if (move.TargetVolume is null) return null;
                var root = rootForVolume(move.TargetVolume);
                var oldRoot = Path.GetPathRoot(move.Target);
                if (root is null || oldRoot is null || string.Equals(root, oldRoot, StringComparison.OrdinalIgnoreCase)) return null;
                var candidate = Path.Combine(root, move.Target[oldRoot.Length..]);
                return Directory.Exists(candidate)
                    ? new RepairPlan(RepairAction.FollowDriveLetter, candidate,
                        $"Drive {oldRoot.TrimEnd('\\')} is now {root.TrimEnd('\\')}; the link will point to {candidate}")
                    : null;
            }
            case LinkHealth.PointsElsewhere when Directory.Exists(move.Target):
                return new RepairPlan(RepairAction.PointBack, move.Target, $"The link will point to {move.Target} again");
            default:
                return null;
        }
    }

    /// <summary>Re-creates the link at the original path pointing to the plan's target, tests it and records it.</summary>
    public static MoveResult Repair(OperationJournal journal, Operation move, RepairPlan plan)
    {
        var original = PathSafety.Normalize(move.Source);
        var target = PathSafety.Normalize(plan.NewTarget);
        if (PathSafety.IsProtected(original, out var why) || PathSafety.IsProtected(target, out why))
            return new MoveResult(move.Id, OperationState.Rejected, why);
        if (Directory.Exists(original) && !Junction.IsLink(original))
            return new MoveResult(move.Id, OperationState.Rejected, $"A real folder is at {original}; nothing was changed.");
        if (!Directory.Exists(target))
            return new MoveResult(move.Id, OperationState.Rejected, $"{target} can't be found; nothing was changed.");

        try
        {
            if (Junction.IsLink(original)) Junction.Delete(original);
            Junction.Create(original, target);
            var actual = Junction.GetTarget(original);
            if (actual is null || !PathSafety.AreSame(actual, target))
                throw new IOException($"The new link points to {actual ?? "nothing"}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return new MoveResult(move.Id, OperationState.NeedsAttention, $"The link couldn't be repaired: {ex.Message}");
        }

        journal.Retarget(move.Id, target, Volumes.Get(target).VolumeGuid, $"Link repaired: {original} → {target}");
        return new MoveResult(move.Id, OperationState.Completed, $"Repaired. {original} points to {target}.");
    }
}
