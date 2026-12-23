using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Moving;
using SpaceShift.Core.UserFolders;

namespace SpaceShift.Core.ExternalDrives;

public enum DriveFormat { ExFat, Ntfs, Fat32 }

public sealed record DriveResetOptions
{
    public DriveFormat Format { get; init; } = DriveFormat.ExFat;
    public string Label { get; init; } = string.Empty;
    /// <summary>Overwrite the whole drive, so files can't be recovered. Can take hours.</summary>
    public bool EraseEverything { get; init; }
}

public enum DriveResetOutcome { Done, Refused, Failed, Cancelled }

public sealed record DriveResetResult(DriveResetOutcome Outcome, string Message)
{
    /// <summary>The drive was reset, but Windows didn't take the new name.</summary>
    public bool NameNotSet { get; init; }
    public bool Succeeded => Outcome == DriveResetOutcome.Done;
}

public enum ResetBlock { None, WriteProtected, HoldsMovedFolders, HoldsUserFolders, UsedByWindows, HoldsThisApp }

/// <summary>
/// Erases an external drive and formats it anew with Windows' own format.com. Needs administrator rights.
/// The drive is looked at again right before erasing: it must still be external and the very same drive.
/// </summary>
public static partial class DriveReset
{
    public const long Fat32MaxBytes = 32L * 1024 * 1024 * 1024;

    public static int MaxLabelLength(DriveFormat format) => format == DriveFormat.Ntfs ? 32 : 11;

    public static bool IsValidLabel(string label, DriveFormat format) =>
        label.Length <= MaxLabelLength(format) && !label.Any(c => char.IsControl(c) || "*?/\\|,;:+=<>[]\".".Contains(c))
        && label == label.Trim() && !label.StartsWith('-');

    public static string? OptionsProblem(ExternalDrive drive, DriveResetOptions options)
    {
        if (!Enum.IsDefined(options.Format)) return "Unknown format.";
        if (!IsValidLabel(options.Label, options.Format)) return "The drive name is too long or has characters Windows doesn't allow.";
        if (options.Format == DriveFormat.Fat32 && Math.Max(drive.TotalBytes, drive.IsReadable ? 0 : drive.DeviceBytes) > Fat32MaxBytes)
            return "FAT32 only works for drives up to 32 GB.";
        return null;
    }

    /// <summary>Why this drive shouldn't be erased: something on the PC still depends on it.</summary>
    public static ResetBlock FindBlock(ExternalDrive drive, OperationJournal journal, string? appDirectory = null, IKnownFolderApi? folders = null)
    {
        if (drive.IsWriteProtected) return ResetBlock.WriteProtected;
        bool Here(string? path) => !string.IsNullOrEmpty(path) && string.Equals(Path.GetPathRoot(path), drive.Root, StringComparison.OrdinalIgnoreCase);

        if (Here(appDirectory ?? AppContext.BaseDirectory)) return ResetBlock.HoldsThisApp;
        if (Here(Environment.SystemDirectory) || File.Exists(Path.Combine(drive.Root, "pagefile.sys"))) return ResetBlock.UsedByWindows;
        folders ??= new WindowsKnownFolders();
        if (Enum.GetValues<UserFolder>().Any(f => Here(folders.GetPath(f)))) return ResetBlock.HoldsUserFolders;
        // By volume too: the drive may have had another letter when the folder was moved.
        bool moved = journal.List(100_000).Any(o =>
            o.Kind is OperationKind.Move or OperationKind.MoveStoreApp && o.State is not (OperationState.BroughtBack or OperationState.RolledBack or OperationState.Rejected or OperationState.Removed)
            && (o.TargetVolume is null ? Here(o.Target) : string.Equals(o.TargetVolume, drive.VolumeGuid, StringComparison.OrdinalIgnoreCase)));
        return moved ? ResetBlock.HoldsMovedFolders : ResetBlock.None;
    }

    /// <param name="root">The drive letter the person chose.</param>
    /// <param name="expectedIdentity"><see cref="ExternalDrive.Identity"/> of the drive they saw when they confirmed.</param>
    /// <param name="percent">Progress when erasing everything.</param>
    public static Task<DriveResetResult> RunAsync(string root, string expectedIdentity, DriveResetOptions options,
        IProgress<int>? percent = null, CancellationToken ct = default) =>
        RunAsync(root, expectedIdentity, options, ExternalDriveFinder.Get, FormatAsync, SetName, percent, ct);

    internal delegate Task<(int ExitCode, string Output)> Formatter(ExternalDrive drive, DriveResetOptions options, IProgress<int>? percent, CancellationToken ct);

