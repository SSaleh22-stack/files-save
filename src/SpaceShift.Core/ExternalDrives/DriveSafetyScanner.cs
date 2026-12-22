using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SpaceShift.Core.ExternalDrives;

public enum VirusScanStatus
{
    Clean,
    ThreatsFound,
    /// <summary>The scan didn't finish, so nothing can be said about the drive.</summary>
    Failed,
    /// <summary>Microsoft Defender isn't on this PC or is turned off (another antivirus may be in charge).</summary>
    Unavailable,
}

/// <summary>Something Microsoft Defender detected.</summary>
public sealed record Threat(string Name, IReadOnlyList<string> Files);

public sealed record VirusScanResult(VirusScanStatus Status, IReadOnlyList<Threat> Threats, string? Error = null);

public enum SuspicionKind
{
    /// <summary>autorun.inf that starts a program.</summary>
    AutoRun,
    /// <summary>A program made to look like a document ("photo.jpg.exe").</summary>
    DisguisedProgram,
    /// <summary>A shortcut that runs commands.</summary>
    CommandShortcut,
    /// <summary>A program or shortcut standing in for a hidden folder of the same name.</summary>
    FolderImpostor,
    /// <summary>A hidden program at the top of the drive.</summary>
    HiddenProgram,
}

/// <summary>Something that isn't a known virus but is a common trick on USB drives.</summary>
public sealed record Suspicion(SuspicionKind Kind, string Path);

public sealed record DriveSafetyReport(VirusScanResult Virus, IReadOnlyList<Suspicion> Suspicions, int UnreadableFolders)
{
    public bool IsClean => Virus.Status == VirusScanStatus.Clean && Suspicions.Count == 0;
}

/// <summary>
/// Checks a drive with Microsoft Defender, and for tricks that USB malware uses. Checking only reports:
/// nothing is removed unless <see cref="RemoveThreatsAsync"/> is called.
/// </summary>
public static partial class DriveSafetyScanner
{
    public static async Task<DriveSafetyReport> ScanAsync(ExternalDrive drive, CancellationToken ct = default)
    {
        int unreadable = 0;
        var suspicions = Task.Run(() => FindSuspicions(drive.Root, out unreadable, ct), ct);
        var virus = await DefenderAsync(drive.Root, remove: false, ct);
        var found = await suspicions;
        // An unplugged drive must never be reported as clean.
        if (ExternalDriveFinder.Get(drive.Root)?.Identity != drive.Identity)
            virus = new VirusScanResult(VirusScanStatus.Failed, virus.Threats, "The drive was disconnected or changed during the scan.");
        return new DriveSafetyReport(virus, found, unreadable);
    }

    /// <summary>Lets Defender quarantine or remove what it finds, then checks the drive again.</summary>
    public static async Task<DriveSafetyReport> RemoveThreatsAsync(ExternalDrive drive, CancellationToken ct = default)
    {
        await DefenderAsync(drive.Root, remove: true, ct);
        return await ScanAsync(drive, ct);
    }

    // ---- Microsoft Defender

    /// <summary>Defender's command-line scanner, from the folders only administrators can change.</summary>
    internal static string? FindDefender()
    {
        string? installed = null;
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows Defender");
            installed = key?.GetValue("InstallLocation") as string;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
        }
        return new[] { installed, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Windows Defender") }
            .Where(p => !string.IsNullOrEmpty(p))
            .Select(p => Path.Combine(p!, "MpCmdRun.exe"))
            .FirstOrDefault(File.Exists);
    }

    internal static async Task<VirusScanResult> DefenderAsync(string path, bool remove, CancellationToken ct)
    {
        if (FindDefender() is not { } exe) return new VirusScanResult(VirusScanStatus.Unavailable, []);
        // Without -DisableRemediation, Defender acts on what it finds; with it, it only lists.
        string[] args = ["-Scan", "-ScanType", "3", "-File", path, .. remove ? Array.Empty<string>() : ["-DisableRemediation"]];
        var (exit, output) = await ToolProcess.RunAsync(exe, args, null, ct);
        return ReadDefender(exit, output);
    }

