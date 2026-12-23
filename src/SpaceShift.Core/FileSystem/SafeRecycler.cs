using System.Runtime.InteropServices;

namespace SpaceShift.Core.FileSystem;

public enum RecycleOutcome
{
    Recycled,
    /// <summary>Windows would have deleted it for good (no Recycle Bin on the drive, or it's too big). Nothing was deleted.</summary>
    NotRecyclable,
    /// <summary>Windows deleted it although it was asked to recycle it. The checks are there to prevent this; if it happens, say so.</summary>
    DeletedForGood,
    /// <summary>In use or not allowed. It is still there, or part of it is.</summary>
    Failed,
}

public sealed record RecycleResult(RecycleOutcome Outcome, string? Error = null);

/// <summary>
/// Moves files and folders to the Recycle Bin, or leaves them alone. Windows deletes for good, without a word, what the
/// Recycle Bin can't take. Two checks prevent that: the size is compared with the Recycle Bin's limit (for a single
/// big file Windows gives no sign beforehand), and Windows is stopped when it says it won't recycle something.
/// </summary>
public static class SafeRecycler
{
    public static Task<RecycleResult> RecycleAsync(string path) => RecycleAsync(path, RecycleBinSpace.Of);

    internal static async Task<RecycleResult> RecycleAsync(string path, Func<string, RecycleBinSpace> bin) =>
        (await OnShellThreadAsync(() => [RecycleOne(path, bin)]))[0];

    /// <summary>
    /// Several things in one go, so Windows asks for administrator permission at most once. Each has its own result,
    /// in the same order; one that fails doesn't stop the others.
    /// </summary>
    /// <param name="owner">The window the administrator prompt belongs to.</param>
    public static Task<IReadOnlyList<RecycleResult>> RecycleAsync(IReadOnlyList<string> paths, IntPtr owner) =>
        OnShellThreadAsync(() => RecycleMany(paths, owner, RecycleBinSpace.Of));

    internal static Task<IReadOnlyList<RecycleResult>> RecycleAsync(IReadOnlyList<string> paths, Func<string, RecycleBinSpace> bin) =>
        OnShellThreadAsync(() => RecycleMany(paths, IntPtr.Zero, bin));

