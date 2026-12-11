using System.Collections.Concurrent;
using System.Globalization;
using System.Threading.Channels;
using Microsoft.Data.Sqlite;

namespace EfCoreQueryTagLedger;

/// <summary>
/// SQLite-backed store of query shapes per build.
/// </summary>
/// <remarks>
/// <see cref="Record"/> only enqueues work. A single background writer drains the queue and commits
/// batches in one transaction per batch, so the file is opened once per batch rather than once per command.
/// Reads and <see cref="ResetBuild"/> flush the queue first, so they always observe every prior <see cref="Record"/>.
/// Several instances (or processes) may share one file; SQLite serializes their writes via the busy timeout.
/// </remarks>
public sealed class QueryLedger : IDisposable, IAsyncDisposable
{
    private const int QueueCapacity = 10_000;
    private const int BatchLimit = 1_000;

    private static readonly ConcurrentDictionary<string, QueryLedger> _shared = new(StringComparer.Ordinal);

    private readonly string _connectionString;
    private readonly bool _readOnly;
    private readonly Channel<WriteCommand> _queue;
    private readonly Task _writer;
    private readonly EventHandler _onProcessExit;
    private readonly Lock _schemaLock = new();
    private volatile bool _schemaReady;
    private Exception? _writeFault;
    private int _disposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="QueryLedger"/> class and creates the schema if needed.
    /// </summary>
    /// <remarks>
    /// Switches the file to WAL journal mode, which persists in the file for later connections.
    /// Pending records are flushed on process exit; call <see cref="Dispose()"/> to flush deterministically.
    /// </remarks>
    public QueryLedger(string path)
        : this(path, readOnly: false)
    {
    }

    private QueryLedger(string path, bool readOnly)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        FilePath = Path.GetFullPath(path);
        _readOnly = readOnly;
        if (!readOnly)
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = FilePath,
            Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();
        if (readOnly)
        {
            VerifySchema();
        }
        else
        {
            EnsureSchema();
        }

