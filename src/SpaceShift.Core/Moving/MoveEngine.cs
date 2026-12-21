using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Sizing;

namespace SpaceShift.Core.Moving;

public sealed record RecoveryItem(long OperationId, OperationKind Kind, OperationState From, OperationState To, string Message);

/// <summary>
/// Moves a folder to another drive and leaves a junction at the old path, so Windows and the app
/// still find it. The order guarantees nothing is lost:
/// copy → verify → rename original to a backup → create link → test link → delete backup.
/// Any failure before the last step rolls back to the original folder. Every step is journaled first.
/// </summary>
public sealed class MoveEngine
{
    private readonly OperationJournal _journal;
    private readonly IFaultInjector? _faults;

    public MoveEngine(OperationJournal journal, IFaultInjector? faults = null)
    {
        _journal = journal;
        _faults = faults;
    }

    public OperationJournal Journal => _journal;

    public PreflightResult Check(string source, string target, MoveOptions? options = null) =>
        PreflightChecker.Check(source, target, options ?? new MoveOptions());

    // ------------------------------------------------------------------ move

    public async Task<MoveResult> MoveAsync(
        string source, string target, MoveOptions? options = null,
        IProgress<MoveProgress>? progress = null, CancellationToken ct = default, string? tag = null)
    {
        options ??= new MoveOptions();
        var src = PathSafety.Normalize(source);
        var dst = PathSafety.Normalize(target);

        var preflight = PreflightChecker.Check(src, dst, options);
        bool targetPreexisted = Directory.Exists(dst);
        var op = _journal.Create(OperationKind.Move, src, dst, options, targetPreexisted: targetPreexisted, tag: tag);

        if (!preflight.Passed)
        {
            _journal.Advance(op.Id, OperationState.Rejected,
                "Checks failed: " + string.Join("; ", preflight.Failures.Select(c => $"{c.Name}: {c.Detail}")));
            return new MoveResult(op.Id, OperationState.Rejected, "Checks failed. Nothing was changed.", preflight);
        }

        var backup = src + ".fsbak-" + op.Id;
        _journal.SetDetails(op.Id, staging: backup, bytes: preflight.SourceBytes, files: preflight.SourceFiles,
            sourceVolume: Volumes.Get(src).VolumeGuid, targetVolume: Volumes.Get(dst).VolumeGuid);

        try
        {
            if (ProtectedContainer.IsSystemLocation(src))
                ProtectedContainer.EnsureSecure(Path.GetPathRoot(dst)!);
            _journal.Advance(op.Id, OperationState.Copying, $"Copying {Bytes.Format(preflight.SourceBytes)} to {dst}");
            var copyProgress = new InlineProgress<long>(b => progress?.Report(new MoveProgress("Copying", b, preflight.SourceBytes)));
            var stats = await Task.Run(() => TreeOps.Copy(src, dst, options.PreservePermissions, copyProgress, ct), ct);
            _journal.Advance(op.Id, OperationState.Copied,
                $"Copied {stats.Files:N0} files, {stats.Directories:N0} folders, {stats.Links} links" +
                (stats.PermissionWarnings > 0 ? $"; {stats.PermissionWarnings} permission(s) could not be copied" : ""));
            _faults?.Hit("after-copy");

            progress?.Report(new MoveProgress("Verifying", preflight.SourceBytes, preflight.SourceBytes));
            var verify = await Task.Run(() => TreeOps.Verify(src, dst, options.Verify == VerifyMode.Hashes, ct), ct);
            if (!verify.Ok)
                throw new MoveFailedException("The copy doesn't match the original: " + string.Join("; ", verify.Problems.Take(5)));
            _journal.Advance(op.Id, OperationState.Verified, $"Verified {verify.FilesChecked:N0} files by {options.Verify.ToString().ToLowerInvariant()}");
            _faults?.Hit("after-verify");

            // Last point where cancelling is honoured; the swap below is quick.
            ct.ThrowIfCancellationRequested();
            progress?.Report(new MoveProgress("Linking", preflight.SourceBytes, preflight.SourceBytes));

            Directory.Move(src, backup);
            _journal.Advance(op.Id, OperationState.OriginalRenamed, $"Original renamed to {backup}");
            _faults?.Hit("after-rename");

            Junction.Create(src, dst);
            _journal.Advance(op.Id, OperationState.LinkCreated, $"Link created: {src} → {dst}");
            _faults?.Hit("after-link");

            TestLink(src, dst);
            _journal.Advance(op.Id, OperationState.Tested, "The link works");
            _faults?.Hit("after-test");
        }
        catch (SimulatedCrashException)
        {
            throw;
        }
        catch (Exception ex)
        {
            bool restored = TryRollbackMove(src, dst, backup, targetPreexisted, out var rollbackError);
            var state = restored ? OperationState.RolledBack : OperationState.NeedsAttention;
            var message = restored
                ? $"The move failed and was rolled back; the folder is unchanged. Reason: {ex.Message}"
                : $"The move failed and could not be fully rolled back ({rollbackError}). Reason: {ex.Message}";
            _journal.Advance(op.Id, state, message, ex.Message);
            return new MoveResult(op.Id, state, message, preflight);
        }

        var finish = FinishMove(op.Id, backup, options.KeepBackup);
        return new MoveResult(op.Id, OperationState.Completed, finish, preflight);
    }

