using System.Globalization;
using System.Text.Json;
using SpaceShift.Core.Moving;
using Microsoft.Data.Sqlite;

namespace SpaceShift.Core.Journal;

public enum OperationKind
{
    /// <summary>A folder moved to another drive with a junction left behind.</summary>
    Move,
    /// <summary>A moved folder copied back to its original place.</summary>
    BringBack,
    /// <summary>A Windows user folder (Documents, Downloads...) moved with the Known Folder API. Tag = the folder.</summary>
    MoveUserFolder,
    /// <summary>A Microsoft Store app moved with Windows' package API. Tag = the package full name.</summary>
    MoveStoreApp,
    /// <summary>Caches or leftovers removed. Tag = what was cleaned.</summary>
    Cleanup,
    /// <summary>An external drive erased and formatted anew. Can't be undone. Tag = the drive's name.</summary>
    ResetDrive,
    /// <summary>A file or folder sent to the Recycle Bin from the disk map. Tag = its name.</summary>
    Recycle,
    /// <summary>An app uninstalled with its own uninstaller, or by Windows for a Store app. Can't be undone. Tag = the app's name.</summary>
    Uninstall,
}

public enum OperationState
{
    Planned,
    Copying,
    Copied,
    Verified,
    /// <summary>Move: the original folder was renamed to its backup name.</summary>
    OriginalRenamed,
    /// <summary>Move: the link now stands at the original path.</summary>
    LinkCreated,
    /// <summary>Bring back: the link at the original path was removed.</summary>
    LinkRemoved,
    /// <summary>Bring back: the restored copy now stands at the original path.</summary>
    Swapped,
    /// <summary>User folder: Windows now points the folder at its new place.</summary>
    Redirected,
    Tested,
    Completed,
    RolledBack,
    Rejected,
    BroughtBack,
    NeedsAttention,
    /// <summary>Move: the app was uninstalled, and the moved folder and its link were removed with it.</summary>
    Removed,
}

public sealed class Operation
{
    public long Id { get; init; }
    public OperationKind Kind { get; init; }
    /// <summary>Move: the original folder. Bring back: where the data is now.</summary>
    public string Source { get; init; } = string.Empty;
    /// <summary>Move: where the data goes. Bring back: the original folder.</summary>
    public string Target { get; init; } = string.Empty;
    /// <summary>Move: backup name of the original. Bring back: temporary restore folder.</summary>
    public string? Staging { get; init; }
    public long? RelatedId { get; init; }
    /// <summary>Extra identity for some kinds: the user folder, the Store package, the cleanup item.</summary>
    public string? Tag { get; init; }
    public OperationState State { get; init; }
    public MoveOptions Options { get; init; } = new();
    public bool TargetPreexisted { get; init; }
    public long? Bytes { get; init; }
    public long? Files { get; init; }
    public string? SourceVolume { get; init; }
    public string? TargetVolume { get; init; }
    public string? Error { get; init; }
    public DateTime CreatedUtc { get; init; }
    public DateTime UpdatedUtc { get; init; }

    public bool IsFinished => State is OperationState.Completed or OperationState.RolledBack or OperationState.Rejected
        or OperationState.BroughtBack or OperationState.NeedsAttention or OperationState.Removed;
}

public sealed record OperationStep(DateTime AtUtc, OperationState State, string? Message);

/// <summary>
/// Crash-safe record of every operation and every step, in SQLite (WAL, synchronous=FULL).
/// Each state change is written before the engine moves on, so an interrupted operation
/// can be finished or rolled back on the next start.
/// </summary>
public sealed class OperationJournal : IDisposable
{
    private readonly SqliteConnection _db;
    private readonly object _lock = new();

    public string DatabasePath { get; }

    public static string DefaultPath =>
        AppDataFolder.PathOf("journal.db");

