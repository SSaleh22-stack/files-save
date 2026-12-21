using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Moving;
using SpaceShift.Core.Sizing;

namespace SpaceShift.Core.UserFolders;

public sealed record UserFolderInfo(UserFolder Folder, string Path, bool IsDefault, bool BackedUpByOneDrive, long? SizeBytes);

/// <summary>
/// Moves Windows user folders (Desktop, Documents, Downloads, Pictures, Music, Videos) the way Windows supports:
/// copy → verify → point Windows at the new place → remove the old copy. No junction is left behind,
/// so every app asks Windows for the folder and finds the new place. Every step is journaled.
/// </summary>
public sealed class UserFolderMover
{
    private readonly OperationJournal _journal;
    private readonly IKnownFolderApi _api;
    private readonly IFaultInjector? _faults;

    public UserFolderMover(OperationJournal journal, IKnownFolderApi? api = null, IFaultInjector? faults = null)
    {
        _journal = journal;
        _api = api ?? new WindowsKnownFolders();
        _faults = faults;
    }

    public IReadOnlyList<UserFolderInfo> List(bool measure, CancellationToken ct = default)
    {
        var oneDrive = Environment.GetEnvironmentVariable("OneDrive");
        var list = new List<UserFolderInfo>();
        foreach (var folder in Enum.GetValues<UserFolder>())
        {
            var path = _api.GetPath(folder);
            if (path is null) continue;
            bool isDefault = PathSafety.AreSame(path, _api.DefaultPath(folder));
            bool backedUp = !string.IsNullOrEmpty(oneDrive) && PathSafety.IsSameOrUnder(path, oneDrive);
            long? size = measure && Directory.Exists(path) ? FolderSizer.Measure(path, ct).Bytes : null;
            list.Add(new UserFolderInfo(folder, path, isDefault, backedUp, size));
        }
        return list;
    }

    /// <summary>Suggested new place: &lt;drive&gt;:\&lt;user name&gt;\&lt;folder&gt;, e.g. D:\Sara\Documents.</summary>
    public static string SuggestTarget(UserFolder folder, string driveRoot)
    {
        var root = driveRoot.Length == 2 ? driveRoot + "\\" : driveRoot;
        return Path.Combine(root, Planning.MovePlanner.SanitizeFolderName(Environment.UserName), folder.ToString());
    }

    public PreflightResult Check(UserFolder folder, string target, MoveOptions options)
    {
        var checks = new List<CheckResult>();
        var current = _api.GetPath(folder);
        if (current is null)
        {
            checks.Add(new CheckResult("Folder exists", false, $"Windows doesn't know where {folder} is"));
            return new PreflightResult(checks, 0, 0);
        }
        var src = PathSafety.Normalize(current);
        string dst;
        try { dst = PathSafety.Normalize(target); }
        catch (Exception ex)
        {
            checks.Add(new CheckResult("Paths are valid", false, ex.Message));
            return new PreflightResult(checks, 0, 0);
        }

        if (!Directory.Exists(src))
        {
            checks.Add(new CheckResult("Folder exists", false, $"{src} was not found"));
            return new PreflightResult(checks, 0, 0);
        }
        checks.Add(new CheckResult("Folder exists", true, src));

        var oneDrive = Environment.GetEnvironmentVariable("OneDrive");
        if (!string.IsNullOrEmpty(oneDrive) && PathSafety.IsSameOrUnder(src, oneDrive))
            checks.Add(new CheckResult("Not backed up by OneDrive", false,
                "OneDrive backs up this folder. Turn off folder backup in OneDrive settings first, then move it."));

        if (PathSafety.AreSame(src, dst))
            checks.Add(new CheckResult("Target is allowed", false, "That's where the folder already is"));
        else if (PathSafety.IsSameOrUnder(dst, src) || PathSafety.IsSameOrUnder(src, dst))
            checks.Add(new CheckResult("Target is allowed", false, "The new place can't be inside the folder, or the other way round"));
        else if (PathSafety.IsProtected(dst, out var why) && !IsDefaultOfSomeFolder(dst))
            checks.Add(new CheckResult("Target is allowed", false, why));
        else if (Enum.GetValues<UserFolder>().Where(f => f != folder).Select(_api.GetPath).Any(p => p is not null && PathSafety.AreSame(p, dst)))
            checks.Add(new CheckResult("Target is allowed", false, "Another user folder is already there"));
        else
            checks.Add(new CheckResult("Target is allowed", true, dst));

        if (File.Exists(dst) || (Directory.Exists(dst) && Directory.EnumerateFileSystemEntries(dst).Any()))
            checks.Add(new CheckResult("Target is free", false, $"{dst} already exists and isn't empty"));
        else
            checks.Add(new CheckResult("Target is free", true, Directory.Exists(dst) ? "Empty folder" : "Will be created"));

        var volume = Volumes.Get(dst);
        if (!volume.IsReady)
        {
            checks.Add(new CheckResult("Target drive is ready", false, $"Drive {volume.Root} isn't ready"));
        }
        else
        {
            checks.Add(volume.DriveType switch
            {
                DriveType.Fixed => new CheckResult("Internal drive", true, $"{volume.Root} is an internal drive"),
                DriveType.Removable => new CheckResult("Internal drive", false,
                    $"{volume.Root} is removable; the folder is unavailable while it's unplugged", CheckSeverity.Warning),
                _ => new CheckResult("Internal drive", false, $"{volume.Root} is a {volume.DriveType} drive"),
            });
            if (!volume.SupportsLinks)
                checks.Add(new CheckResult("NTFS drive", false, $"{volume.Format} doesn't keep file permissions", CheckSeverity.Warning));
        }
        if (Volumes.SameVolume(src, dst))
            checks.Add(new CheckResult("Different drive", false, "Same drive: the folder moves but no space is freed", CheckSeverity.Warning));

        var size = FolderSizer.Measure(src);
        checks.Add(size.Inaccessible > 0
            ? new CheckResult("Everything can be read", false, $"{size.Inaccessible} folder(s) can't be read")
            : new CheckResult("Everything can be read", true, $"{size.Files:N0} files, {size.Directories:N0} folders"));
        long needed = size.Bytes + Math.Max(size.Bytes / 20, 256L * 1024 * 1024);
        if (volume.IsReady)
            checks.Add(volume.FreeBytes >= needed
                ? new CheckResult("Enough space", true, $"{Bytes.Format(volume.FreeBytes)} free, {Bytes.Format(size.Bytes)} needed")
                : new CheckResult("Enough space", false, $"Needs {Bytes.Format(needed)}; {Bytes.Format(volume.FreeBytes)} free"));

        if (!options.SkipOpenFileCheck)
        {
            var users = OpenFileDetector.FindProcessesUsing(src);
            checks.Add(users.Count == 0
                ? new CheckResult("Not in use", true, "No program has files open here")
                : new CheckResult("Not in use", false, "In use by " + string.Join(", ", users.Take(3)) + ". Close it first."));
        }
        return new PreflightResult(checks, size.Bytes, size.Files);
    }

