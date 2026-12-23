using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Moving;

namespace SpaceShift.Core.Uninstalling;

public enum TraceOutcome
{
    /// <summary>In the Recycle Bin.</summary>
    Removed,
    /// <summary>Windows deleted it instead of recycling it.</summary>
    DeletedForGood,
    AlreadyGone,
    /// <summary>Something changed since it was listed, and it may be in use by an app now.</summary>
    NoLongerSafe,
    /// <summary>The Recycle Bin can't take it.</summary>
    TooBig,
    /// <summary>In use, or administrator permission wasn't given.</summary>
    Failed,
}

public sealed record TraceResult(AppTrace Trace, TraceOutcome Outcome, string? Error = null)
{
    public bool IsGone => Outcome is TraceOutcome.Removed or TraceOutcome.DeletedForGood or TraceOutcome.AlreadyGone;
}

/// <summary>Sends what an uninstalled app left behind to the Recycle Bin, after checking each thing once more.</summary>
public static class TraceRemover
{
    /// <param name="finder">Made from a new scan, so an app installed meanwhile keeps its folders.</param>
    /// <param name="owner">The window an administrator prompt belongs to.</param>
    public static Task<IReadOnlyList<TraceResult>> RemoveAsync(IReadOnlyList<AppTrace> traces, AppTraceFinder finder, OperationJournal journal, IntPtr owner) =>
        RemoveAsync(traces, finder, journal, paths => SafeRecycler.RecycleAsync(paths, owner));

    internal static async Task<IReadOnlyList<TraceResult>> RemoveAsync(IReadOnlyList<AppTrace> traces, AppTraceFinder finder, OperationJournal journal,
        Func<IReadOnlyList<string>, Task<IReadOnlyList<RecycleResult>>> recycle)
    {
        var results = new List<TraceResult>();
        var allowed = new List<AppTrace>();
        await Task.Run(() =>
        {
            foreach (var trace in traces)
            {
                if (!Directory.Exists(trace.Path) && !File.Exists(trace.Path)) results.Add(new TraceResult(trace, TraceOutcome.AlreadyGone));
                else if (!finder.IsAllowed(trace)) results.Add(new TraceResult(trace, TraceOutcome.NoLongerSafe));
                else allowed.Add(trace);
            }
        });
        if (allowed.Count > 0)
        {
            var recycled = await recycle(allowed.Select(t => t.Path).ToList());
            results.AddRange(allowed.Zip(recycled, (trace, r) => new TraceResult(trace, r.Outcome switch
            {
                RecycleOutcome.Recycled => TraceOutcome.Removed,
                RecycleOutcome.DeletedForGood => TraceOutcome.DeletedForGood,
                RecycleOutcome.NotRecyclable => TraceOutcome.TooBig,
                _ => TraceOutcome.Failed,
            }, r.Error)));
        }

        foreach (var trace in results.Where(r => r.IsGone).Select(r => r.Trace)) FinishMove(trace, journal);

        var removed = results.Where(r => r.Outcome is TraceOutcome.Removed or TraceOutcome.DeletedForGood).ToList();
        if (removed.Count > 0)
        {
            var op = journal.Create(OperationKind.Cleanup, string.Join("; ", removed.Select(r => r.Trace.Path)),
                removed.All(r => r.Outcome == TraceOutcome.Removed) ? "Recycle Bin" : "Deleted", new MoveOptions(), tag: finder.App.Name);
            journal.SetDetails(op.Id, bytes: removed.Sum(r => r.Trace.Bytes), files: removed.Sum(r => r.Trace.Files));
            journal.Advance(op.Id, OperationState.Completed);
        }
        return results;
    }

    /// <summary>The moved folder is gone: takes away the link that led to it, and closes the move in History.</summary>
    private static void FinishMove(AppTrace trace, OperationJournal journal)
    {
        if (trace.MoveId is not long move) return;
        try
        {
            if (trace.LinkPath is { } link && AppTraceFinder.PointsTo(link, trace.Path)) Junction.Delete(link);
            journal.Advance(move, OperationState.Removed, $"{trace.Path} was removed after its app was uninstalled");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            // The link stays and leads nowhere. The move stays open, so History's health check says so.
        }
    }
}
