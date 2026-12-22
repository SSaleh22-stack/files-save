using System.Runtime.InteropServices;

namespace SpaceShift.App.Services;

/// <summary>Tells when a drive or memory card is connected or removed, from the messages Windows sends every window.</summary>
public sealed partial class DeviceWatcher : IDisposable
{
    private const uint WM_DEVICECHANGE = 0x0219;
    private const nuint DBT_DEVNODES_CHANGED = 0x0007, DBT_DEVICEARRIVAL = 0x8000, DBT_DEVICEREMOVECOMPLETE = 0x8004;
    private static readonly nuint Id = 0x5353;

    private readonly IntPtr _window;
    private readonly SubclassProc _proc; // Kept here so it isn't collected while Windows still calls it.

    public DeviceWatcher(IntPtr window, Action changed)
    {
        _window = window;
        _proc = (hwnd, message, wParam, lParam, _, _) =>
        {
            if (message == WM_DEVICECHANGE && wParam is DBT_DEVNODES_CHANGED or DBT_DEVICEARRIVAL or DBT_DEVICEREMOVECOMPLETE) changed();
            return DefSubclassProc(hwnd, message, wParam, lParam);
        };
        SetWindowSubclass(_window, _proc, Id, 0);
    }

    public void Dispose()
    {
        RemoveWindowSubclass(_window, _proc, Id);
        GC.KeepAlive(_proc);
    }

    private delegate nint SubclassProc(IntPtr hwnd, uint message, nuint wParam, nint lParam, nuint id, nuint data);

    [DllImport("comctl32.dll")]
    private static extern bool SetWindowSubclass(IntPtr hwnd, SubclassProc proc, nuint id, nuint data);

    [DllImport("comctl32.dll")]
    private static extern bool RemoveWindowSubclass(IntPtr hwnd, SubclassProc proc, nuint id);

    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(IntPtr hwnd, uint message, nuint wParam, nint lParam);
}