    private bool IsDefaultOfSomeFolder(string path) =>
        Enum.GetValues<UserFolder>().Any(f => PathSafety.AreSame(_api.DefaultPath(f), path));

    public async Task<MoveResult> MoveAsync(UserFolder folder, string target, MoveOptions? options = null,
        IProgress<MoveProgress>? progress = null, CancellationToken ct = default, long? relatedId = null)
    {
        options ??= new MoveOptions();
        var preflight = Check(folder, target, options);
        var current = _api.GetPath(folder);
        string src, dst;
        try
        {
            src = current is null ? string.Empty : PathSafety.Normalize(current);
            dst = PathSafety.Normalize(target);
        }
        catch (Exception) when (!preflight.Passed)
        {
            return new MoveResult(0, OperationState.Rejected, "Checks failed. Nothing was changed.", preflight);
        }
        bool targetPreexisted = Directory.Exists(dst);
        var op = _journal.Create(OperationKind.MoveUserFolder, src, dst, options, relatedId, targetPreexisted, folder.ToString());

        if (!preflight.Passed)
        {
            _journal.Advance(op.Id, OperationState.Rejected,
                "Checks failed: " + string.Join("; ", preflight.Failures.Select(c => $"{c.Name}: {c.Detail}")));
            return new MoveResult(op.Id, OperationState.Rejected, "Checks failed. Nothing was changed.", preflight);
        }

        var backup = src + ".fsbak-" + op.Id;
        _journal.SetDetails(op.Id, staging: backup, bytes: preflight.SourceBytes, files: preflight.SourceFiles);
        try
        {
            _journal.Advance(op.Id, OperationState.Copying, $"Copying {Bytes.Format(preflight.SourceBytes)} to {dst}");
            var copyProgress = new InlineProgress<long>(b => progress?.Report(new MoveProgress("Copying", b, preflight.SourceBytes)));
            await Task.Run(() => TreeOps.Copy(src, dst, options.PreservePermissions, copyProgress, ct), ct);
            _journal.Advance(op.Id, OperationState.Copied, "Copied");
            _faults?.Hit("uf-after-copy");

            progress?.Report(new MoveProgress("Verifying", preflight.SourceBytes, preflight.SourceBytes));
            var verify = await Task.Run(() => TreeOps.Verify(src, dst, options.Verify == VerifyMode.Hashes, ct), ct);
            if (!verify.Ok) throw new MoveFailedException("The copy doesn't match: " + string.Join("; ", verify.Problems.Take(5)));
            _journal.Advance(op.Id, OperationState.Verified, $"Verified {verify.FilesChecked:N0} files");
            _faults?.Hit("uf-after-verify");

            ct.ThrowIfCancellationRequested();
            progress?.Report(new MoveProgress("Linking", preflight.SourceBytes, preflight.SourceBytes));
            _api.SetPath(folder, dst);
            _journal.Advance(op.Id, OperationState.Redirected, $"Windows now keeps {folder} at {dst}");
            _faults?.Hit("uf-after-redirect");
        }
        catch (SimulatedCrashException)
        {
            throw;
        }
        catch (Exception ex)
        {
            bool restored = TryRollback(folder, src, dst, targetPreexisted, out var error);
            var state = restored ? OperationState.RolledBack : OperationState.NeedsAttention;
            var message = restored
                ? $"The move failed and was rolled back; {folder} is unchanged. Reason: {ex.Message}"
                : $"The move failed and could not be fully rolled back ({error}). Reason: {ex.Message}";
            _journal.Advance(op.Id, state, message, ex.Message);
            return new MoveResult(op.Id, state, message, preflight);
        }

        var finish = FinishMove(op.Id, src, backup, options.KeepBackup);
        return new MoveResult(op.Id, OperationState.Completed, finish, preflight);
    }

