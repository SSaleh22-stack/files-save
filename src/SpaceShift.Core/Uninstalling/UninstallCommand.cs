using System.Text.RegularExpressions;
using SpaceShift.Core.Models;

namespace SpaceShift.Core.Uninstalling;

/// <summary>An app's own uninstaller, taken apart from the command line its installer wrote in the registry.</summary>
public sealed partial record UninstallCommand(string Program, string Arguments, bool IsWindowsInstaller)
{
    private static readonly string[] Extensions = [".exe", ".com", ".bat", ".cmd"];

    /// <summary>Whether the app can be offered for uninstalling. The uninstaller itself may still turn out to be missing.</summary>
    public static bool IsOffered(InstalledApp app) =>
        !app.CannotBeRemoved && (app.Kind == AppKind.Store ? app.PackageFamilyName is not null : !string.IsNullOrWhiteSpace(app.UninstallCommand));

    /// <summary>
    /// Null when the uninstaller isn't there. Paths with spaces but without quotes are common, so the program is the
    /// first part of the line that names a file: "C:\Program Files\App\remove.exe /x" must never start "C:\Program.exe"
    /// unless the line really says so.
    /// </summary>
    public static UninstallCommand? Parse(string? commandLine, Func<string, bool>? fileExists = null)
    {
        fileExists ??= File.Exists;
        var line = Environment.ExpandEnvironmentVariables(commandLine ?? string.Empty).Trim();
        if (line.Length == 0) return null;

        if (WindowsInstaller().Match(line) is { Success: true } msi)
        {
            var arguments = msi.Groups["args"].Value.Trim();
            // Most entries say /I, which opens "change or repair". Windows' own Installed apps page uses /X too.
            if (ProductCode().Match(arguments) is { Success: true } product) arguments = "/X" + product.Value;
            return new UninstallCommand(System("msiexec.exe"), arguments, true);
        }

        if (line[0] == '"')
        {
            int end = line.IndexOf('"', 1);
            return end < 0 ? null : Resolve(line[1..end], line[(end + 1)..], fileExists);
        }

        for (int i = 1; i <= line.Length; i++)
        {
            if (i < line.Length && line[i] != ' ') continue;
            var program = line[..i];
            if (Extensions.Any(e => program.EndsWith(e, StringComparison.OrdinalIgnoreCase)) && Resolve(program, line[i..], fileExists) is { } found)
                return found;
        }
        return null;
    }

    private static UninstallCommand? Resolve(string program, string arguments, Func<string, bool> fileExists)
    {
        program = program.Trim();
        // "rundll32.exe dfshim.dll,…": a bare name means Windows' own program, never one from the current folder or the PATH.
        if (program.Length > 0 && Path.GetFileName(program) == program) program = System(program);
        if (!Path.IsPathFullyQualified(program) || !Extensions.Contains(Path.GetExtension(program), StringComparer.OrdinalIgnoreCase)) return null;
        return fileExists(program) ? new UninstallCommand(program, arguments.Trim(), false) : null;
    }

    private static string System(string name) => Path.Combine(Environment.SystemDirectory, name);

    [GeneratedRegex(@"^""?(?:[^""]*\\)?msiexec(?:\.exe)?""?\s+(?<args>.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex WindowsInstaller();

    [GeneratedRegex(@"\{[0-9A-F]{8}(?:-[0-9A-F]{4}){3}-[0-9A-F]{12}\}", RegexOptions.IgnoreCase)]
    private static partial Regex ProductCode();
}
