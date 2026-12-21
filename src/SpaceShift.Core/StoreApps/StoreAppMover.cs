using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Moving;
using Windows.Management.Deployment;

namespace SpaceShift.Core.StoreApps;

/// <summary>
/// Moves Microsoft Store apps with Windows' own package API (the same one as Settings > Apps > Move).
/// Windows copies, switches and cleans up the package itself and undoes the move if it fails.
/// </summary>
public static class StoreAppMover
{
    public static async Task<MoveResult> MoveAsync(OperationJournal journal, string packageFamilyName, string targetDriveRoot,
        IProgress<MoveProgress>? progress = null, CancellationToken ct = default)
    {
        var root = targetDriveRoot.Length == 2 ? targetDriveRoot + "\\" : targetDriveRoot;
        var pm = new PackageManager();
        var package = pm.FindPackagesForUser(string.Empty, packageFamilyName).FirstOrDefault();
        if (package is null)
            return new MoveResult(0, OperationState.Rejected, $"The Store app {packageFamilyName} isn't installed for you.");

        var fullName = package.Id.FullName;
        var from = SafeInstalledPath(package) ?? "?";
        var op = journal.Create(OperationKind.MoveStoreApp, from, root, new MoveOptions(), tag: fullName);

        var volume = Volumes.Get(root);
        if (!volume.IsReady || volume.DriveType != DriveType.Fixed || !volume.SupportsLinks)
        {
            const string why = "Store apps can only move to an internal NTFS drive";
            journal.Advance(op.Id, OperationState.Rejected, why);
            return new MoveResult(op.Id, OperationState.Rejected, why + ".");
        }

        try
        {
            journal.Advance(op.Id, OperationState.Copying, $"Asking Windows to move {fullName} to {root}");
            var target = await FindOrAddVolumeAsync(pm, root);
            var operation = pm.MovePackageToVolumeAsync(fullName, DeploymentOptions.None, target);
            operation.Progress = (_, p) => progress?.Report(new MoveProgress("Copying", p.percentage, 100));
            using (ct.Register(() => { try { operation.Cancel(); } catch (Exception) { } }))
            {
                var result = await operation;
                if (result.ExtendedErrorCode is { } error && error.HResult != 0)
                    throw new InvalidOperationException(string.IsNullOrWhiteSpace(result.ErrorText) ? error.Message : result.ErrorText);
            }
            var moved = pm.FindPackagesForUser(string.Empty, packageFamilyName).FirstOrDefault();
            var now = moved is null ? root : SafeInstalledPath(moved) ?? root;
            journal.Advance(op.Id, OperationState.Completed, $"Windows moved the app to {now}");
            return new MoveResult(op.Id, OperationState.Completed, $"Moved. Windows now keeps the app at {now}.");
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            bool cancelled = ex is OperationCanceledException || ct.IsCancellationRequested;
            var message = cancelled
                ? "Cancelled. Windows keeps the app where it was."
                : $"Windows couldn't move the app: {ex.Message}";
            journal.Advance(op.Id, OperationState.RolledBack, message, cancelled ? null : ex.Message);
            return new MoveResult(op.Id, OperationState.RolledBack, message);
        }
    }

    /// <summary>A Store app move interrupted by a crash: Windows finished or undid it on its own; record that we don't know which.</summary>
    public static IReadOnlyList<RecoveryItem> Recover(OperationJournal journal)
    {
        var items = new List<RecoveryItem>();
        foreach (var op in journal.Unfinished().Where(o => o.Kind == OperationKind.MoveStoreApp))
        {
            const string message = "Interrupted. Windows completes or undoes Store app moves on its own; check the app in Settings > Apps";
            journal.Advance(op.Id, OperationState.RolledBack, message);
            items.Add(new RecoveryItem(op.Id, op.Kind, op.State, OperationState.RolledBack, message));
        }
        return items;
    }

    private static async Task<PackageVolume> FindOrAddVolumeAsync(PackageManager pm, string root)
    {
        var volumes = await pm.GetPackageVolumesAsync();
        var existing = volumes.FirstOrDefault(v => !v.IsOffline &&
            string.Equals(Path.GetPathRoot(v.PackageStorePath), root, StringComparison.OrdinalIgnoreCase));
        if (existing is not null) return existing;
        try
        {
            return await pm.AddPackageVolumeAsync(Path.Combine(root, "WindowsApps"));
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Windows needs an app folder on {root} first. Open Settings > System > Storage > Advanced storage settings > " +
                $"Where new content is saved, choose {root.TrimEnd('\\')} for new apps, then try again. ({ex.Message})", ex);
        }
    }

    private static string? SafeInstalledPath(Windows.ApplicationModel.Package package)
    {
        try { return package.InstalledPath; }
        catch (Exception) { return null; }
    }
}