    private static Task<IReadOnlyList<RecycleResult>> OnShellThreadAsync(Func<IReadOnlyList<RecycleResult>> action)
    {
        var done = new TaskCompletionSource<IReadOnlyList<RecycleResult>>(TaskCreationOptions.RunContinuationsAsynchronously);
        // The shell needs a thread of the single-threaded kind.
        var thread = new Thread(() =>
        {
            try { done.SetResult(action()); }
            catch (Exception ex) { done.SetException(ex); }
        }) { IsBackground = true, Name = "Recycle" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static bool IsExpected(Exception ex) => ex is COMException or IOException or UnauthorizedAccessException or ArgumentException;

    /// <summary>Measured now, not taken from a scan that may be old.</summary>
    private static bool Fits(string path, Func<string, RecycleBinSpace> bin) =>
        bin(path).CanTake(Directory.Exists(path) ? Sizing.FolderSizer.Measure(path).Bytes : new FileInfo(path).Length);

    private static RecycleResult RecycleOne(string path, Func<string, RecycleBinSpace> bin)
    {
        try { return Recycle(path, bin); }
        catch (Exception ex) when (IsExpected(ex)) { return new RecycleResult(RecycleOutcome.Failed, ex.Message); }
    }

    private static IReadOnlyList<RecycleResult> RecycleMany(IReadOnlyList<string> paths, IntPtr owner, Func<string, RecycleBinSpace> bin)
    {
        var results = new RecycleResult?[paths.Count];
        var watchers = new Watcher?[paths.Count];
        var operation = (IFileOperation)new FileOperation();
        try
        {
            operation.SetOperationFlags(FOF_SILENT | FOF_NOCONFIRMATION | FOF_ALLOWUNDO | FOF_NOERRORUI | FOF_NO_CONNECTED_ELEMENTS
                                        | FOFX_RECYCLEONDELETE | FOFX_ADDUNDORECORD | FOFX_SHOWELEVATIONPROMPT);
            if (owner != IntPtr.Zero) operation.SetOwnerWindow(owner);
            var itemId = typeof(IShellItem).GUID;
            for (int i = 0; i < paths.Count; i++)
            {
                try
                {
                    if (!Fits(paths[i], bin))
                    {
                        results[i] = new RecycleResult(RecycleOutcome.NotRecyclable);
                        continue;
                    }
                    SHCreateItemFromParsingName(paths[i], IntPtr.Zero, ref itemId, out var item);
                    var watcher = new Watcher();
                    operation.DeleteItem(item, watcher);
                    watchers[i] = watcher;
                }
                catch (Exception ex) when (IsExpected(ex)) { results[i] = new RecycleResult(RecycleOutcome.Failed, ex.Message); }
            }
            int hr = watchers.Any(w => w is not null) ? operation.PerformOperations() : 0;
            for (int i = 0; i < paths.Count; i++)
            {
                if (results[i] is null) results[i] = ResultOf(paths[i], watchers[i]!, hr, aborted: false);
            }
            return results!;
        }
        finally
        {
            Marshal.FinalReleaseComObject(operation);
        }
    }

    private static RecycleResult ResultOf(string path, Watcher watcher, int hr, bool aborted)
    {
        if (watcher.WouldDelete) return new RecycleResult(RecycleOutcome.NotRecyclable);
        if (aborted || watcher.Result < 0 || File.Exists(path) || Directory.Exists(path))
        {
            int error = watcher.Result < 0 ? watcher.Result : hr;
            return new RecycleResult(RecycleOutcome.Failed, error < 0 ? Marshal.GetExceptionForHR(error)?.Message : null);
        }
        return new RecycleResult(watcher.InBin ? RecycleOutcome.Recycled : RecycleOutcome.DeletedForGood);
    }

    private static RecycleResult Recycle(string path, Func<string, RecycleBinSpace> bin)
    {
        if (!Fits(path, bin)) return new RecycleResult(RecycleOutcome.NotRecyclable);

        var watcher = new Watcher();
        var operation = (IFileOperation)new FileOperation();
        try
        {
            operation.SetOperationFlags(FOF_SILENT | FOF_NOCONFIRMATION | FOF_ALLOWUNDO | FOF_NOERRORUI | FOF_NO_CONNECTED_ELEMENTS
                                        | FOFX_RECYCLEONDELETE | FOFX_EARLYFAILURE | FOFX_ADDUNDORECORD);
            var itemId = typeof(IShellItem).GUID;
            SHCreateItemFromParsingName(path, IntPtr.Zero, ref itemId, out var item);
            operation.DeleteItem(item, watcher);
            int hr = operation.PerformOperations();
            operation.GetAnyOperationsAborted(out bool aborted);
            return ResultOf(path, watcher, hr, aborted: hr < 0 || aborted);
        }
        finally
        {
            Marshal.FinalReleaseComObject(operation);
        }
    }

    /// <summary>Hears about each item before Windows deletes it, and says no when it isn't going to the Recycle Bin.</summary>
    [ComVisible(true)]
    private sealed class Watcher : IFileOperationProgressSink
    {
        public bool WouldDelete { get; private set; }
        public int Result { get; private set; }
        public bool InBin { get; private set; }

        public int PreDeleteItem(uint flags, IntPtr item)
        {
            if ((flags & TSF_DELETE_RECYCLE_IF_POSSIBLE) != 0) return 0;
            WouldDelete = true;
            return E_ABORT;
        }

        public int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr inBin)
        {
            if (inBin != IntPtr.Zero) InBin = true;
            if (result < 0 && Result == 0) Result = result;
            return 0;
        }

        public int StartOperations() => 0;
        public int FinishOperations(int result) => 0;
        public int PreRenameItem(uint flags, IntPtr item, string? newName) => 0;
        public int PostRenameItem(uint flags, IntPtr item, string? newName, int result, IntPtr created) => 0;
        public int PreMoveItem(uint flags, IntPtr item, IntPtr folder, string? newName) => 0;
        public int PostMoveItem(uint flags, IntPtr item, IntPtr folder, string? newName, int result, IntPtr created) => 0;
        public int PreCopyItem(uint flags, IntPtr item, IntPtr folder, string? newName) => 0;
        public int PostCopyItem(uint flags, IntPtr item, IntPtr folder, string? newName, int result, IntPtr created) => 0;
        public int PreNewItem(uint flags, IntPtr folder, string? newName) => 0;
        public int PostNewItem(uint flags, IntPtr folder, string? newName, string? template, uint attributes, int result, IntPtr created) => 0;
        public int UpdateProgress(uint total, uint soFar) => 0;
        public int ResetTimer() => 0;
        public int PauseTimer() => 0;
        public int ResumeTimer() => 0;
    }

    private const int E_ABORT = unchecked((int)0x80004004);
    private const uint TSF_DELETE_RECYCLE_IF_POSSIBLE = 0x80;
    private const uint FOF_SILENT = 0x4, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_NOERRORUI = 0x400,
        FOF_NO_CONNECTED_ELEMENTS = 0x2000, // Deleting page.html must not take page_files along.
        FOFX_SHOWELEVATIONPROMPT = 0x40000, // Even though other messages are off.
        FOFX_RECYCLEONDELETE = 0x80000, FOFX_EARLYFAILURE = 0x100000, FOFX_ADDUNDORECORD = 0x20000000;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr context, ref Guid id, out IShellItem item);

