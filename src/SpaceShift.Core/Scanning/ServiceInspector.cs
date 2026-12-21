using SpaceShift.Core.FileSystem;
using Microsoft.Win32;

namespace SpaceShift.Core.Scanning;

public sealed record ServiceInfo(string Name, string ImagePath, bool IsDriver);

/// <summary>Reads Windows services and drivers so apps that run one from their folder can be flagged.</summary>
public sealed class ServiceInspector
{
    private readonly List<ServiceInfo> _services = new();

    public ServiceInspector()
    {
        try
        {
            using var root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services");
            if (root is null) return;
            foreach (var name in root.GetSubKeyNames())
            {
                using var key = root.OpenSubKey(name);
                if (key?.GetValue("ImagePath") is not string image || string.IsNullOrWhiteSpace(image)) continue;
                // Type 1 = kernel driver, 2 = file system driver.
                bool driver = key.GetValue("Type") is int type && (type & 0x3) != 0;
                var expanded = Environment.ExpandEnvironmentVariables(image);
                if (expanded.StartsWith(@"\??\", StringComparison.Ordinal)) expanded = expanded[4..];
                _services.Add(new ServiceInfo(name, expanded, driver));
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
        }
    }

    /// <summary>Services and drivers whose program file is inside <paramref name="folder"/>.</summary>
    public IReadOnlyList<ServiceInfo> ServicesUnder(string folder)
    {
        var prefix = PathSafety.Normalize(folder) + "\\";
        return _services.Where(s => s.ImagePath.Contains(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
    }
}