    // ------------------------------------------------------------------ bring back

    /// <summary>Undoes a completed move: copies the data back to the original path and removes the copy on the other drive.</summary>
    public async Task<MoveResult> BringBackAsync(
        long moveOperationId, IProgress<MoveProgress>? progress = null, CancellationToken ct = default, string? tag = null)
    {
        var move = _journal.Get(moveOperationId);
        if (move is null || move.Kind != OperationKind.Move)
            return new MoveResult(moveOperationId, OperationState.Rejected, $"Operation {moveOperationId} is not a move.");
        if (move.State != OperationState.Completed)
            return new MoveResult(moveOperationId, OperationState.Rejected, $"Only completed moves can be brought back (this one is {move.State}).");

        var original = move.Source;
        var current = move.Target;
        var linkTarget = Junction.GetTarget(original);
        if (linkTarget is null || !PathSafety.AreSame(linkTarget, current))
            return new MoveResult(moveOperationId, OperationState.Rejected,
                $"{original} is no longer a link to {current}. Run the health check.");
        if (!Directory.Exists(current))
            return new MoveResult(moveOperationId, OperationState.Rejected, $"The moved data at {current} can't be found (is the drive connected?).");

        var size = FolderSizer.Measure(current);
        var originalVolume = Volumes.Get(original);
        long needed = size.Bytes + Math.Max(size.Bytes / 20, 256L * 1024 * 1024);
        if (originalVolume.FreeBytes < needed)
            return new MoveResult(moveOperationId, OperationState.Rejected,
                $"Not enough space on {originalVolume.Root}: needs {Bytes.Format(needed)}, {Bytes.Format(originalVolume.FreeBytes)} free.");
        var users = OpenFileDetector.FindProcessesUsing(current);
        if (users.Count > 0)
            return new MoveResult(moveOperationId, OperationState.Rejected, "In use by " + string.Join(", ", users.Take(3)) + ". Close it first.");

        var op = _journal.Create(OperationKind.BringBack, current, original, move.Options, relatedId: move.Id, tag: tag);
        var staging = original + ".fsrestore-" + op.Id;
        _journal.SetDetails(op.Id, staging: staging, bytes: size.Bytes, files: size.Files,
            sourceVolume: Volumes.Get(current).VolumeGuid, targetVolume: originalVolume.VolumeGuid);

        try
        {
            _journal.Advance(op.Id, OperationState.Copying, $"Copying {Bytes.Format(size.Bytes)} back to {originalVolume.Root}");
            var copyProgress = new InlineProgress<long>(b => progress?.Report(new MoveProgress("Copying", b, size.Bytes)));
            await Task.Run(() => TreeOps.Copy(current, staging, move.Options.PreservePermissions, copyProgress, ct), ct);
            _journal.Advance(op.Id, OperationState.Copied, "Copied");
            _faults?.Hit("bringback-after-copy");

            var verify = await Task.Run(() => TreeOps.Verify(current, staging, move.Options.Verify == VerifyMode.Hashes, ct), ct);
            if (!verify.Ok)
                throw new MoveFailedException("The copy doesn't match: " + string.Join("; ", verify.Problems.Take(5)));
            _journal.Advance(op.Id, OperationState.Verified, $"Verified {verify.FilesChecked:N0} files");
            _faults?.Hit("bringback-after-verify");

            ct.ThrowIfCancellationRequested();
            Junction.Delete(original);
            _journal.Advance(op.Id, OperationState.LinkRemoved, $"Link at {original} removed");
            _faults?.Hit("bringback-after-unlink");

            Directory.Move(staging, original);
            _journal.Advance(op.Id, OperationState.Swapped, $"Folder is back at {original}");
            _faults?.Hit("bringback-after-swap");

            if (Junction.IsLink(original) || TreeOps.CountEntries(original) != TreeOps.CountEntries(current))
                throw new MoveFailedException("The restored folder doesn't match the moved data");
            _journal.Advance(op.Id, OperationState.Tested, "Restored folder checked");
        }
        catch (SimulatedCrashException)
        {
            throw;
        }
        catch (Exception ex)
        {
            bool restored = TryRollbackBringBack(original, current, staging, out var rollbackError);
            var state = restored ? OperationState.RolledBack : OperationState.NeedsAttention;
            var message = restored
                ? $"Bringing it back failed; the move is still in place and working. Reason: {ex.Message}"
                : $"Bringing it back failed and could not be fully undone ({rollbackError}). Reason: {ex.Message}";
            _journal.Advance(op.Id, state, message, ex.Message);
            return new MoveResult(op.Id, state, message);
        }

        var finish = FinishBringBack(op.Id, move.Id, current);
        return new MoveResult(op.Id, OperationState.Completed, finish);
    }

