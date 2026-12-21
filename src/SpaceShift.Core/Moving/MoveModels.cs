namespace SpaceShift.Core.Moving;

public enum VerifyMode
{
    /// <summary>Every file exists with the same size. Fast.</summary>
    Sizes,
    /// <summary>Every file has the same SHA-256 hash. Reads everything twice.</summary>
    Hashes,
}

public sealed record MoveOptions
{
    public VerifyMode Verify { get; init; } = VerifyMode.Sizes;

    /// <summary>Keep the original as "&lt;folder&gt;.fsbak-&lt;id&gt;" instead of deleting it after a successful move.</summary>
    public bool KeepBackup { get; init; }

    /// <summary>Copy permissions that were set directly on files and folders.</summary>
    public bool PreservePermissions { get; init; } = true;

    /// <summary>Allow the target on the same drive as the source. Frees no space; for testing.</summary>
    public bool AllowSameVolume { get; init; }

    /// <summary>Skip the Restart Manager check for open files.</summary>
    public bool SkipOpenFileCheck { get; init; }
}

public enum CheckSeverity { Error, Warning }

public sealed record CheckResult(string Name, bool Passed, string Detail, CheckSeverity Severity = CheckSeverity.Error);

public sealed record PreflightResult(IReadOnlyList<CheckResult> Checks, long SourceBytes, long SourceFiles)
{
    public bool Passed => Checks.All(c => c.Passed || c.Severity == CheckSeverity.Warning);

    public IEnumerable<CheckResult> Failures => Checks.Where(c => !c.Passed && c.Severity == CheckSeverity.Error);
}

public sealed record MoveProgress(string Stage, long BytesDone, long BytesTotal);

public sealed record MoveResult(long OperationId, Journal.OperationState State, string Message, PreflightResult? Preflight = null)
{
    public bool Succeeded => State == Journal.OperationState.Completed;
}

/// <summary>Test hook: lets tests fail or "crash" the engine at named points.</summary>
public interface IFaultInjector
{
    void Hit(string point);
}

/// <summary>Thrown by a test fault injector to simulate the process dying: the engine does not roll back.</summary>
public sealed class SimulatedCrashException(string point) : Exception("Simulated crash at " + point);

/// <summary>A step of a move failed in a way the engine detected (as opposed to an I/O error).</summary>
public sealed class MoveFailedException(string message) : Exception(message);