    public OperationJournal(string databasePath)
    {
        DatabasePath = System.IO.Path.GetFullPath(databasePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(DatabasePath)!);
        _db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabasePath, Pooling = false }.ToString());
        _db.Open();
        Execute("PRAGMA journal_mode=WAL;");
        Execute("PRAGMA synchronous=FULL;");
        Execute("PRAGMA busy_timeout=5000;");
        Execute("""
            CREATE TABLE IF NOT EXISTS operations (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                kind TEXT NOT NULL,
                source TEXT NOT NULL,
                target TEXT NOT NULL,
                staging TEXT,
                related_id INTEGER,
                state TEXT NOT NULL,
                options TEXT NOT NULL,
                target_preexisted INTEGER NOT NULL DEFAULT 0,
                bytes INTEGER,
                files INTEGER,
                source_volume TEXT,
                target_volume TEXT,
                error TEXT,
                created_utc TEXT NOT NULL,
                updated_utc TEXT NOT NULL
            );
            CREATE TABLE IF NOT EXISTS steps (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                operation_id INTEGER NOT NULL REFERENCES operations(id),
                at_utc TEXT NOT NULL,
                state TEXT NOT NULL,
                message TEXT
            );
            """);
        AddColumnIfMissing("operations", "tag", "TEXT");
    }

    /// <summary>Upgrades journals written by older versions.</summary>
    private void AddColumnIfMissing(string table, string column, string type)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = '{column}';";
        if ((long)cmd.ExecuteScalar()! == 0) Execute($"ALTER TABLE {table} ADD COLUMN {column} {type};");
    }

    public Operation Create(OperationKind kind, string source, string target, MoveOptions options, long? relatedId = null,
        bool targetPreexisted = false, string? tag = null)
    {
        lock (_lock)
        {
            var now = Now();
            using var tx = _db.BeginTransaction();
            using var cmd = _db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO operations (kind, source, target, related_id, state, options, target_preexisted, tag, created_utc, updated_utc)
                VALUES ($kind, $source, $target, $related, $state, $options, $pre, $tag, $now, $now);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$kind", kind.ToString());
            cmd.Parameters.AddWithValue("$source", source);
            cmd.Parameters.AddWithValue("$target", target);
            cmd.Parameters.AddWithValue("$related", (object?)relatedId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$state", OperationState.Planned.ToString());
            cmd.Parameters.AddWithValue("$options", JsonSerializer.Serialize(options));
            cmd.Parameters.AddWithValue("$pre", targetPreexisted ? 1 : 0);
            cmd.Parameters.AddWithValue("$tag", (object?)tag ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$now", now);
            var id = (long)cmd.ExecuteScalar()!;
            AddStep(tx, id, OperationState.Planned, $"{kind}: {source} → {target}");
            tx.Commit();
            return Get(id)!;
        }
    }

    public void Advance(long id, OperationState state, string? message = null, string? error = null)
    {
        lock (_lock)
        {
            using var tx = _db.BeginTransaction();
            using var cmd = _db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE operations SET state = $state, updated_utc = $now, error = COALESCE($error, error) WHERE id = $id;";
            cmd.Parameters.AddWithValue("$state", state.ToString());
            cmd.Parameters.AddWithValue("$now", Now());
            cmd.Parameters.AddWithValue("$error", (object?)error ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$id", id);
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException($"Operation {id} not found.");
            AddStep(tx, id, state, message);
            tx.Commit();
        }
    }

    public void SetDetails(long id, string? staging = null, long? bytes = null, long? files = null,
        string? sourceVolume = null, string? targetVolume = null)
    {
        lock (_lock)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                UPDATE operations SET
                    staging = COALESCE($staging, staging),
                    bytes = COALESCE($bytes, bytes),
                    files = COALESCE($files, files),
                    source_volume = COALESCE($sv, source_volume),
                    target_volume = COALESCE($tv, target_volume),
                    updated_utc = $now
                WHERE id = $id;
                """;
            cmd.Parameters.AddWithValue("$staging", (object?)staging ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$bytes", (object?)bytes ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$files", (object?)files ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$sv", (object?)sourceVolume ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$tv", (object?)targetVolume ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$now", Now());
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
    }

    public void SetTag(long id, string? tag)
    {
        lock (_lock)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "UPDATE operations SET tag = $tag, updated_utc = $now WHERE id = $id;";
            cmd.Parameters.AddWithValue("$tag", (object?)tag ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$now", Now());
            cmd.Parameters.AddWithValue("$id", id);
            cmd.ExecuteNonQuery();
        }
    }

    /// <summary>Points a completed move at a new place (a repaired link), with a step saying why.</summary>
    public void Retarget(long id, string newTarget, string? targetVolume, string message)
    {
        lock (_lock)
        {
            using var tx = _db.BeginTransaction();
            using var cmd = _db.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "UPDATE operations SET target = $target, target_volume = COALESCE($tv, target_volume), updated_utc = $now WHERE id = $id;";
            cmd.Parameters.AddWithValue("$target", newTarget);
            cmd.Parameters.AddWithValue("$tv", (object?)targetVolume ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$now", Now());
            cmd.Parameters.AddWithValue("$id", id);
            if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException($"Operation {id} not found.");
            AddStep(tx, id, Get(id, tx)!.State, message);
            tx.Commit();
        }
    }

    /// <summary>
    /// Copies an operation recorded elsewhere (the elevated helper's own journal) onto a local record:
    /// paths, state, details and every step. The local record is for showing history only.
    /// </summary>
    public void ApplyMirror(long id, Operation remote, IReadOnlyList<OperationStep> steps, string? tag)
    {
        lock (_lock)
        {
            using var tx = _db.BeginTransaction();
            using (var cmd = _db.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = """
                    UPDATE operations SET source = $source, target = $target, staging = $staging, state = $state,
                        bytes = $bytes, files = $files, source_volume = $sv, target_volume = $tv, error = $error,
                        tag = $tag, updated_utc = $now
                    WHERE id = $id;
                    """;
                cmd.Parameters.AddWithValue("$source", remote.Source);
                cmd.Parameters.AddWithValue("$target", remote.Target);
                cmd.Parameters.AddWithValue("$staging", (object?)remote.Staging ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$state", remote.State.ToString());
                cmd.Parameters.AddWithValue("$bytes", (object?)remote.Bytes ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$files", (object?)remote.Files ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$sv", (object?)remote.SourceVolume ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$tv", (object?)remote.TargetVolume ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$error", (object?)remote.Error ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$tag", (object?)tag ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$now", Now());
                cmd.Parameters.AddWithValue("$id", id);
                if (cmd.ExecuteNonQuery() != 1) throw new InvalidOperationException($"Operation {id} not found.");
            }
            using (var cmd = _db.CreateCommand())
            {
                cmd.Transaction = tx;
                cmd.CommandText = "DELETE FROM steps WHERE operation_id = $id;";
                cmd.Parameters.AddWithValue("$id", id);
                cmd.ExecuteNonQuery();
            }
            foreach (var step in steps)
            {
                using var cmd = _db.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = "INSERT INTO steps (operation_id, at_utc, state, message) VALUES ($id, $at, $state, $message);";
                cmd.Parameters.AddWithValue("$id", id);
                cmd.Parameters.AddWithValue("$at", step.AtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
                cmd.Parameters.AddWithValue("$state", step.State.ToString());
                cmd.Parameters.AddWithValue("$message", (object?)step.Message ?? DBNull.Value);
                cmd.ExecuteNonQuery();
            }
            tx.Commit();
        }
    }

    private Operation? Get(long id, SqliteTransaction tx)
    {
        using var cmd = _db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT * FROM operations WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadOperation(reader) : null;
    }

    public Operation? Get(long id)
    {
        lock (_lock)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT * FROM operations WHERE id = $id;";
            cmd.Parameters.AddWithValue("$id", id);
            using var reader = cmd.ExecuteReader();
            return reader.Read() ? ReadOperation(reader) : null;
        }
    }

    public IReadOnlyList<Operation> List(int limit = 200)
    {
        lock (_lock)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT * FROM operations ORDER BY id DESC LIMIT $limit;";
            cmd.Parameters.AddWithValue("$limit", limit);
            return ReadAll(cmd);
        }
    }

    public IReadOnlyList<Operation> Unfinished()
    {
        lock (_lock)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                SELECT * FROM operations
                WHERE state NOT IN ('Completed', 'RolledBack', 'Rejected', 'BroughtBack', 'NeedsAttention', 'Removed')
                ORDER BY id;
                """;
            return ReadAll(cmd);
        }
    }

    public IReadOnlyList<OperationStep> Steps(long id)
    {
        lock (_lock)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT at_utc, state, message FROM steps WHERE operation_id = $id ORDER BY id;";
            cmd.Parameters.AddWithValue("$id", id);
            using var reader = cmd.ExecuteReader();
            var steps = new List<OperationStep>();
            while (reader.Read())
            {
                steps.Add(new OperationStep(
                    ParseTime(reader.GetString(0)),
                    Enum.Parse<OperationState>(reader.GetString(1)),
                    reader.IsDBNull(2) ? null : reader.GetString(2)));
            }
            return steps;
        }
    }

    public void Dispose() => _db.Dispose();

    private void Execute(string sql)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    private void AddStep(SqliteTransaction tx, long id, OperationState state, string? message)
    {
        using var cmd = _db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "INSERT INTO steps (operation_id, at_utc, state, message) VALUES ($id, $at, $state, $message);";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.Parameters.AddWithValue("$at", Now());
        cmd.Parameters.AddWithValue("$state", state.ToString());
        cmd.Parameters.AddWithValue("$message", (object?)message ?? DBNull.Value);
        cmd.ExecuteNonQuery();
    }

    private static List<Operation> ReadAll(SqliteCommand cmd)
    {
        using var reader = cmd.ExecuteReader();
        var list = new List<Operation>();
        while (reader.Read()) list.Add(ReadOperation(reader));
        return list;
    }

    private static Operation ReadOperation(SqliteDataReader r)
    {
        string? Str(string column) => r[column] is string s ? s : null;
        long? Long(string column) => r[column] is long l ? l : null;

        return new Operation
        {
            Id = (long)r["id"],
            Kind = Enum.Parse<OperationKind>((string)r["kind"]),
            Source = (string)r["source"],
            Target = (string)r["target"],
            Staging = Str("staging"),
            RelatedId = Long("related_id"),
            Tag = Str("tag"),
            State = Enum.Parse<OperationState>((string)r["state"]),
            Options = JsonSerializer.Deserialize<MoveOptions>((string)r["options"]) ?? new MoveOptions(),
            TargetPreexisted = (long)r["target_preexisted"] != 0,
            Bytes = Long("bytes"),
            Files = Long("files"),
            SourceVolume = Str("source_volume"),
            TargetVolume = Str("target_volume"),
            Error = Str("error"),
            CreatedUtc = ParseTime((string)r["created_utc"]),
            UpdatedUtc = ParseTime((string)r["updated_utc"]),
        };
    }

    private static string Now() => DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);

    private static DateTime ParseTime(string s) =>
        DateTime.Parse(s, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind);
}