    internal static async Task<DriveResetResult> RunAsync(string root, string expectedIdentity, DriveResetOptions options,
        Func<string, ExternalDrive?> find, Formatter format, Func<ExternalDrive, string, bool> setName, IProgress<int>? percent, CancellationToken ct)
    {
        static DriveResetResult Refuse(string why) => new(DriveResetOutcome.Refused, why);

        if (find(root) is not { } drive) return Refuse("The drive isn't connected any more, or it isn't an external drive. Nothing was erased.");
        if (!string.Equals(drive.Identity, expectedIdentity, StringComparison.Ordinal))
            return Refuse("The drive changed since you chose it. Nothing was erased.");
        if (drive.IsWriteProtected) return Refuse("The drive is write-protected. Nothing was erased.");
        if (OptionsProblem(drive, options) is { } problem) return Refuse(problem + " Nothing was erased.");
        if (ct.IsCancellationRequested) return Refuse("Cancelled. Nothing was erased.");

        try
        {
            var (exit, output) = await format(drive, options, percent, ct);
            if (exit != 0)
                return new DriveResetResult(DriveResetOutcome.Failed,
                    output.Split('\n', '\r').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0) ?? $"Format stopped with code {exit}.");
        }
        catch (OperationCanceledException)
        {
            return new DriveResetResult(DriveResetOutcome.Cancelled, "Stopped part-way. The drive can't be used until you reset it again.");
        }
        catch (Exception ex) when (ex is IOException or System.ComponentModel.Win32Exception)
        {
            return new DriveResetResult(DriveResetOutcome.Failed, ex.Message);
        }

        // Trust the drive, not the tool's word.
        var after = find(root);
        if (after is not { IsReadable: true } || !string.Equals(after.Format, FormatName(options.Format), StringComparison.OrdinalIgnoreCase))
            return new DriveResetResult(DriveResetOutcome.Failed, "Windows can't read the drive after formatting it.");
        bool named = options.Label.Length == 0 || setName(drive, options.Label);
        return new DriveResetResult(DriveResetOutcome.Done, $"Formatted as {after.Format}" + (named ? "" : ", but Windows couldn't set the name")) { NameNotSet = !named };
    }

    internal static string FormatName(DriveFormat format) => format switch
    {
        DriveFormat.Ntfs => "NTFS",
        DriveFormat.Fat32 => "FAT32",
        _ => "exFAT",
    };

    /// <summary>
    /// The volume is named by its GUID, so a drive letter that moves to another drive can't redirect the format.
    /// The drive's name is set afterwards: format.com refuses names with spaces or non-Latin letters.
    /// </summary>
    internal static string[] FormatArguments(string volumeGuid, DriveResetOptions options) =>
    [
        volumeGuid.TrimEnd('\\'), "/FS:" + FormatName(options.Format),
        options.EraseEverything ? "/P:0" : "/Q", "/X", "/Y", // /Y: don't ask, the person already confirmed.
    ];

    internal static async Task<(int, string)> FormatAsync(ExternalDrive drive, DriveResetOptions options, IProgress<int>? percent, CancellationToken ct)
    {
        var exe = Path.Combine(Environment.SystemDirectory, "format.com");
        return await ToolProcess.RunAsync(exe, FormatArguments(drive.VolumeGuid, options), text =>
        {
            if (options.EraseEverything && ReadPercent(text) is { } p) percent?.Report(p);
        }, ct);
    }

    internal static bool SetName(ExternalDrive drive, string label) => SetVolumeLabelW(drive.VolumeGuid.TrimEnd('\\') + "\\", label);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetVolumeLabelW(string root, string label);

    /// <summary>The last "42 percent completed." in what format.com just wrote (the words depend on Windows' language).</summary>
    internal static int? ReadPercent(string text)
    {
        int? last = null;
        foreach (Match m in PercentLine().Matches(text))
            if (int.Parse(m.Groups[1].Value) is <= 100 and var value) last = value;
        return last;
    }

    [GeneratedRegex(@"(?:^|[\r\n])\s*(\d{1,3})\s+\p{L}+\s+\p{L}+\s*\.")]
    private static partial Regex PercentLine();

    public static OperationState StateFor(DriveResetOutcome outcome) => outcome switch
    {
        DriveResetOutcome.Done => OperationState.Completed,
        DriveResetOutcome.Refused => OperationState.Rejected,
        _ => OperationState.NeedsAttention,
    };

    /// <summary>Closes resets that a crash or power cut interrupted: there is nothing to roll back, only to say so.</summary>
    public static IReadOnlyList<RecoveryItem> Recover(OperationJournal journal)
    {
        var items = new List<RecoveryItem>();
        foreach (var op in journal.Unfinished().Where(o => o.Kind == OperationKind.ResetDrive))
        {
            const string message = "Interrupted while the drive was being reset. If Windows can't read it, reset it again.";
            journal.Advance(op.Id, OperationState.NeedsAttention, message);
            items.Add(new RecoveryItem(op.Id, op.Kind, op.State, OperationState.NeedsAttention, message));
        }
        return items;
    }
}