        _queue = Channel.CreateBounded<WriteCommand>(new BoundedChannelOptions(QueueCapacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = true,
        });
        _writer = Task.Run(RunWriterAsync);
        _onProcessExit = (_, _) => FlushOnExit();
        AppDomain.CurrentDomain.ProcessExit += _onProcessExit;
    }

    /// <summary>Gets the absolute path of the ledger file.</summary>
    public string FilePath { get; }

    /// <summary>
    /// Returns a process-wide instance for the given path so that many DbContext instances share one store.
    /// </summary>
    public static QueryLedger Shared(string path) =>
        _shared.GetOrAdd(Path.GetFullPath(path), static p => new QueryLedger(p));

    /// <summary>
    /// Opens an existing ledger file for reading only. The file is never created, its directories are not created,
    /// and its contents, schema and journal mode are not modified.
    /// </summary>
    /// <exception cref="InvalidDataException">
    /// The file is not a SQLite database, or it lacks the <c>builds</c>, <c>shapes</c> or <c>observations</c> table
    /// (an empty file counts as lacking them).
    /// </exception>
    /// <exception cref="Microsoft.Data.Sqlite.SqliteException">The file cannot be opened, for example because it does not exist.</exception>
    public static QueryLedger OpenReadOnly(string path) => new(path, readOnly: true);

    /// <summary>
    /// Queues one execution of a query shape. Returns before the row is written; blocks only while the queue is full.
    /// </summary>
    /// <exception cref="ObjectDisposedException">The ledger has been disposed.</exception>
    /// <exception cref="InvalidOperationException">The ledger was opened with <see cref="OpenReadOnly"/>.</exception>
    public void Record(string build, CallSite? site, string fingerprint, string normalizedSql)
    {
        ThrowIfReadOnly();
        ArgumentException.ThrowIfNullOrWhiteSpace(build);
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);
        ArgumentNullException.ThrowIfNull(normalizedSql);

        var siteKey = site?.Key ?? "sql:" + fingerprint;
        var location = site?.Location ?? string.Empty;
        var created = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        Enqueue(new HitCommand(build, siteKey, fingerprint, location, normalizedSql, created));
    }

    /// <summary>
    /// Blocks until every <see cref="Record"/> and <see cref="ResetBuild"/> issued before this call is committed.
    /// </summary>
    /// <exception cref="InvalidOperationException">
    /// A background batch failed to commit since the last flush; the affected records were dropped.
    /// The underlying exception is the inner exception. The error is reported once and then cleared.
    /// A read-only ledger has nothing queued, so this returns immediately.
    /// </exception>
    public void Flush()
    {
        if (!_readOnly && Volatile.Read(ref _disposed) == 0)
        {
            var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Enqueue(new FlushCommand(completion));
            completion.Task.GetAwaiter().GetResult();
        }

        ThrowPendingFault();
    }

    /// <summary>
    /// Returns all shapes recorded for a build, ordered by call site and fingerprint.
    /// Pending records are flushed first.
    /// </summary>
    public IReadOnlyList<LedgerEntry> GetEntries(string build)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(build);
        Flush();
        using var connection = Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT o.build, o.site_key, o.location, o.fingerprint, s.normalized_sql, o.hit_count, s.first_seen_build
            FROM observations o JOIN shapes s ON s.fingerprint = o.fingerprint
            WHERE o.build = $b
            ORDER BY o.site_key, o.fingerprint;
            """;
        cmd.Parameters.AddWithValue("$b", build);
        var result = new List<LedgerEntry>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            result.Add(new LedgerEntry(
                reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                reader.GetString(4), reader.GetInt64(5), reader.GetString(6)));
        }

        return result;
    }

    /// <summary>
    /// Returns the build labels in the order they were first recorded.
    /// Pending records are flushed first.
    /// </summary>
    public IReadOnlyList<string> GetBuilds()
    {
        Flush();
        using var connection = Open();
        using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT label FROM builds ORDER BY rowid;";
        var result = new List<string>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            result.Add(reader.GetString(0));
        }

        return result;
    }

    /// <summary>
    /// Returns whether the ledger has any observations for the build.
    /// </summary>
    public bool HasBuild(string build) => GetBuilds().Contains(build, StringComparer.Ordinal);

    /// <summary>
    /// Deletes all observations of a build so a re-run of the test suite starts from zero hit counts.
    /// First-seen information of shapes is kept. Returns after the deletion is committed.
    /// </summary>
    /// <exception cref="InvalidOperationException">The ledger was opened with <see cref="OpenReadOnly"/>.</exception>
    public void ResetBuild(string build)
    {
        ThrowIfReadOnly();
        ArgumentException.ThrowIfNullOrWhiteSpace(build);
        Enqueue(new ResetCommand(build));
        Flush();
    }

    /// <summary>
    /// Flushes pending records, then stops the background writer. Later calls to <see cref="Record"/> throw.
    /// </summary>
    public void Dispose()
    {
        if (!BeginDispose())
        {
            return;
        }

        _writer.GetAwaiter().GetResult();
    }

    /// <summary>
    /// Asynchronously flushes pending records, then stops the background writer. Later calls to <see cref="Record"/> throw.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        if (!BeginDispose())
        {
            return;
        }

        await _writer.ConfigureAwait(false);
    }

    private bool BeginDispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return false;
        }

        AppDomain.CurrentDomain.ProcessExit -= _onProcessExit;
        _queue.Writer.TryComplete();
        return true;
    }

    private void FlushOnExit()
    {
        try
        {
            Flush();
        }
        catch (InvalidOperationException)
        {
            // Nothing can report a write failure once the process is exiting.
        }
    }

    private void ThrowIfReadOnly()
    {
        if (_readOnly)
        {
            throw new InvalidOperationException("The ledger was opened read-only.");
        }
    }

    private void Enqueue(WriteCommand command)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        try
        {
            _queue.Writer.WriteAsync(command).AsTask().GetAwaiter().GetResult();
        }
        catch (ChannelClosedException)
        {
            throw new ObjectDisposedException(nameof(QueryLedger));
        }
    }

    private void ThrowPendingFault()
    {
        var fault = Interlocked.Exchange(ref _writeFault, null);
        if (fault is not null)
        {
            throw new InvalidOperationException("Query ledger write failed; some records were not stored.", fault);
        }
    }

    private async Task RunWriterAsync()
    {
        var batch = new List<WriteCommand>(BatchLimit);
        while (await _queue.Reader.WaitToReadAsync().ConfigureAwait(false))
        {
            batch.Clear();
            while (batch.Count < BatchLimit && _queue.Reader.TryRead(out var command))
            {
                batch.Add(command);
            }

            try
            {
                WriteBatchWithRecovery(batch);
            }
            catch (Exception ex)
            {
                Interlocked.CompareExchange(ref _writeFault, ex, null);
            }
            finally
            {
                foreach (var flush in batch.OfType<FlushCommand>())
                {
                    flush.Completion.TrySetResult();
                }
            }
        }
    }

    private void WriteBatchWithRecovery(List<WriteCommand> batch)
    {
        // A connection per batch: a cached WAL connection would keep reading and writing a file that was deleted or replaced.
        try
        {
            using var connection = Open();
            WriteBatch(connection, batch);
        }
        catch (SqliteException ex) when (IsMissingTable(ex))
        {
            // The file was replaced by one without tables. Recreate the schema and retry once.
            _schemaReady = false;
            using var connection = Open();
            WriteBatch(connection, batch);
        }
    }

    private static void WriteBatch(SqliteConnection connection, List<WriteCommand> batch)
    {
        using var tx = connection.BeginTransaction();
        using var insertBuild = Prepare(connection, tx, "INSERT OR IGNORE INTO builds(label, created_utc) VALUES ($b, $t);", "$b", "$t");
        using var insertShape = Prepare(connection, tx, "INSERT OR IGNORE INTO shapes(fingerprint, normalized_sql, first_seen_build) VALUES ($f, $s, $b);", "$f", "$s", "$b");
        using var upsertObservation = Prepare(connection, tx, """
            INSERT INTO observations(build, site_key, fingerprint, location, hit_count)
            VALUES ($b, $k, $f, $l, $n)
            ON CONFLICT(build, site_key, fingerprint)
            DO UPDATE SET hit_count = hit_count + excluded.hit_count, location = excluded.location;
            """, "$b", "$k", "$f", "$l", "$n");

        // Hits are summed per observation key and written once per batch, after any reset that follows them.
        var pending = new Dictionary<(string Build, string SiteKey, string Fingerprint), (string Location, long Count)>();
        foreach (var command in batch)
        {
            switch (command)
            {
                case HitCommand hit:
                    insertBuild.Parameters["$b"].Value = hit.Build;
                    insertBuild.Parameters["$t"].Value = hit.CreatedUtc;
                    insertBuild.ExecuteNonQuery();

                    insertShape.Parameters["$f"].Value = hit.Fingerprint;
                    insertShape.Parameters["$s"].Value = hit.NormalizedSql;
                    insertShape.Parameters["$b"].Value = hit.Build;
                    insertShape.ExecuteNonQuery();

                    var key = (hit.Build, hit.SiteKey, hit.Fingerprint);
                    pending.TryGetValue(key, out var total);
                    pending[key] = (hit.Location, total.Count + 1);
                    break;

                case ResetCommand reset:
                    WriteObservations(upsertObservation, pending);
                    pending.Clear();
                    Execute(connection, tx, "DELETE FROM observations WHERE build = $b;", ("$b", reset.Build));
                    Execute(connection, tx, "DELETE FROM builds WHERE label = $b;", ("$b", reset.Build));
                    break;
            }
        }

        WriteObservations(upsertObservation, pending);
        tx.Commit();
    }

    private static void WriteObservations(SqliteCommand upsert, Dictionary<(string Build, string SiteKey, string Fingerprint), (string Location, long Count)> pending)
    {
        foreach (var (key, value) in pending)
        {
            upsert.Parameters["$b"].Value = key.Build;
            upsert.Parameters["$k"].Value = key.SiteKey;
            upsert.Parameters["$f"].Value = key.Fingerprint;
            upsert.Parameters["$l"].Value = value.Location;
            upsert.Parameters["$n"].Value = value.Count;
            upsert.ExecuteNonQuery();
        }
    }

    private SqliteConnection Open()
    {
        if (!_readOnly)
        {
            var file = new FileInfo(FilePath);
            if (!file.Exists || file.Length == 0)
            {
                // A missing or zero-byte file has no tables; WAL mode can also leave the main file empty until a checkpoint.
                _schemaReady = false;
            }

            if (!_schemaReady)
            {
                EnsureSchema();
            }
        }

        return OpenRaw();
    }

    private SqliteConnection OpenRaw()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA busy_timeout = 5000;";
        pragma.ExecuteNonQuery();
        return connection;
    }

    private void EnsureSchema()
    {
        lock (_schemaLock)
        {
            using var connection = OpenRaw();
            using (var journal = connection.CreateCommand())
            {
                // journal_mode cannot be changed inside a transaction; WAL lets readers proceed while a writer commits.
                journal.CommandText = "PRAGMA journal_mode = WAL;";
                journal.ExecuteScalar();
            }

            using var tx = connection.BeginTransaction();
            Execute(connection, tx, """
                CREATE TABLE IF NOT EXISTS builds(
                    label TEXT PRIMARY KEY,
                    created_utc TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS shapes(
                    fingerprint TEXT PRIMARY KEY,
                    normalized_sql TEXT NOT NULL,
                    first_seen_build TEXT NOT NULL);
                CREATE TABLE IF NOT EXISTS observations(
                    build TEXT NOT NULL,
                    site_key TEXT NOT NULL,
                    fingerprint TEXT NOT NULL,
                    location TEXT NOT NULL,
                    hit_count INTEGER NOT NULL,
                    PRIMARY KEY(build, site_key, fingerprint));
                """);
            tx.Commit();
            _schemaReady = true;
        }
    }

    private static bool IsMissingTable(SqliteException ex) =>
        ex.SqliteErrorCode == 1 && ex.Message.Contains("no such table", StringComparison.Ordinal);

    private void VerifySchema()
    {
        const int SqliteNotADatabase = 26;
        try
        {
            using var connection = Open();
            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name IN ('builds','shapes','observations');";
            var found = new HashSet<string>(StringComparer.Ordinal);
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                found.Add(reader.GetString(0));
            }

            if (!found.SetEquals(["builds", "shapes", "observations"]))
            {
                throw new InvalidDataException($"'{FilePath}' is not a query ledger database.");
            }
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == SqliteNotADatabase)
        {
            throw new InvalidDataException($"'{FilePath}' is not a query ledger database.", ex);
        }
    }

    private static SqliteCommand Prepare(SqliteConnection connection, SqliteTransaction tx, string sql, params string[] parameterNames)
    {
        var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var name in parameterNames)
        {
            cmd.Parameters.Add(new SqliteParameter(name, SqliteType.Text));
        }

        return cmd;
    }

    private static void Execute(SqliteConnection connection, SqliteTransaction tx, string sql, params (string Name, object Value)[] parameters)
    {
        using var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value);
        }

        cmd.ExecuteNonQuery();
    }

    private abstract record WriteCommand;

    private sealed record HitCommand(string Build, string SiteKey, string Fingerprint, string Location, string NormalizedSql, string CreatedUtc) : WriteCommand;

    private sealed record ResetCommand(string Build) : WriteCommand;

    private sealed record FlushCommand(TaskCompletionSource Completion) : WriteCommand;
}