    // ------------------------------------------------------------------ recovery

    /// <summary>
    /// Finishes or rolls back operations that were interrupted (crash, power cut, killed process).
    /// Decisions are based on what is actually on disk, not only on the last journaled step.
    /// </summary>
    public IReadOnlyList<RecoveryItem> Recover()
    {
        var results = new List<RecoveryItem>();
        // Records of moves the elevated helper ran are only copies for history: the helper recovers its own.
        foreach (var op in _journal.Unfinished().Where(o => (o.Kind is OperationKind.Move or OperationKind.BringBack) && !Elevation.ElevatedTag.IsMirror(o.Tag)))
        {
            if (op.State == OperationState.Planned && op.Staging is null)
            {
                // Created but never started (or rejected before the state was written).
                _journal.Advance(op.Id, OperationState.RolledBack, "Recovered: the operation never started; nothing was changed");
                results.Add(new RecoveryItem(op.Id, op.Kind, op.State, OperationState.RolledBack, "Never started; nothing to do"));
                continue;
            }
            results.Add(op.Kind == OperationKind.Move ? RecoverMove(op) : RecoverBringBack(op));
        }
        return results;
    }

    private RecoveryItem RecoverMove(Operation op)
    {
        var src = op.Source;
        var dst = op.Target;
        var backup = op.Staging ?? src + ".fsbak-" + op.Id;

        var link = Junction.GetTarget(src);
        if (op.State == OperationState.Tested)
        {
            // The link had been tested, and deleting the backup may have started: never roll back from here.
            if (link is not null && PathSafety.AreSame(link, dst) && Directory.Exists(dst))
            {
                var message = "Recovered: " + FinishMove(op.Id, backup, op.Options.KeepBackup);
                return new RecoveryItem(op.Id, op.Kind, op.State, OperationState.Completed, message);
            }
            var attention = $"The move had finished but {dst} or the link at {src} can't be found now. " +
                            "Reconnect the drive and run recovery again; nothing was changed";
            _journal.Advance(op.Id, OperationState.NeedsAttention, attention, "Target or link missing during recovery");
            return new RecoveryItem(op.Id, op.Kind, op.State, OperationState.NeedsAttention, attention);
        }

        bool restored = TryRollbackMove(src, dst, backup, op.TargetPreexisted, out var error);
        var state = restored ? OperationState.RolledBack : OperationState.NeedsAttention;
        var msg = restored
            ? "Recovered: the interrupted move was rolled back; the folder is unchanged"
            : $"Recovery could not restore the folder ({error}); nothing was deleted";
        _journal.Advance(op.Id, state, msg, restored ? null : error);
        return new RecoveryItem(op.Id, op.Kind, op.State, state, msg);
    }