    /// <summary>Only exit code 0 with nothing listed counts as clean. Code 2 means threats, or that the scan failed.</summary>
    internal static VirusScanResult ReadDefender(int exitCode, string output)
    {
        var threats = new List<Threat>();
        List<string>? files = null;
        foreach (var raw in output.Split('\n'))
        {
            var line = raw.Trim();
            if (ThreatLine().Match(line) is { Success: true } threat)
            {
                files = [];
                threats.Add(new Threat(threat.Groups[1].Value, files));
            }
            else if (files is not null && ResourceLine().Match(line) is { Success: true } resource)
            {
                files.Add(resource.Groups[1].Value);
            }
        }
        if (threats.Count > 0) return new VirusScanResult(VirusScanStatus.ThreatsFound, threats);
        if (exitCode == 0) return new VirusScanResult(VirusScanStatus.Clean, []);
        // 0x800106BA and friends: the Defender service is off, usually because another antivirus is installed.
        bool off = output.Contains("800106ba", StringComparison.OrdinalIgnoreCase) || output.Contains("80070422", StringComparison.OrdinalIgnoreCase);
        var last = output.Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
        return new VirusScanResult(off ? VirusScanStatus.Unavailable : VirusScanStatus.Failed, [], last ?? $"Exit code {exitCode}");
    }

    [GeneratedRegex(@"^Threat\s+:\s*(\S.*)$")]
    private static partial Regex ThreatLine();

    [GeneratedRegex(@"^(?:file|containerfile|process|folder)\s*:\s*_?(\S.*)$", RegexOptions.IgnoreCase)]
    private static partial Regex ResourceLine();

    // ---- Tricks

    private static readonly HashSet<string> ProgramExtensions = Set("exe scr com pif bat cmd vbs vbe js jse wsf wsh hta ps1 msi cpl");
    private static readonly HashSet<string> DocumentExtensions = Set("jpg jpeg png gif bmp heic pdf doc docx xls xlsx ppt pptx txt rtf mp3 mp4 avi mov mkv wav zip rar");
    private static readonly string[] CommandPrograms = ["cmd.exe", "powershell", "pwsh", "wscript", "cscript", "mshta", "rundll32", "regsvr32"];