    [ComImport, Guid("3AD05575-8857-4850-9277-11B85BDB8E09")]
    private class FileOperation;

    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem;

    [ComImport, Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        void Advise(IFileOperationProgressSink sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
        void SetProgressDialog(IntPtr dialog);
        void SetProperties(IntPtr properties);
        void SetOwnerWindow(IntPtr owner);
        void ApplyPropertiesToItem(IShellItem item);
        void ApplyPropertiesToItems(IntPtr items);
        void RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string newName, IFileOperationProgressSink? sink);
        void RenameItems(IntPtr items, [MarshalAs(UnmanagedType.LPWStr)] string newName);
        void MoveItem(IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName, IFileOperationProgressSink? sink);
        void MoveItems(IntPtr items, IShellItem folder);
        void CopyItem(IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName, IFileOperationProgressSink? sink);
        void CopyItems(IntPtr items, IShellItem folder);
        void DeleteItem(IShellItem item, IFileOperationProgressSink? sink);
        void DeleteItems(IntPtr items);
        void NewItem(IShellItem folder, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string? template, IFileOperationProgressSink? sink);
        [PreserveSig] int PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }

    [ComImport, Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperationProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int result);
        [PreserveSig] int PreRenameItem(uint flags, IntPtr item, [MarshalAs(UnmanagedType.LPWStr)] string? newName);
        [PreserveSig] int PostRenameItem(uint flags, IntPtr item, [MarshalAs(UnmanagedType.LPWStr)] string? newName, int result, IntPtr created);
        [PreserveSig] int PreMoveItem(uint flags, IntPtr item, IntPtr folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName);
        [PreserveSig] int PostMoveItem(uint flags, IntPtr item, IntPtr folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName, int result, IntPtr created);
        [PreserveSig] int PreCopyItem(uint flags, IntPtr item, IntPtr folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName);
        [PreserveSig] int PostCopyItem(uint flags, IntPtr item, IntPtr folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName, int result, IntPtr created);
        [PreserveSig] int PreDeleteItem(uint flags, IntPtr item);
        [PreserveSig] int PostDeleteItem(uint flags, IntPtr item, int result, IntPtr inBin);
        [PreserveSig] int PreNewItem(uint flags, IntPtr folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName);
        [PreserveSig] int PostNewItem(uint flags, IntPtr folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName, [MarshalAs(UnmanagedType.LPWStr)] string? template, uint attributes, int result, IntPtr created);
        [PreserveSig] int UpdateProgress(uint total, uint soFar);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }
}