    private RecoveryItem RecoverBringBack(Operation op)
    {
        var current = op.Source;
        var original = op.Target;
        var staging = op.Staging ?? original + ".fsrestore-" + op.Id;

        bool originalIsRealFolder = Directory.Exists(original) && !Junction.IsLink(original);
        if (originalIsRealFolder && !Directory.Exists(staging) && Directory.Exists(current) &&
            op.State is OperationState.Swapped or OperationState.Tested or OperationState.LinkRemoved or OperationState.Verified)
        {
            // The verified copy is back in place. Only remove the moved data if both still match.
            var check = TreeOps.Verify(current, original, compareHashes: false, CancellationToken.None);
            if (check.Ok)
            {
                var message = "Recovered: " + FinishBringBack(op.Id, op.RelatedId, current);
                return new RecoveryItem(op.Id, op.Kind, op.State, OperationState.Completed, message);
            }
            var attention = $"Both {original} and {current} exist but differ; kept both. Check them and delete the one you don't need";
            _journal.Advance(op.Id, OperationState.NeedsAttention, attention, "Restored folder differs from moved data");
            return new RecoveryItem(op.Id, op.Kind, op.State, OperationState.NeedsAttention, attention);
        }

        bool restored = TryRollbackBringBack(original, current, staging, out var error);
        var state = restored ? OperationState.RolledBack : OperationState.NeedsAttention;
        var msg = restored
            ? "Recovered: bringing it back was interrupted and undone; the move is still in place"
            : $"Recovery could not restore the link ({error}); nothing was deleted";
        _journal.Advance(op.Id, state, msg, restored ? null : error);
        return new RecoveryItem(op.Id, op.Kind, op.State, state, msg);
    }

    // ------------------------------------------------------------------ helpers

    private string FinishMove(long id, string backup, bool keepBackup)
    {
        if (keepBackup)
        {
            const string kept = "Moved. The original is kept as a backup";
            _journal.Advance(id, OperationState.Completed, $"{kept} at {backup}");
            return $"{kept} at {backup}.";
        }
        try
        {
            TreeOps.DeleteTree(backup);
            _journal.Advance(id, OperationState.Completed, "Moved. The original was removed and the space freed");
            return "Moved. The original was removed and the space freed.";
        }
        catch (Exception ex)
        {
            // The move itself worked; never roll back here, the data is safe in the target.
            var message = $"Moved, but the original couldn't be fully removed ({ex.Message}). You can delete {backup} later";
            _journal.Advance(id, OperationState.Completed, message);
            return message + ".";
        }
    }

    private string FinishBringBack(long id, long? moveId, string current)
    {
        string message;
        try
        {
            TreeOps.DeleteTree(current);
            RemoveEmptyParents(current, levels: 2);
            message = $"Brought back. The copy at {current} was removed";
        }
        catch (Exception ex)
        {
            message = $"Brought back, but the copy at {current} couldn't be fully removed ({ex.Message})";
        }
        _journal.Advance(id, OperationState.Completed, message);
        if (moveId is long m) _journal.Advance(m, OperationState.BroughtBack, $"Brought back by operation {id}");
        return message + ".";
    }

