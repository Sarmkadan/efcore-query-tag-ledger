using System.Collections.Concurrent;
using Microsoft.Data.Sqlite;

namespace EfCoreQueryTagLedger;

/// <summary>
/// SQLite-backed store of query shapes per build.
/// </summary>
public sealed class QueryLedger
{
    private static readonly ConcurrentDictionary<string, QueryLedger> _shared = new(StringComparer.Ordinal);

    private readonly string _connectionString;
    private readonly Lock _writeLock = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="QueryLedger"/> class and creates the schema if needed.
    /// </summary>
    public QueryLedger(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        FilePath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = FilePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = false,
        }.ToString();
        EnsureSchema();
    }

    /// <summary>Gets the absolute path of the ledger file.</summary>
    public string FilePath { get; }

    /// <summary>
    /// Returns a process-wide instance for the given path so that many DbContext instances share one store.
    /// </summary>
    public static QueryLedger Shared(string path) =>
        _shared.GetOrAdd(Path.GetFullPath(path), static p => new QueryLedger(p));

    /// <summary>
    /// Records one execution of a query shape.
    /// </summary>
    public void Record(string build, CallSite? site, string fingerprint, string normalizedSql)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(build);
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);
        ArgumentNullException.ThrowIfNull(normalizedSql);

        var siteKey = site?.Key ?? "sql:" + fingerprint;
        var location = site?.Location ?? string.Empty;

        lock (_writeLock)
        {
            using var connection = Open();
            using var tx = connection.BeginTransaction();
            Execute(connection, tx, "INSERT OR IGNORE INTO builds(label, created_utc) VALUES ($b, $t);",
                ("$b", build), ("$t", DateTime.UtcNow.ToString("O", System.Globalization.CultureInfo.InvariantCulture)));
            Execute(connection, tx, "INSERT OR IGNORE INTO shapes(fingerprint, normalized_sql, first_seen_build) VALUES ($f, $s, $b);",
                ("$f", fingerprint), ("$s", normalizedSql), ("$b", build));
            Execute(connection, tx, """
                INSERT INTO observations(build, site_key, fingerprint, location, hit_count)
                VALUES ($b, $k, $f, $l, 1)
                ON CONFLICT(build, site_key, fingerprint)
                DO UPDATE SET hit_count = hit_count + 1, location = excluded.location;
                """,
                ("$b", build), ("$k", siteKey), ("$f", fingerprint), ("$l", location));
            tx.Commit();
        }
    }

    /// <summary>
    /// Returns all shapes recorded for a build, ordered by call site and fingerprint.
    /// </summary>
    public IReadOnlyList<LedgerEntry> GetEntries(string build)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(build);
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
    /// </summary>
    public IReadOnlyList<string> GetBuilds()
    {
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
    /// First-seen information of shapes is kept.
    /// </summary>
    public void ResetBuild(string build)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(build);
        lock (_writeLock)
        {
            using var connection = Open();
            using var tx = connection.BeginTransaction();
            Execute(connection, tx, "DELETE FROM observations WHERE build = $b;", ("$b", build));
            Execute(connection, tx, "DELETE FROM builds WHERE label = $b;", ("$b", build));
            tx.Commit();
        }
    }

    private SqliteConnection Open()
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
        lock (_writeLock)
        {
            using var connection = Open();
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
        }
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
}
