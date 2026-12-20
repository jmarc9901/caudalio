using Microsoft.Data.Sqlite;

namespace Caudalio.Core;

/// <summary>
/// Historico en SQLite. Una fila por proceso y segundo, mas una fila por tick
/// con los totales. Se escribe todo en una transaccion para no castigar el disco.
/// </summary>
public sealed class TrafficDatabase : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly SqliteCommand _insertTick;
    private readonly SqliteCommand _insertUsage;
    private readonly object _gate = new();

    public TrafficDatabase(string filePath, TimeSpan? retention = null)
    {
        FilePath = Path.GetFullPath(filePath);
        Retention = retention ?? TimeSpan.FromDays(7);

        string? directory = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        var builder = new SqliteConnectionStringBuilder
        {
            DataSource = FilePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private
        };

        _connection = new SqliteConnection(builder.ToString());
        _connection.Open();

        Execute("PRAGMA journal_mode=WAL;");
        Execute("PRAGMA synchronous=NORMAL;");
        Execute("""
            CREATE TABLE IF NOT EXISTS ticks (
                ts      INTEGER PRIMARY KEY,
                nic_rx  INTEGER NOT NULL,
                nic_tx  INTEGER NOT NULL,
                etw_rx  INTEGER NOT NULL,
                etw_tx  INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS usage (
                id        INTEGER PRIMARY KEY AUTOINCREMENT,
                ts        INTEGER NOT NULL,
                pid       INTEGER NOT NULL,
                name      TEXT    NOT NULL,
                path      TEXT,
                editor    TEXT,
                signature INTEGER NOT NULL,
                down      INTEGER NOT NULL,
                up        INTEGER NOT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_usage_ts ON usage(ts);
            """);

        Purge();

        _insertTick = _connection.CreateCommand();
        _insertTick.CommandText = """
            INSERT INTO ticks (ts, nic_rx, nic_tx, etw_rx, etw_tx) VALUES ($ts, $nr, $nt, $er, $et)
            ON CONFLICT(ts) DO UPDATE SET
                nic_rx = excluded.nic_rx,
                nic_tx = excluded.nic_tx,
                etw_rx = excluded.etw_rx,
                etw_tx = excluded.etw_tx;
            """;
        _insertTick.Parameters.Add("$ts", SqliteType.Integer);
        _insertTick.Parameters.Add("$nr", SqliteType.Integer);
        _insertTick.Parameters.Add("$nt", SqliteType.Integer);
        _insertTick.Parameters.Add("$er", SqliteType.Integer);
        _insertTick.Parameters.Add("$et", SqliteType.Integer);

        _insertUsage = _connection.CreateCommand();
        _insertUsage.CommandText = """
            INSERT INTO usage (ts, pid, name, path, editor, signature, down, up)
            VALUES ($ts, $pid, $name, $path, $editor, $sig, $down, $up);
            """;
        _insertUsage.Parameters.Add("$ts", SqliteType.Integer);
        _insertUsage.Parameters.Add("$pid", SqliteType.Integer);
        _insertUsage.Parameters.Add("$name", SqliteType.Text);
        _insertUsage.Parameters.Add("$path", SqliteType.Text);
        _insertUsage.Parameters.Add("$editor", SqliteType.Text);
        _insertUsage.Parameters.Add("$sig", SqliteType.Integer);
        _insertUsage.Parameters.Add("$down", SqliteType.Integer);
        _insertUsage.Parameters.Add("$up", SqliteType.Integer);
    }

    public string FilePath { get; }
    public TimeSpan Retention { get; }

    public void Record(MonitorTick tick)
    {
        long ts = new DateTimeOffset(tick.Timestamp).ToUnixTimeMilliseconds();

        lock (_gate)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();

            _insertTick.Transaction = transaction;
            _insertTick.Parameters["$ts"].Value = ts;
            _insertTick.Parameters["$nr"].Value = tick.NicRx;
            _insertTick.Parameters["$nt"].Value = tick.NicTx;
            _insertTick.Parameters["$er"].Value = tick.EtwRx;
            _insertTick.Parameters["$et"].Value = tick.EtwTx;
            _insertTick.ExecuteNonQuery();

            _insertUsage.Transaction = transaction;
            foreach (ProcessTraffic process in tick.Processes)
            {
                _insertUsage.Parameters["$ts"].Value = ts;
                _insertUsage.Parameters["$pid"].Value = process.Pid;
                _insertUsage.Parameters["$name"].Value = process.Name;
                _insertUsage.Parameters["$path"].Value = (object?)process.ImagePath ?? DBNull.Value;
                _insertUsage.Parameters["$editor"].Value = (object?)process.Editor ?? DBNull.Value;
                _insertUsage.Parameters["$sig"].Value = (int)process.Signature;
                _insertUsage.Parameters["$down"].Value = process.Down;
                _insertUsage.Parameters["$up"].Value = process.Up;
                _insertUsage.ExecuteNonQuery();
            }

            transaction.Commit();
        }
    }

    public long CountUsageRows()
    {
        lock (_gate)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM usage;";
            return Convert.ToInt64(command.ExecuteScalar() ?? 0L);
        }
    }

    private void Purge()
    {
        long cutoff = new DateTimeOffset(DateTime.UtcNow - Retention).ToUnixTimeMilliseconds();

        lock (_gate)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "DELETE FROM usage WHERE ts < $cutoff; DELETE FROM ticks WHERE ts < $cutoff;";
            command.Parameters.AddWithValue("$cutoff", cutoff);
            command.ExecuteNonQuery();
        }
    }

    private void Execute(string sql)
    {
        lock (_gate)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = sql;
            command.ExecuteNonQuery();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _insertTick.Dispose();
            _insertUsage.Dispose();
            _connection.Dispose();
        }
    }
}
