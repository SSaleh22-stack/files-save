using System.IO.Pipes;
using SpaceShift.Core.Elevation;
using SpaceShift.Core.Journal;

namespace SpaceShift.Helper;

/// <summary>
/// The elevated helper. Started by SpaceShift.exe with an administrator prompt; connects back to the pipe the
/// app created, checks that the app on the other end is SpaceShift.exe from its own protected folder, then
/// does only what <see cref="HelperHost"/> allows. Exits when the app is done or goes away.
/// </summary>
public static class Program
{
    private static readonly string Directory = AppContext.BaseDirectory;

    public static async Task<int> Main(string[] args)
    {
        EnforceRedirectionTrust();
        try
        {
            string? pipe = null, token = null;
            for (int i = 0; i + 1 < args.Length; i++)
            {
                if (args[i] == "--pipe") pipe = args[++i];
                else if (args[i] == "--token") token = args[++i];
            }
            if (!HelperTrust.IsValidPipeName(pipe) || string.IsNullOrEmpty(token) || token.Length != 64)
                return Fail(2, "Started without a valid pipe name and token.");
            if (!HelperTrust.IsProtectedInstallDirectory(Directory))
                return Fail(3, $"Not installed in a protected folder ({Directory}); the helper only runs from Program Files.");
#if !DEBUG
            // The folder must really be administrators-only: no link on the way, owned and writable by admins only.
            if (SpaceShift.Core.FileSystem.SafePaths.FirstLinkInPath(Directory) is { } link)
                return Fail(3, $"{link} is a link; the helper won't run from there.");
            if (!SpaceShift.Core.FileSystem.ProtectedContainer.IsAdminOnly(new DirectoryInfo(Directory), out var why))
                return Fail(3, $"{Directory} can be changed by other users ({why}); the helper won't run from there.");
#endif

            // Identification only: the app on the other end can't act with the helper's administrator rights.
            await using var client = new NamedPipeClientStream(".", pipe!, PipeDirection.InOut, PipeOptions.Asynchronous,
                System.Security.Principal.TokenImpersonationLevel.Identification);
            await client.ConnectAsync(15_000);

            var app = HelperTrust.ProcessImagePath(HelperTrust.ServerProcessId(client.SafePipeHandle));
            if (!HelperTrust.IsTrustedApp(app, Directory))
                return Fail(4, $"Refused a connection from {app ?? "an unknown program"}.");

            var data = HelperTrust.EnsureSecureDataDirectory(Directory);
#if !DEBUG
            AdoptFilesSaveJournal(data);
#endif
            using var journal = new OperationJournal(Path.Combine(data, "journal.db"));
            await new HelperHost(client, journal, token!).RunAsync();
            return 0;
        }
        catch (Exception ex)
        {
            return Fail(1, ex.ToString());
        }
    }

    /// <summary>
    /// Asks Windows not to follow links that non-administrators created when this process opens files
    /// (redirection trust, Windows 10 21H2 and later). Older Windows just say no; the other checks still apply.
    /// </summary>
    private static void EnforceRedirectionTrust()
    {
        const int ProcessRedirectionTrustPolicy = 16;
        var policy = new RedirectionTrustPolicy { Flags = 1 }; // EnforceRedirectionTrust
        SetProcessMitigationPolicy(ProcessRedirectionTrustPolicy, ref policy, (UIntPtr)System.Runtime.InteropServices.Marshal.SizeOf<RedirectionTrustPolicy>());
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct RedirectionTrustPolicy
    {
        public uint Flags;
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetProcessMitigationPolicy(int policy, ref RedirectionTrustPolicy buffer, UIntPtr length);

    /// <summary>
    /// Takes over the journal the helper kept in Program Files\Files Save (1.0 and earlier), so administrator
    /// moves made before the rename can still be undone. A problem here is logged and never stops the helper.
    /// </summary>
    private static void AdoptFilesSaveJournal(string data)
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (string.IsNullOrEmpty(programFiles)) return;
        try
        {
            if (HelperTrust.AdoptOldData(data, Path.Combine(programFiles, HelperTrust.OldInstallFolderName), requireAdminOnly: true) is { } from)
                Log($"took over the journal from {from}");
        }
        catch (Exception ex)
        {
            Log($"couldn't take over the old journal: {ex.Message}");
        }
    }

    private static int Fail(int code, string message)
    {
        Log($"exit {code}: {message}");
        return code;
    }

    private static void Log(string message)
    {
        try
        {
            var log = Path.Combine(Directory, "data", "helper.log");
            if (System.IO.Directory.Exists(Path.GetDirectoryName(log)))
                File.AppendAllText(log, $"[{DateTime.Now:O}] {message}{Environment.NewLine}");
        }
        catch (Exception)
        {
            // Logging must never hide the exit code.
        }
    }
}
