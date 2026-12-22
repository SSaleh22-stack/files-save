using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using SpaceShift.Core.ExternalDrives;
using SpaceShift.Core.Journal;
using SpaceShift.Core.Moving;

namespace SpaceShift.Core.Elevation;

/// <summary>
/// Tags that tie the app's journal to the elevated helper's own journal.
/// The app keeps a copy of each elevated operation for history ("elevated:&lt;helper id&gt;");
/// the helper's record carries the app's id ("mirror:&lt;app id&gt;"). Only the helper's record is trusted.
/// </summary>
public static class ElevatedTag
{
    public const string Prefix = "elevated:";
    public const string Pending = "elevated:pending";
    private const string MirrorPrefix = "mirror:";

    public static string For(long helperOperationId) => Prefix + helperOperationId;
    public static bool IsMirror(string? tag) => tag is not null && tag.StartsWith(Prefix, StringComparison.Ordinal);
    public static long? HelperId(string? tag) =>
        IsMirror(tag) && long.TryParse(tag![Prefix.Length..], out var id) ? id : null;

    public static string Mirror(long appOperationId) => MirrorPrefix + appOperationId;
    public static long? AppId(string? tag) =>
        tag is not null && tag.StartsWith(MirrorPrefix, StringComparison.Ordinal) && long.TryParse(tag[MirrorPrefix.Length..], out var id) ? id : null;
}

public enum HelperRequestType { Move, BringBack, Repair, Recover, Status, ResetDrive, Cancel, Exit }

public sealed class HelperRequest
{
    public int Id { get; set; }
    public HelperRequestType Type { get; set; }
    public string? Source { get; set; }
    public string? Target { get; set; }
    /// <summary>An operation id in the helper's journal.</summary>
    public long? OperationId { get; set; }
    /// <summary>The app's own record of this operation.</summary>
    public long? AppOperationId { get; set; }
    public MoveOptions? Options { get; set; }
    /// <summary>ResetDrive: <see cref="ExternalDrive.Identity"/> of the drive the person confirmed. Source = its letter.</summary>
    public string? DriveIdentity { get; set; }
    public DriveResetOptions? ResetOptions { get; set; }
}

public enum HelperMessageType { Hello, Progress, Result, Recovered, Status, DriveReset, Error }

public sealed class HelperMessage
{
    public int Id { get; set; }
    public HelperMessageType Type { get; set; }
    public string? Token { get; set; }
    public string? Version { get; set; }
    public MoveProgress? Progress { get; set; }
    public int? Percent { get; set; }
    public DriveResetResult? DriveReset { get; set; }
    public MoveResult? Result { get; set; }
    public Operation? Operation { get; set; }
    public List<OperationStep>? Steps { get; set; }
    public List<RecoveredOperation>? Recovered { get; set; }
    public string? Error { get; set; }
}

/// <summary>An operation the helper finished or rolled back after an interruption, with its full record.</summary>
public sealed record RecoveredOperation(RecoveryItem Item, long? AppOperationId, Operation Operation, List<OperationStep> Steps);

/// <summary>What the helper reports when an operation ends: the result, and its record in the helper's journal.</summary>
public sealed record HelperOutcome(MoveResult Result, Operation? Operation, IReadOnlyList<OperationStep> Steps);

public sealed class HelperException(string message) : Exception(message);

/// <summary>The person said no to the administrator prompt.</summary>
public sealed class HelperDeclinedException() : Exception("Administrator permission was not given.");

/// <summary>
/// What the helper allows. The defaults are what the installed helper uses; tests narrow them to temporary folders.
/// </summary>
public sealed class HelperPolicy
{
    /// <summary>Only folders under Program Files, Program Files (x86) and ProgramData need the helper.</summary>
    public Func<string, bool> IsAllowedSource { get; init; } = FileSystem.ProtectedContainer.IsSystemLocation;

    /// <summary>The administrators-only folder that moved program folders go into, per target drive.</summary>
    public Func<string, string> ContainerFor { get; init; } = FileSystem.ProtectedContainer.PathFor;

    /// <summary>Create the container or check it is administrators-only (needs administrator rights).</summary>
    public bool SecureContainer { get; init; } = true;

    public bool AllowSameVolume { get; init; }

    /// <summary>
    /// Only move a folder whose whole tree, and the folder holding it, only administrators can change: otherwise
    /// someone could swap things inside it while the helper works there with administrator rights.
    /// </summary>
    public bool RequireAdminOnlySource { get; init; } = true;

    /// <summary>Erases an external drive after checking it again. Tests replace it so no drive is ever touched.</summary>
    public Func<string, string, DriveResetOptions, IProgress<int>, CancellationToken, Task<DriveResetResult>> ResetDrive { get; init; } =
        (root, identity, options, percent, ct) => DriveReset.RunAsync(root, identity, options, percent, ct);

    public static HelperPolicy Installed { get; } = new();
}

/// <summary>Reads one line at a time and refuses lines longer than a limit, so a peer can't exhaust memory.</summary>
internal sealed class BoundedLineReader(Stream stream, int maxBytes)
{
    private readonly byte[] _buffer = new byte[8192];
    private int _start, _end;

    public async Task<string?> ReadLineAsync(CancellationToken ct)
    {
        var line = new MemoryStream();
        while (true)
        {
            for (int i = _start; i < _end; i++)
            {
                if (_buffer[i] != (byte)'\n') continue;
                line.Write(_buffer, _start, i - _start);
                _start = i + 1;
                if (line.Length > maxBytes) throw new HelperException("Message too long");
                return Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length);
            }
            line.Write(_buffer, _start, _end - _start);
            _start = _end = 0;
            if (line.Length > maxBytes) throw new HelperException("Message too long");
            int read = await stream.ReadAsync(_buffer, ct);
            if (read == 0) return line.Length == 0 ? null : Encoding.UTF8.GetString(line.GetBuffer(), 0, (int)line.Length);
            _end = read;
        }
    }
}

/// <summary>One JSON message per line, UTF-8.</summary>
internal static class HelperJson
{
    public const int MaxLineLength = 1_000_000;

    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Options);

    public static T? Read<T>(string line) where T : class
    {
        if (line.Length > MaxLineLength) throw new HelperException("Message too long");
        return JsonSerializer.Deserialize<T>(line, Options);
    }
}
