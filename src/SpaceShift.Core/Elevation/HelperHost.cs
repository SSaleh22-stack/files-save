using System.Text;
using SpaceShift.Core.ExternalDrives;
using SpaceShift.Core.FileSystem;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Moving;

namespace SpaceShift.Core.Elevation;

/// <summary>
/// Runs inside the elevated helper. Accepts a short list of operations from the app over a pipe,
/// re-checks every path itself, and records everything in its own journal, which only administrators
/// can change. It never reads the app's journal, so editing that file can't steer the helper.
/// </summary>
public sealed class HelperHost
{
    private readonly Stream _stream;
    private readonly OperationJournal _journal;
    private readonly string _token;
    private readonly IFaultInjector? _faults;
    private readonly HelperPolicy _policy;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private StreamWriter? _writer;
    private CancellationTokenSource? _opCts;
    private Task? _opTask;

    public HelperHost(Stream stream, OperationJournal journal, string token, HelperPolicy? policy = null, IFaultInjector? faults = null)
    {
        _stream = stream;
        _journal = journal;
        _token = token;
        _policy = policy ?? HelperPolicy.Installed;
        _faults = faults;
    }

    public async Task RunAsync(CancellationToken ct = default)
    {
        var reader = new BoundedLineReader(_stream, HelperJson.MaxLineLength);
        _writer = new StreamWriter(_stream, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
        await SendAsync(new HelperMessage { Type = HelperMessageType.Hello, Token = _token, Version = AppInfo.Version });

        bool appGone = false;
        try
        {
            while (!ct.IsCancellationRequested)
            {
                string? line;
                try { line = await reader.ReadLineAsync(ct); }
                catch (Exception ex) when (ex is IOException or HelperException) { line = null; }
                if (line is null)
                {
                    appGone = true;
                    break;
                }

                HelperRequest? request;
                try { request = HelperJson.Read<HelperRequest>(line); }
                catch (Exception)
                {
                    await SendAsync(new HelperMessage { Type = HelperMessageType.Error, Error = "The request couldn't be read." });
                    continue;
                }
                if (request is null) continue;
                if (request.Type == HelperRequestType.Exit) break;
                if (request.Type == HelperRequestType.Cancel)
                {
                    _opCts?.Cancel();
                    continue;
                }
                if (_opTask is { IsCompleted: false })
                {
                    await SendAsync(Error(request.Id, "Another operation is still running."));
                    continue;
                }
                _opCts = new CancellationTokenSource();
                var opToken = _opCts.Token;
                _opTask = Task.Run(() => HandleAsync(request, opToken), CancellationToken.None);
            }
        }
        finally
        {
            // If the app went away mid-operation, cancel: the engine rolls back to a safe state.
            if (appGone || ct.IsCancellationRequested) _opCts?.Cancel();
            if (_opTask is not null)
            {
                try { await _opTask; } catch (Exception) { /* reported already */ }
            }
        }
    }

    private async Task HandleAsync(HelperRequest request, CancellationToken ct)
    {
        try
        {
            var message = request.Type switch
            {
                HelperRequestType.Move => await MoveAsync(request, ct),
                HelperRequestType.BringBack => await BringBackAsync(request, ct),
                HelperRequestType.Repair => Repair(request),
                HelperRequestType.Recover => Recover(request),
                HelperRequestType.Status => Status(request),
                HelperRequestType.ResetDrive => await ResetDriveAsync(request, ct),
                _ => Error(request.Id, "Unknown request."),
            };
            await SendAsync(message);
        }
        catch (Exception ex)
        {
            try { await SendAsync(Error(request.Id, ex.Message)); } catch (Exception) { /* the app is gone */ }
        }
    }

    private async Task<HelperMessage> MoveAsync(HelperRequest request, CancellationToken ct)
    {
        if (!TryCheckPaths(request.Source, request.Target, out var source, out var target, out var problem))
            return Error(request.Id, problem);
        if (!_policy.IsAllowedSource(source))
            return Error(request.Id, "The helper only moves folders from Program Files and ProgramData.");
        var container = _policy.ContainerFor(Path.GetPathRoot(target)!);
        if (!PathSafety.IsSameOrUnder(target, container) || PathSafety.AreSame(target, container))
            return Error(request.Id, $"The helper only moves folders into {container}.");
        if (Directory.Exists(target) || File.Exists(target))
            return Error(request.Id, $"{target} already exists.");
        if (SafePaths.FirstLinkInPath(source) is not null || SafePaths.FirstLinkInPath(target) is not null)
            return Error(request.Id, "A folder on the way is a link; the helper won't use it.");
        if (_policy.RequireAdminOnlySource && AdminOnlyProblem(source) is { } notSafe)
            return Error(request.Id, notSafe);
        if (_policy.SecureContainer)
            ProtectedContainer.EnsureSecure(Path.GetPathRoot(target)!);

        // The app can't switch off safety checks through the helper, and permissions always go along.
        var options = (request.Options ?? new MoveOptions()) with
        {
            SkipOpenFileCheck = false,
            PreservePermissions = true,
            AllowSameVolume = _policy.AllowSameVolume,
        };
        var engine = new MoveEngine(_journal, _faults);
        var result = await engine.MoveAsync(source, target, options, Progress(request.Id), ct,
            request.AppOperationId is long app ? ElevatedTag.Mirror(app) : null);
        return Outcome(request.Id, result);
    }

    private async Task<HelperMessage> BringBackAsync(HelperRequest request, CancellationToken ct)
    {
        var move = request.OperationId is long id ? _journal.Get(id) : null;
        if (move is null || move.Kind != OperationKind.Move)
            return Error(request.Id, "That move isn't in the helper's records.");
        if (!TryCheckPaths(move.Source, move.Target, out _, out _, out var problem))
            return Error(request.Id, problem);
        // The restore copy is made next to the original: that folder must be administrators-only too.
        if (_policy.RequireAdminOnlySource && Path.GetDirectoryName(move.Source) is { } parent
            && !ProtectedContainer.IsAdminOnly(new DirectoryInfo(parent), out var why, allowDeleting: true))
            return Error(request.Id, $"{parent} can be changed by other users ({why}); bringing it back with administrator rights isn't safe.");

        var engine = new MoveEngine(_journal, _faults);
        var result = await engine.BringBackAsync(move.Id, Progress(request.Id), ct,
            request.AppOperationId is long app ? ElevatedTag.Mirror(app) : null);
        return Outcome(request.Id, result);
    }

    /// <summary>Erases an external drive. It must still be the same external drive the person confirmed.</summary>
    private async Task<HelperMessage> ResetDriveAsync(HelperRequest request, CancellationToken ct)
    {
        if (request.Source is not { Length: 3 } root || request.DriveIdentity is null || request.ResetOptions is null)
            return Error(request.Id, "The drive to reset is missing.");
        DriveReset.Recover(_journal);
        // The helper's own journal decides: folders it moved there still have links in Program Files pointing at them.
        if (ExternalDriveFinder.Get(root) is { } drive && DriveReset.FindBlock(drive, _journal) is not ResetBlock.None and var block)
            return Error(request.Id, $"This drive can't be reset because it is still in use ({block}). Nothing was erased.");

        var op = _journal.Create(OperationKind.ResetDrive, root, DriveReset.FormatName(request.ResetOptions.Format), new MoveOptions(), tag: request.ResetOptions.Label);
        DriveResetResult result;
        try
        {
            var percent = new InlineProgress<int>(p => _ = SendAsync(new HelperMessage { Id = request.Id, Type = HelperMessageType.Progress, Percent = p }));
            result = await _policy.ResetDrive(root, request.DriveIdentity, request.ResetOptions, percent, ct);
        }
        catch (Exception ex)
        {
            result = new DriveResetResult(DriveResetOutcome.Failed, ex.Message);
        }
        _journal.Advance(op.Id, DriveReset.StateFor(result.Outcome), result.Message);
        return new HelperMessage { Id = request.Id, Type = HelperMessageType.DriveReset, DriveReset = result };
    }

    private HelperMessage Repair(HelperRequest request)
    {
        var move = request.OperationId is long id ? _journal.Get(id) : null;
        if (move is null || move.Kind != OperationKind.Move || move.State != OperationState.Completed)
            return Error(request.Id, "That move isn't in the helper's records.");
        var plan = LinkRepair.Plan(HealthChecker.Inspect(move));
        var result = plan is null
            ? new MoveResult(move.Id, OperationState.Rejected, "There's nothing the helper can repair for this move.")
            : LinkRepair.Repair(_journal, move, plan);
        return Outcome(request.Id, result);
    }

    private HelperMessage Recover(HelperRequest request)
    {
        var items = new MoveEngine(_journal, _faults).Recover();
        var recovered = items
            .Select(i => (Item: i, Op: _journal.Get(i.OperationId)))
            .Where(x => x.Op is not null)
            .Select(x => new RecoveredOperation(x.Item, ElevatedTag.AppId(x.Op!.Tag), x.Op!, _journal.Steps(x.Op!.Id).ToList()))
            .ToList();
        return new HelperMessage { Id = request.Id, Type = HelperMessageType.Recovered, Recovered = recovered };
    }

    /// <summary>The helper's record for one of the app's operations, if it has one.</summary>
    private HelperMessage Status(HelperRequest request)
    {
        var tag = request.AppOperationId is long app ? ElevatedTag.Mirror(app) : null;
        var op = tag is null ? null : _journal.List(10_000).FirstOrDefault(o => o.Tag == tag);
        return new HelperMessage
        {
            Id = request.Id,
            Type = HelperMessageType.Status,
            Operation = op,
            Steps = op is null ? null : _journal.Steps(op.Id).ToList(),
        };
    }

    /// <summary>Why moving <paramref name="source"/> with administrator rights isn't safe, or null when it is.</summary>
    private static string? AdminOnlyProblem(string source)
    {
        var parent = Path.GetDirectoryName(source);
        if (parent is not null && !ProtectedContainer.IsAdminOnly(new DirectoryInfo(parent), out var why, allowDeleting: true))
            return $"{parent} can be changed by other users ({why}), so moving {source} with administrator rights isn't safe.";
        if (ProtectedContainer.FirstChangeableByOthers(source) is { } open)
            return $"Other users can change {open}, so SpaceShift won't move {source} with administrator rights.";
        return null;
    }

    /// <summary>Every path is checked here again, whatever the app already checked.</summary>
    private static bool TryCheckPaths(string? source, string? target, out string src, out string dst, out string problem)
    {
        src = dst = string.Empty;
        problem = string.Empty;
        if (string.IsNullOrWhiteSpace(source) || string.IsNullOrWhiteSpace(target))
        {
            problem = "A folder path is missing.";
            return false;
        }
        try
        {
            src = PathSafety.Normalize(source);
            dst = PathSafety.Normalize(target);
        }
        catch (Exception ex)
        {
            problem = ex.Message;
            return false;
        }
        if (PathSafety.IsProtected(src, out var why) || PathSafety.IsProtected(dst, out why))
        {
            problem = why;
            return false;
        }
        return true;
    }

    private HelperMessage Outcome(int requestId, MoveResult result)
    {
        var op = _journal.Get(result.OperationId);
        return new HelperMessage
        {
            Id = requestId,
            Type = HelperMessageType.Result,
            Result = result,
            Operation = op,
            Steps = op is null ? [] : _journal.Steps(op.Id).ToList(),
        };
    }

    private IProgress<MoveProgress> Progress(int requestId)
    {
        long last = 0;
        return new InlineProgress<MoveProgress>(p =>
        {
            long now = Environment.TickCount64;
            if (now - last < 100 && p.BytesDone < p.BytesTotal) return;
            last = now;
            _ = SendAsync(new HelperMessage { Id = requestId, Type = HelperMessageType.Progress, Progress = p });
        });
    }

    private static HelperMessage Error(int id, string error) => new() { Id = id, Type = HelperMessageType.Error, Error = error };

    private async Task SendAsync(HelperMessage message)
    {
        await _writeLock.WaitAsync();
        try
        {
            await _writer!.WriteLineAsync(HelperJson.Write(message));
        }
        catch (IOException)
        {
            // The app closed the pipe.
        }
        finally
        {
            _writeLock.Release();
        }
    }
}