    /// <summary>
    /// Removes folders the move created around the copy (D:\Apps\&lt;app&gt;) once they are empty.
    /// Only empty folders are removed, never a drive root.
    /// </summary>
    private static void RemoveEmptyParents(string path, int levels)
    {
        var dir = Path.GetDirectoryName(PathSafety.Normalize(path));
        for (int i = 0; i < levels && dir is not null; i++)
        {
            if (string.Equals(dir, Path.GetPathRoot(dir), StringComparison.OrdinalIgnoreCase)) return;
            try
            {
                if (!Directory.Exists(dir) || Directory.EnumerateFileSystemEntries(dir).Any()) return;
                Directory.Delete(dir, recursive: false);
            }
            catch (IOException) { return; }
            catch (UnauthorizedAccessException) { return; }
            dir = Path.GetDirectoryName(dir);
        }
    }

    /// <summary>Puts the original folder back and removes our copy. Never deletes the only copy of the data.</summary>
    private static bool TryRollbackMove(string src, string dst, string backup, bool targetPreexisted, out string? error)
    {
        error = null;
        try
        {
            if (Junction.IsLink(src) || (Directory.Exists(src) && new DirectoryInfo(src).Attributes.HasFlag(FileAttributes.ReparsePoint)))
                Junction.Delete(src);

            if (!Directory.Exists(src) && Directory.Exists(backup))
                Directory.Move(backup, src);

            bool originalBack = Directory.Exists(src) && !Junction.IsLink(src);
            if (!originalBack)
            {
                error = $"The original folder isn't at {src} and no backup was found at {backup}";
                return false;
            }

            if (Directory.Exists(dst) && !PathSafety.AreSame(dst, src))
            {
                // Compare where the paths really lead, not their text: if a link now makes the target lead
                // into the original, deleting it would delete the original.
                var realDst = SafePaths.FinalPath(dst);
                var realSrc = SafePaths.FinalPath(src);
                if (realDst is null || realSrc is null || PathSafety.IsSameOrUnder(realDst, realSrc) || PathSafety.IsSameOrUnder(realSrc, realDst))
                {
                    error = $"{dst} now leads to {realDst ?? "an unknown place"}; the copy was left in place";
                    return false;
                }
                TreeOps.DeleteTree(dst);
                if (targetPreexisted) Directory.CreateDirectory(dst);
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>Puts the link back at the original path and removes the partial restore copy.</summary>
    private static bool TryRollbackBringBack(string original, string current, string staging, out string? error)
    {
        error = null;
        try
        {
            if (!Directory.Exists(current))
            {
                error = $"The moved data at {current} is missing";
                return false;
            }

            if (Directory.Exists(original) && !Junction.IsLink(original))
            {
                // The restored copy had already replaced the link: put it back aside.
                if (Directory.Exists(staging)) TreeOps.DeleteTree(staging);
                Directory.Move(original, staging);
            }

            if (!Directory.Exists(original))
                Junction.Create(original, current);

            if (Directory.Exists(staging)) TreeOps.DeleteTree(staging);

            var link = Junction.GetTarget(original);
            if (link is null || !PathSafety.AreSame(link, current))
            {
                error = $"{original} doesn't point to {current}";
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static void TestLink(string link, string target)
    {
        var actual = Junction.GetTarget(link) ?? throw new MoveFailedException("The link wasn't created");
        if (!PathSafety.AreSame(actual, target))
            throw new MoveFailedException($"The link points to {actual}, not {target}");
        if (TreeOps.CountEntries(link) != TreeOps.CountEntries(target))
            throw new MoveFailedException("The folder looks different through the link");

        var sample = Directory.EnumerateFiles(link, "*", new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            MaxRecursionDepth = 3,
            AttributesToSkip = FileAttributes.ReparsePoint,
        }).FirstOrDefault();
        if (sample is not null)
        {
            using var stream = new FileStream(sample, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            stream.ReadByte();
        }
    }
}