    private static HashSet<string> Set(string extensions) =>
        extensions.Split(' ').Select(e => "." + e).ToHashSet(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<Suspicion> FindSuspicions(string root, out int unreadable, CancellationToken ct = default)
    {
        unreadable = 0;
        var found = new List<Suspicion>();
        var top = DriveContents.Entries(new DirectoryInfo(root), ref unreadable, ct);
        var hiddenFolders = top.OfType<DirectoryInfo>().Where(d => d.Attributes.HasFlag(FileAttributes.Hidden))
            .Select(d => d.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var file in top.OfType<FileInfo>())
        {
            bool program = ProgramExtensions.Contains(file.Extension);
            if (file.Name.Equals("autorun.inf", StringComparison.OrdinalIgnoreCase) && StartsProgram(file))
                found.Add(new Suspicion(SuspicionKind.AutoRun, file.FullName));
            else if ((program || IsShortcut(file)) && hiddenFolders.Contains(Path.GetFileNameWithoutExtension(file.Name)))
                found.Add(new Suspicion(SuspicionKind.FolderImpostor, file.FullName));
            else if (program && file.Attributes.HasFlag(FileAttributes.Hidden))
                found.Add(new Suspicion(SuspicionKind.HiddenProgram, file.FullName));
            else if (InspectFile(file) is { } suspicion)
                found.Add(suspicion);
        }

        var pending = new Stack<DirectoryInfo>(top.OfType<DirectoryInfo>());
        while (pending.Count > 0)
        {
            foreach (var entry in DriveContents.Entries(pending.Pop(), ref unreadable, ct))
            {
                if (entry is DirectoryInfo dir) pending.Push(dir);
                else if (entry is FileInfo file && InspectFile(file) is { } suspicion) found.Add(suspicion);
            }
        }
        return found;
    }

    private static Suspicion? InspectFile(FileInfo file)
    {
        if (IsDisguised(file.Name)) return new Suspicion(SuspicionKind.DisguisedProgram, file.FullName);
        if (IsShortcut(file) && RunsCommands(file)) return new Suspicion(SuspicionKind.CommandShortcut, file.FullName);
        return null;
    }

    private static bool IsShortcut(FileInfo file) => file.Extension.Equals(".lnk", StringComparison.OrdinalIgnoreCase);

    /// <summary>"photo.jpg.exe", "photo.jpg      .exe", or a name with characters that reverse how it is shown.</summary>
    internal static bool IsDisguised(string name)
    {
        if (!ProgramExtensions.Contains(Path.GetExtension(name))) return false;
        if (name.Any(c => c is '\u202E' or '\u202D' or '\u2067')) return true;
        return DocumentExtensions.Contains(Path.GetExtension(Path.GetFileNameWithoutExtension(name).TrimEnd()));
    }

    private static bool StartsProgram(FileInfo autorun) =>
        // Setting only an icon and a name, as installers' sticks do, is harmless.
        ReadStart(autorun) is { } bytes && AutoRunCommand().IsMatch(Decode(bytes));

    [GeneratedRegex(@"^\s*(open|shellexecute|shell\\[^=]*\\command)\s*=\s*\S", RegexOptions.IgnoreCase | RegexOptions.Multiline)]
    private static partial Regex AutoRunCommand();

    private static bool RunsCommands(FileInfo shortcut)
    {
        if (ReadStart(shortcut) is not { } bytes) return false;
        // A shortcut keeps its target and arguments as plain or UTF-16 text, at any (odd or even) offset.
        var plain = Encoding.Latin1.GetString(bytes).Replace("\0", string.Empty);
        return CommandPrograms.Any(p => plain.Contains(p, StringComparison.OrdinalIgnoreCase));
    }

    private static string Decode(byte[] bytes)
    {
        using var reader = new StreamReader(new MemoryStream(bytes), Encoding.Latin1, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd().Replace("\0", string.Empty);
    }

    private static byte[]? ReadStart(FileInfo file)
    {
        try
        {
            using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var buffer = new byte[(int)Math.Min(stream.Length, 64 * 1024)];
            stream.ReadExactly(buffer);
            return buffer;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null; // Defender may have locked it; it reports the file itself.
        }
    }
}

/// <summary>Runs one of Windows' own command-line tools without a window. Cancelling stops the tool.</summary>
internal static class ToolProcess
{
    public static async Task<(int ExitCode, string Output)> RunAsync(string exe, IEnumerable<string> args, Action<string>? onText, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var info = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Environment.SystemDirectory,
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException($"{Path.GetFileName(exe)} didn't start.");
        process.StandardInput.Close(); // An unexpected question gets no answer instead of waiting forever.
        using var stop = ct.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        });

        var output = new StringBuilder();
        async Task ReadAsync(StreamReader reader)
        {
            var buffer = new char[1024];
            int read;
            while ((read = await reader.ReadAsync(buffer, CancellationToken.None)) > 0)
            {
                var text = new string(buffer, 0, read);
                lock (output) output.Append(text);
                onText?.Invoke(text);
            }
        }
        await Task.WhenAll(ReadAsync(process.StandardOutput), ReadAsync(process.StandardError));
        await process.WaitForExitAsync(CancellationToken.None);
        ct.ThrowIfCancellationRequested();
        return (process.ExitCode, output.ToString());
    }
}
