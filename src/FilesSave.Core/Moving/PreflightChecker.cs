using FilesSave.Core.FileSystem;
using FilesSave.Core.Sizing;

namespace FilesSave.Core.Moving;

/// <summary>The checks that run before any move. Nothing is changed when one fails.</summary>
public static class PreflightChecker
{
    public static PreflightResult Check(string source, string target, MoveOptions options)
    {
        var checks = new List<CheckResult>();
        string src, dst;
        try
        {
            src = PathSafety.Normalize(source);
            dst = PathSafety.Normalize(target);
        }
        catch (Exception ex)
        {
            checks.Add(new CheckResult("Paths are valid", false, ex.Message));
            return new PreflightResult(checks, 0, 0);
        }

        // The folder itself
        var srcInfo = new DirectoryInfo(src);
        if (!srcInfo.Exists)
        {
            checks.Add(new CheckResult("Folder exists", false, $"{src} was not found"));
            return new PreflightResult(checks, 0, 0);
        }
        checks.Add(new CheckResult("Folder exists", true, src));

        if (srcInfo.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            checks.Add(new CheckResult("Not already moved", false,
                $"{src} is already a link to {Junction.GetTarget(src) ?? "another place"}"));
            return new PreflightResult(checks, 0, 0);
        }
        checks.Add(new CheckResult("Not already moved", true, "It's a normal folder"));

        checks.Add(PathSafety.IsProtected(src, out var srcWhy)
            ? new CheckResult("Safe to move", false, srcWhy)
            : new CheckResult("Safe to move", true, "Not a Windows or system folder"));

        // The target
        if (PathSafety.IsProtected(dst, out var dstWhy))
            checks.Add(new CheckResult("Target is allowed", false, dstWhy));
        else if (PathSafety.IsSameOrUnder(dst, src) || PathSafety.IsSameOrUnder(src, dst))
            checks.Add(new CheckResult("Target is allowed", false, "The target can't be inside the folder, or the folder inside the target"));
        else
            checks.Add(new CheckResult("Target is allowed", true, dst));

        if (File.Exists(dst))
            checks.Add(new CheckResult("Target is free", false, $"A file already exists at {dst}"));
        else if (Directory.Exists(dst) && Directory.EnumerateFileSystemEntries(dst).Any())
            checks.Add(new CheckResult("Target is free", false, $"{dst} already exists and isn't empty"));
        else
            checks.Add(new CheckResult("Target is free", true, Directory.Exists(dst) ? "Empty folder" : "Will be created"));

        // The target drive
        var targetVolume = Volumes.Get(dst);
        if (!targetVolume.IsReady)
        {
            checks.Add(new CheckResult("Target drive is ready", false, $"Drive {targetVolume.Root} isn't ready"));
        }
        else
        {
            checks.Add(targetVolume.DriveType switch
            {
                DriveType.Fixed => new CheckResult("Internal drive", true, $"{targetVolume.Root} is an internal drive"),
                DriveType.Removable => new CheckResult("Internal drive", false, $"{targetVolume.Root} is removable; an app breaks when it's unplugged"),
                DriveType.Network => new CheckResult("Internal drive", false, $"{targetVolume.Root} is a network drive; links can't point there"),
                _ => new CheckResult("Internal drive", false, $"{targetVolume.Root} is a {targetVolume.DriveType} drive"),
            });
            checks.Add(targetVolume.SupportsLinks
                ? new CheckResult("NTFS drive", true, $"{targetVolume.Format} supports links and permissions")
                : new CheckResult("NTFS drive", false, $"{targetVolume.Format} doesn't support links and permissions; use an NTFS drive"));
        }

        if (Volumes.SameVolume(src, dst))
        {
            checks.Add(options.AllowSameVolume
                ? new CheckResult("Different drive", false, "Same drive as the folder (allowed for testing)", CheckSeverity.Warning)
                : new CheckResult("Different drive", false, "The target is on the same drive, so no space would be freed"));
        }
        else
        {
            checks.Add(new CheckResult("Different drive", true, $"{Volumes.Get(src).Root} → {targetVolume.Root}"));
        }

        // Size and space
        var size = FolderSizer.Measure(src);
        if (size.Inaccessible > 0)
            checks.Add(new CheckResult("Everything can be read", false,
                $"{size.Inaccessible} folder(s) can't be read; run as administrator"));
        else
            checks.Add(new CheckResult("Everything can be read", true, $"{size.Files:N0} files, {size.Directories:N0} folders"));

        long margin = Math.Max(size.Bytes / 20, 256L * 1024 * 1024);
        long needed = size.Bytes + margin;
        if (targetVolume.IsReady)
        {
            checks.Add(targetVolume.FreeBytes >= needed
                ? new CheckResult("Enough space", true, $"{Bytes.Format(targetVolume.FreeBytes)} free, {Bytes.Format(size.Bytes)} needed")
                : new CheckResult("Enough space", false, $"Needs {Bytes.Format(needed)} including a safety margin; {Bytes.Format(targetVolume.FreeBytes)} free"));
        }

        // Programs using the folder
        if (!options.SkipOpenFileCheck)
        {
            var users = OpenFileDetector.FindProcessesUsing(src);
            checks.Add(users.Count == 0
                ? new CheckResult("Not in use", true, "No program has files open here")
                : new CheckResult("Not in use", false, "In use by " + string.Join(", ", users.Take(3)) + ". Close it first."));
        }

        return new PreflightResult(checks, size.Bytes, size.Files);
    }
}