    /// <summary>Moves a user folder back to its default place in the user profile.</summary>
    public Task<MoveResult> BringBackAsync(long operationId, IProgress<MoveProgress>? progress = null, CancellationToken ct = default)
    {
        var op = _journal.Get(operationId);
        if (op is null || op.Kind != OperationKind.MoveUserFolder || op.State != OperationState.Completed ||
            !Enum.TryParse<UserFolder>(op.Tag, out var folder))
            return Task.FromResult(new MoveResult(operationId, OperationState.Rejected, "Only a completed user folder move can be brought back."));
        return BringBackCore(folder, op, progress, ct);
    }

    private async Task<MoveResult> BringBackCore(UserFolder folder, Operation move, IProgress<MoveProgress>? progress, CancellationToken ct)
    {
        var result = await MoveAsync(folder, move.Source, move.Options with { KeepBackup = false }, progress, ct, move.Id);
        if (result.Succeeded) _journal.Advance(move.Id, OperationState.BroughtBack, $"Brought back by operation {result.OperationId}");
        return result;
    }

    /// <summary>Finishes or rolls back user folder moves that were interrupted.</summary>
    public IReadOnlyList<RecoveryItem> Recover()
    {
        var results = new List<RecoveryItem>();
        foreach (var op in _journal.Unfinished().Where(o => o.Kind == OperationKind.MoveUserFolder))
        {
            if (!Enum.TryParse<UserFolder>(op.Tag, out var folder))
            {
                _journal.Advance(op.Id, OperationState.NeedsAttention, "Unknown user folder in the journal");
                results.Add(new RecoveryItem(op.Id, op.Kind, op.State, OperationState.NeedsAttention, "Unknown user folder"));
                continue;
            }
            var backup = op.Staging ?? op.Source + ".fsbak-" + op.Id;
            var now = _api.GetPath(folder);
            bool redirected = op.State is OperationState.Redirected || (now is not null && PathSafety.AreSame(now, op.Target));
            if (redirected)
            {
                var message = "Recovered: " + FinishMove(op.Id, op.Source, backup, op.Options.KeepBackup);
                results.Add(new RecoveryItem(op.Id, op.Kind, op.State, OperationState.Completed, message));
                continue;
            }
            bool restored = TryRollback(folder, op.Source, op.Target, op.TargetPreexisted, out var error);
            var state = restored ? OperationState.RolledBack : OperationState.NeedsAttention;
            var msg = restored ? $"Recovered: the interrupted move of {folder} was rolled back" : $"Recovery couldn't clean up ({error})";
            _journal.Advance(op.Id, state, msg, restored ? null : error);
            results.Add(new RecoveryItem(op.Id, op.Kind, op.State, state, msg));
        }
        return results;
    }

    /// <summary>After Windows points at the new place: set the old copy aside, then delete it. Never rolls back.</summary>
    private string FinishMove(long id, string src, string backup, bool keepBackup)
    {
        string message;
        try
        {
            if (Directory.Exists(src) && !Directory.Exists(backup)) Directory.Move(src, backup);
            if (!keepBackup && Directory.Exists(backup))
            {
                TreeOps.DeleteTree(backup);
                message = "Moved. The old copy was removed and the space freed";
            }
            else
            {
                message = $"Moved. The old copy is kept at {backup}";
            }
        }
        catch (Exception ex)
        {
            message = $"Moved, but the old copy couldn't be fully removed ({ex.Message}). You can delete it later";
        }
        _journal.Advance(id, OperationState.Completed, message);
        return message + ".";
    }

    /// <summary>Puts Windows back on the original folder (if needed) and removes the partial copy.</summary>
    private bool TryRollback(UserFolder folder, string src, string dst, bool targetPreexisted, out string? error)
    {
        error = null;
        try
        {
            var now = _api.GetPath(folder);
            if (now is not null && PathSafety.AreSame(now, dst)) _api.SetPath(folder, src);
            if (!Directory.Exists(src))
            {
                error = $"The original folder isn't at {src}";
                return false;
            }
            if (Directory.Exists(dst) && !PathSafety.AreSame(dst, src))
            {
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
}
