using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using SpaceShift.Core.ExternalDrives;
using SpaceShift.Core.Moving;

namespace SpaceShift.Core.Elevation;

/// <summary>The app's side of a conversation with the elevated helper. One operation at a time.</summary>
public sealed class HelperConnection : IAsyncDisposable
{
    private readonly Stream _stream;
    private readonly BoundedLineReader _reader;
    private readonly StreamWriter _writer;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly SemaphoreSlim _busy = new(1, 1);
    private readonly Process? _process;
    private int _nextId;

    private HelperConnection(Stream stream, Process? process)
    {
        _stream = stream;
        _process = process;
        _reader = new BoundedLineReader(stream, HelperJson.MaxLineLength);
        _writer = new StreamWriter(stream, new UTF8Encoding(false), 4096, leaveOpen: true) { AutoFlush = true, NewLine = "\n" };
    }

    /// <summary>Waits for the helper's greeting and checks it carries the secret this app gave it.</summary>
    public static async Task<HelperConnection> OpenAsync(Stream stream, string expectedToken, CancellationToken ct, Process? process = null)
    {
        var connection = new HelperConnection(stream, process);
        var hello = await connection.ReadAsync(ct) ?? throw new HelperException("The helper closed the connection.");
        if (hello.Type != HelperMessageType.Hello || hello.Token is null ||
            !CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(hello.Token), Encoding.UTF8.GetBytes(expectedToken)))
        {
            await connection.DisposeAsync();
            throw new HelperException("The helper didn't identify itself.");
        }
        return connection;
    }

    public async Task<HelperOutcome> MoveAsync(string source, string target, MoveOptions options, long appOperationId,
        IProgress<MoveProgress>? progress, CancellationToken ct)
    {
        var reply = await RequestAsync(new HelperRequest
        {
            Type = HelperRequestType.Move, Source = source, Target = target, Options = options, AppOperationId = appOperationId,
        }, progress, ct);
        return ToOutcome(reply);
    }

    public async Task<HelperOutcome> BringBackAsync(long helperOperationId, long appOperationId,
        IProgress<MoveProgress>? progress, CancellationToken ct)
    {
        var reply = await RequestAsync(new HelperRequest
        {
            Type = HelperRequestType.BringBack, OperationId = helperOperationId, AppOperationId = appOperationId,
        }, progress, ct);
        return ToOutcome(reply);
    }

    public async Task<HelperOutcome> RepairAsync(long helperOperationId, CancellationToken ct)
    {
        var reply = await RequestAsync(new HelperRequest { Type = HelperRequestType.Repair, OperationId = helperOperationId }, null, ct);
        return ToOutcome(reply);
    }

    public async Task<IReadOnlyList<RecoveredOperation>> RecoverAsync(CancellationToken ct)
    {
        var reply = await RequestAsync(new HelperRequest { Type = HelperRequestType.Recover }, null, ct);
        return reply.Recovered ?? [];
    }

    /// <summary>The helper's record for one of the app's operations, or null if the helper never started it.</summary>
    public async Task<HelperOutcome?> StatusAsync(long appOperationId, CancellationToken ct)
    {
        var reply = await RequestAsync(new HelperRequest { Type = HelperRequestType.Status, AppOperationId = appOperationId }, null, ct);
        return reply.Operation is null
            ? null
            : new HelperOutcome(new MoveResult(reply.Operation.Id, reply.Operation.State, string.Empty), reply.Operation, reply.Steps ?? []);
    }

    /// <summary>Erases an external drive and formats it anew.</summary>
    public async Task<DriveResetResult> ResetDriveAsync(ExternalDrive drive, DriveResetOptions options, IProgress<int>? percent, CancellationToken ct)
    {
        var reply = await RequestAsync(new HelperRequest
        {
            Type = HelperRequestType.ResetDrive, Source = drive.Root, DriveIdentity = drive.Identity, ResetOptions = options,
        }, null, ct, percent);
        return reply.DriveReset ?? throw new HelperException("The helper sent no result.");
    }

    private static HelperOutcome ToOutcome(HelperMessage reply) =>
        new(reply.Result ?? throw new HelperException("The helper sent no result."), reply.Operation, reply.Steps ?? []);

    private async Task<HelperMessage> RequestAsync(HelperRequest request, IProgress<MoveProgress>? progress, CancellationToken ct, IProgress<int>? percent = null)
    {
        await _busy.WaitAsync(ct);
        try
        {
            request.Id = Interlocked.Increment(ref _nextId);
            await WriteAsync(request);
            // Cancelling asks the helper to stop; its engine rolls back and still sends the result.
            using var registration = ct.Register(() => _ = WriteAsync(new HelperRequest { Type = HelperRequestType.Cancel }));
            while (true)
            {
                var message = await ReadAsync(CancellationToken.None)
                              ?? throw new HelperException("The helper stopped unexpectedly. SpaceShift will check the operation next time it starts.");
                if (message.Id != request.Id) continue;
                switch (message.Type)
                {
                    case HelperMessageType.Progress when message.Progress is not null:
                        progress?.Report(message.Progress);
                        break;
                    case HelperMessageType.Progress when message.Percent is { } p:
                        percent?.Report(p);
                        break;
                    case HelperMessageType.Error:
                        throw new HelperException(message.Error ?? "The helper reported an error.");
                    case HelperMessageType.Result or HelperMessageType.Recovered or HelperMessageType.Status or HelperMessageType.DriveReset:
                        return message;
                }
            }
        }
        finally
        {
            _busy.Release();
        }
    }

    private async Task WriteAsync(HelperRequest request)
    {
        await _writeLock.WaitAsync();
        try { await _writer.WriteLineAsync(HelperJson.Write(request)); }
        catch (IOException) { /* reading will report that the helper is gone */ }
        finally { _writeLock.Release(); }
    }

    private async Task<HelperMessage?> ReadAsync(CancellationToken ct)
    {
        string? line;
        try { line = await _reader.ReadLineAsync(ct); }
        catch (Exception ex) when (ex is IOException or HelperException) { return null; }
        return line is null ? null : HelperJson.Read<HelperMessage>(line);
    }

    public async ValueTask DisposeAsync()
    {
        try { await WriteAsync(new HelperRequest { Type = HelperRequestType.Exit }); } catch (Exception) { /* already closed */ }
        await _stream.DisposeAsync();
        if (_process is not null)
        {
            try { await _process.WaitForExitAsync(new CancellationTokenSource(TimeSpan.FromSeconds(5)).Token); }
            catch (Exception) { /* it exits by itself when the pipe closes */ }
            _process.Dispose();
        }
    }
}
