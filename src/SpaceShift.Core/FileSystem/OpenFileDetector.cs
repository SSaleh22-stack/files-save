using System.Text;
using static SpaceShift.Core.FileSystem.NativeMethods;

namespace SpaceShift.Core.FileSystem;

/// <summary>Finds programs that have files open in a folder, using the Windows Restart Manager.</summary>
public static class OpenFileDetector
{
    /// <summary>
    /// Names of processes using files in <paramref name="folder"/>. Programs and libraries are checked
    /// first, then other files, up to <paramref name="maxFiles"/> files in total.
    /// </summary>
    public static IReadOnlyList<string> FindProcessesUsing(string folder, int maxFiles = 2000)
    {
        var files = CandidateFiles(folder, maxFiles);
        if (files.Count == 0) return [];

        var key = new StringBuilder(CCH_RM_SESSION_KEY + 1);
        if (RmStartSession(out uint session, 0, key) != 0) return [];
        try
        {
            if (RmRegisterResources(session, (uint)files.Count, files.ToArray(), 0, null, 0, null) != 0) return [];

            uint needed;
            uint count = 0;
            uint reasons = 0;
            int rc = RmGetList(session, out needed, ref count, null, ref reasons);
            if (rc == 0) return [];
            if (rc != ERROR_MORE_DATA) return [];

            var infos = new RM_PROCESS_INFO[needed];
            count = needed;
            rc = RmGetList(session, out needed, ref count, infos, ref reasons);
            if (rc != 0) return [];

            return infos.Take((int)count)
                .Select(i => $"{i.strAppName} (PID {i.Process.dwProcessId})")
                .Distinct()
                .ToList();
        }
        finally
        {
            RmEndSession(session);
        }
    }

    private static List<string> CandidateFiles(string folder, int maxFiles)
    {
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
        };
        var programs = new List<string>();
        var others = new List<string>();
        try
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*", options))
            {
                var ext = System.IO.Path.GetExtension(file);
                if (ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) || ext.Equals(".dll", StringComparison.OrdinalIgnoreCase))
                    programs.Add(file);
                else if (others.Count < maxFiles)
                    others.Add(file);
                if (programs.Count >= maxFiles) break;
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }

        return programs.Concat(others).Take(maxFiles).ToList();
    }
}
