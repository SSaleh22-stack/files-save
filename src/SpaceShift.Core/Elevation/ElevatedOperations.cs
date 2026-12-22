using SpaceShift.Core.ExternalDrives;
using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Moving;

namespace SpaceShift.Core.Elevation;

/// <summary>
/// Runs moves that need administrator rights through the helper, and keeps a copy of each in the app's
/// journal so History shows them. The copy is never used to decide anything: the helper's journal is.
/// </summary>
public sealed class ElevatedOperations
{
    private readonly OperationJournal _local;
    private readonly HelperConnection _helper;

    public ElevatedOperations(OperationJournal localJournal, HelperConnection helper)
    {
        _local = localJournal;
        _helper = helper;
    }

    public async Task<MoveResult> MoveAsync(string source, string target, MoveOptions options,
        IProgress<MoveProgress>? progress = null, CancellationToken ct = default)
    {
        var mirror = _local.Create(OperationKind.Move, PathSafety.Normalize(source), PathSafety.Normalize(target), options,
            tag: ElevatedTag.Pending);
        var outcome = await _helper.MoveAsync(source, target, options, mirror.Id, progress, ct);
        Apply(mirror.Id, outcome);
        return outcome.Result with { OperationId = mirror.Id };
    }

    /// <summary>Brings back a move the helper made. <paramref name="localMoveId"/> is the app's record of it.</summary>
    public async Task<MoveResult> BringBackAsync(long localMoveId, IProgress<MoveProgress>? progress = null, CancellationToken ct = default)
    {
        var move = _local.Get(localMoveId);
        if (move is null || ElevatedTag.HelperId(move.Tag) is not long helperId)
            return new MoveResult(localMoveId, OperationState.Rejected, "This move wasn't made with administrator rights.");

        var mirror = _local.Create(OperationKind.BringBack, move.Target, move.Source, move.Options, relatedId: localMoveId,
            tag: ElevatedTag.Pending);
        var outcome = await _helper.BringBackAsync(helperId, mirror.Id, progress, ct);
        Apply(mirror.Id, outcome);
        if (outcome.Result.Succeeded)
            _local.Advance(localMoveId, OperationState.BroughtBack, $"Brought back by operation {mirror.Id}");
        return outcome.Result with { OperationId = mirror.Id };
    }

    public async Task<MoveResult> RepairAsync(long localMoveId, CancellationToken ct = default)
    {
        var move = _local.Get(localMoveId);
        if (move is null || ElevatedTag.HelperId(move.Tag) is not long helperId)
            return new MoveResult(localMoveId, OperationState.Rejected, "This move wasn't made with administrator rights.");
        var outcome = await _helper.RepairAsync(helperId, ct);
        if (outcome.Result.Succeeded && outcome.Operation is not null)
            _local.ApplyMirror(localMoveId, outcome.Operation, outcome.Steps, ElevatedTag.For(outcome.Operation.Id));
        return outcome.Result with { OperationId = localMoveId };
    }

    /// <summary>Erases an external drive through the helper, which checks again that it is the drive the person confirmed.</summary>
    public Task<DriveResetResult> ResetDriveAsync(ExternalDrive drive, DriveResetOptions options, IProgress<int>? percent, CancellationToken ct) =>
        _helper.ResetDriveAsync(drive, options, percent, ct);

    /// <summary>
    /// Lets the helper finish or roll back its interrupted operations, then brings the app's copies up to date,
    /// including copies of operations the helper finished just before the app stopped.
    /// </summary>
    public async Task<IReadOnlyList<RecoveryItem>> RecoverAsync(CancellationToken ct = default)
    {
        var items = new List<RecoveryItem>();
        foreach (var r in await _helper.RecoverAsync(ct))
        {
            if (r.AppOperationId is long appId && _local.Get(appId) is not null)
                _local.ApplyMirror(appId, r.Operation, r.Steps, ElevatedTag.For(r.Operation.Id));
            items.Add(r.Item with { OperationId = r.AppOperationId ?? r.Item.OperationId });
        }

        foreach (var mirror in _local.Unfinished().Where(o => ElevatedTag.IsMirror(o.Tag)))
        {
            var status = await _helper.StatusAsync(mirror.Id, ct);
            if (status?.Operation is { } op)
            {
                _local.ApplyMirror(mirror.Id, op, status.Steps, ElevatedTag.For(op.Id));
                if (op.Kind == OperationKind.BringBack && op.State == OperationState.Completed && mirror.RelatedId is long moveId)
                    _local.Advance(moveId, OperationState.BroughtBack, $"Brought back by operation {mirror.Id}");
            }
            else
            {
                _local.Advance(mirror.Id, OperationState.RolledBack, "The helper never started this operation; nothing was changed");
                items.Add(new RecoveryItem(mirror.Id, mirror.Kind, mirror.State, OperationState.RolledBack, "Never started; nothing to do"));
            }
        }
        return items;
    }

    private void Apply(long localId, HelperOutcome outcome)
    {
        if (outcome.Operation is { } op)
            _local.ApplyMirror(localId, op, outcome.Steps, ElevatedTag.For(op.Id));
        else
            _local.Advance(localId, outcome.Result.State, outcome.Result.Message);
    }

    /// <summary>True when the app can't change the folder around <paramref name="path"/> on its own.</summary>
    public static bool NeedsAdministrator(string path)
    {
        var parent = Path.GetDirectoryName(PathSafety.Normalize(path));
        return parent is not null && Directory.Exists(parent) && !AccessProbe.CanWriteIn(parent);
    }
}
