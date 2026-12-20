using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;

namespace Caudalio.Core;

/// <summary>
/// Acceso de lectura al historico y almacenamiento de datos auxiliares:
/// dispositivos de la red, resultados del test de velocidad y reglas de limite.
/// Abre su propia conexion (WAL permite leer mientras el motor escribe).
/// </summary>
public sealed class DataStore : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly object _gate = new();

    public DataStore(string filePath)
    {
        FilePath = Path.GetFullPath(filePath);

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
        Execute("PRAGMA busy_timeout=5000;");
        Execute("""
            CREATE TABLE IF NOT EXISTS devices (
                mac        TEXT PRIMARY KEY,
                ip         TEXT NOT NULL,
                vendor     TEXT,
                hostname   TEXT,
                kind       TEXT,
                first_seen INTEGER NOT NULL,
                last_seen  INTEGER NOT NULL,
                online     INTEGER NOT NULL
            );
            CREATE TABLE IF NOT EXISTS speedtests (
                ts      INTEGER PRIMARY KEY,
                latency REAL NOT NULL,
                jitter  REAL NOT NULL,
                down    REAL NOT NULL,
                up      REAL NOT NULL,
                server  TEXT
            );
            CREATE TABLE IF NOT EXISTS limits (
                name     TEXT PRIMARY KEY,
                app_path TEXT NOT NULL,
                app_name TEXT NOT NULL,
                bits     INTEGER NOT NULL,
                created  INTEGER NOT NULL,
                active   INTEGER NOT NULL
            );
            """);
    }

    public string FilePath { get; }

    // ------------------------------------------------------------- historico

    public (long Down, long Up, long Ticks) GetTotals(DateTime from, DateTime to)
    {
        lock (_gate)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                SELECT COALESCE(SUM(nic_rx), 0), COALESCE(SUM(nic_tx), 0), COUNT(*)
                FROM ticks WHERE ts BETWEEN $from AND $to;
                """;
            command.Parameters.AddWithValue("$from", ToUnixMs(from));
            command.Parameters.AddWithValue("$to", ToUnixMs(to));

            using SqliteDataReader reader = command.ExecuteReader();
            if (!reader.Read())
                return (0, 0, 0);

            return (reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2));
        }
    }

    public IReadOnlyList<ProcessAggregate> GetTopProcesses(DateTime from, DateTime to, int limit)
    {
        lock (_gate)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                SELECT name, editor, signature, SUM(down) AS d, SUM(up) AS u, COUNT(*) AS n
                FROM usage
                WHERE ts BETWEEN $from AND $to
                GROUP BY name
                ORDER BY (SUM(down) + SUM(up)) DESC
                LIMIT $limit;
                """;
            command.Parameters.AddWithValue("$from", ToUnixMs(from));
            command.Parameters.AddWithValue("$to", ToUnixMs(to));
            command.Parameters.AddWithValue("$limit", limit);

            var results = new List<ProcessAggregate>();
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                results.Add(new ProcessAggregate(
                    reader.GetString(0),
                    reader.IsDBNull(1) ? null : reader.GetString(1),
                    (SignatureState)reader.GetInt32(2),
                    reader.GetInt64(3),
                    reader.GetInt64(4),
                    reader.GetInt64(5)));
            }

            return results;
        }
    }

    /// <summary>Serie temporal agregada en el numero de intervalos indicado.</summary>
    public IReadOnlyList<TimelinePoint> GetTimeline(DateTime from, DateTime to, int buckets)
    {
        long fromMs = ToUnixMs(from);
        long toMs = ToUnixMs(to);
        long span = Math.Max(60_000, toMs - fromMs);
        long bucketMs = Math.Max(60_000, span / Math.Max(1, buckets));

        lock (_gate)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                SELECT (ts / $bucket) * $bucket AS b, AVG(nic_rx), AVG(nic_tx)
                FROM ticks
                WHERE ts BETWEEN $from AND $to
                GROUP BY b
                ORDER BY b;
                """;
            command.Parameters.AddWithValue("$bucket", bucketMs);
            command.Parameters.AddWithValue("$from", fromMs);
            command.Parameters.AddWithValue("$to", toMs);

            var points = new List<TimelinePoint>();
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                points.Add(new TimelinePoint(
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(0)).LocalDateTime,
                    reader.GetDouble(1),
                    reader.GetDouble(2)));
            }

            return points;
        }
    }

    /// <summary>Exporta el detalle a CSV (separador ';' para Excel en espanol).</summary>
    public int ExportCsv(DateTime from, DateTime to, string path)
    {
        lock (_gate)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                SELECT ts, name, editor, down, up
                FROM usage
                WHERE ts BETWEEN $from AND $to
                ORDER BY ts;
                """;
            command.Parameters.AddWithValue("$from", ToUnixMs(from));
            command.Parameters.AddWithValue("$to", ToUnixMs(to));

            using var writer = new StreamWriter(path, false, new UTF8Encoding(true));
            writer.WriteLine("fecha;proceso;editor;descarga_bps;subida_bps");

            int rows = 0;
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                DateTime stamp = DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(0)).LocalDateTime;
                writer.Write(stamp.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
                writer.Write(';');
                writer.Write(EscapeCsv(reader.GetString(1)));
                writer.Write(';');
                writer.Write(EscapeCsv(reader.IsDBNull(2) ? "" : reader.GetString(2)));
                writer.Write(';');
                writer.Write(reader.GetInt64(3).ToString(CultureInfo.InvariantCulture));
                writer.Write(';');
                writer.WriteLine(reader.GetInt64(4).ToString(CultureInfo.InvariantCulture));
                rows++;
            }

            return rows;
        }
    }

    private static readonly char[] CsvSpecialChars = { ';', '"', '\r', '\n' };

    /// <summary>
    /// Escapa un campo CSV y neutraliza prefijos de formula para que Excel no
    /// interprete como calculo un nombre de proceso o editor manipulado.
    /// </summary>
    internal static string EscapeCsv(string? value)
    {
        string text = value ?? "";
        if (text.Length > 0 && text[0] is '=' or '+' or '-' or '@' or '\t' or '\r')
            text = "'" + text;

        return text.IndexOfAny(CsvSpecialChars) >= 0
            ? "\"" + text.Replace("\"", "\"\"") + "\""
            : text;
    }

    // ----------------------------------------------------------- dispositivos

    public void UpsertDevices(IReadOnlyList<LanDevice> devices)
    {
        lock (_gate)
        {
            using SqliteTransaction transaction = _connection.BeginTransaction();

            using (SqliteCommand offline = _connection.CreateCommand())
            {
                offline.Transaction = transaction;
                offline.CommandText = "UPDATE devices SET online = 0;";
                offline.ExecuteNonQuery();
            }

            using SqliteCommand upsert = _connection.CreateCommand();
            upsert.Transaction = transaction;
            upsert.CommandText = """
                INSERT INTO devices (mac, ip, vendor, hostname, kind, first_seen, last_seen, online)
                VALUES ($mac, $ip, $vendor, $hostname, $kind, $first, $last, 1)
                ON CONFLICT(mac) DO UPDATE SET
                    ip       = excluded.ip,
                    vendor   = COALESCE(excluded.vendor, devices.vendor),
                    hostname = COALESCE(excluded.hostname, devices.hostname),
                    kind     = COALESCE(excluded.kind, devices.kind),
                    last_seen = excluded.last_seen,
                    online   = 1;
                """;
            upsert.Parameters.Add("$mac", SqliteType.Text);
            upsert.Parameters.Add("$ip", SqliteType.Text);
            upsert.Parameters.Add("$vendor", SqliteType.Text);
            upsert.Parameters.Add("$hostname", SqliteType.Text);
            upsert.Parameters.Add("$kind", SqliteType.Text);
            upsert.Parameters.Add("$first", SqliteType.Integer);
            upsert.Parameters.Add("$last", SqliteType.Integer);

            long now = ToUnixMs(DateTime.Now);
            foreach (LanDevice device in devices)
            {
                upsert.Parameters["$mac"].Value = device.Mac;
                upsert.Parameters["$ip"].Value = device.Ip;
                upsert.Parameters["$vendor"].Value = (object?)device.Vendor ?? DBNull.Value;
                upsert.Parameters["$hostname"].Value = (object?)device.Hostname ?? DBNull.Value;
                upsert.Parameters["$kind"].Value = (object?)device.Kind ?? DBNull.Value;
                upsert.Parameters["$first"].Value = ToUnixMs(device.FirstSeen == default ? DateTime.Now : device.FirstSeen);
                upsert.Parameters["$last"].Value = now;
                upsert.ExecuteNonQuery();
            }

            transaction.Commit();
        }
    }

    public IReadOnlyList<LanDevice> GetDevices()
    {
        lock (_gate)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                SELECT mac, ip, vendor, hostname, kind, first_seen, last_seen, online
                FROM devices
                ORDER BY online DESC, ip;
                """;

            var devices = new List<LanDevice>();
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                devices.Add(new LanDevice(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.IsDBNull(4) ? "Dispositivo" : reader.GetString(4),
                    reader.GetInt64(7) != 0,
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(5)).LocalDateTime,
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(6)).LocalDateTime));
            }

            return devices;
        }
    }

    // -------------------------------------------------------------- velocidad

    public void SaveSpeedTest(SpeedTestResult result)
    {
        lock (_gate)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                INSERT OR REPLACE INTO speedtests (ts, latency, jitter, down, up, server)
                VALUES ($ts, $latency, $jitter, $down, $up, $server);
                """;
            command.Parameters.AddWithValue("$ts", ToUnixMs(result.Timestamp));
            command.Parameters.AddWithValue("$latency", result.LatencyMs);
            command.Parameters.AddWithValue("$jitter", result.JitterMs);
            command.Parameters.AddWithValue("$down", result.DownBps);
            command.Parameters.AddWithValue("$up", result.UpBps);
            command.Parameters.AddWithValue("$server", result.Server);
            command.ExecuteNonQuery();
        }
    }

    public IReadOnlyList<SpeedTestResult> GetSpeedTests(int limit)
    {
        lock (_gate)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                SELECT ts, latency, jitter, down, up, server
                FROM speedtests
                ORDER BY ts DESC
                LIMIT $limit;
                """;
            command.Parameters.AddWithValue("$limit", limit);

            var results = new List<SpeedTestResult>();
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                results.Add(new SpeedTestResult(
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(0)).LocalDateTime,
                    reader.GetDouble(1),
                    reader.GetDouble(2),
                    reader.GetDouble(3),
                    reader.GetDouble(4),
                    reader.IsDBNull(5) ? "" : reader.GetString(5)));
            }

            return results;
        }
    }

    // ----------------------------------------------------------------- limites

    public IReadOnlyList<LimitRule> GetLimits()
    {
        lock (_gate)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                SELECT name, app_path, app_name, bits, created, active
                FROM limits ORDER BY app_name;
                """;

            var rules = new List<LimitRule>();
            using SqliteDataReader reader = command.ExecuteReader();
            while (reader.Read())
            {
                rules.Add(new LimitRule(
                    reader.GetString(0),
                    reader.GetString(1),
                    reader.GetString(2),
                    reader.GetInt64(3),
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(4)).LocalDateTime,
                    reader.GetInt64(5) != 0));
            }

            return rules;
        }
    }

    public void SaveLimit(LimitRule rule)
    {
        lock (_gate)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                INSERT INTO limits (name, app_path, app_name, bits, created, active)
                VALUES ($name, $path, $app, $bits, $created, $active)
                ON CONFLICT(name) DO UPDATE SET
                    bits = excluded.bits,
                    active = excluded.active;
                """;
            command.Parameters.AddWithValue("$name", rule.Name);
            command.Parameters.AddWithValue("$path", rule.AppPath);
            command.Parameters.AddWithValue("$app", rule.AppName);
            command.Parameters.AddWithValue("$bits", rule.BitsPerSecond);
            command.Parameters.AddWithValue("$created", ToUnixMs(rule.Created));
            command.Parameters.AddWithValue("$active", rule.Active ? 1 : 0);
            command.ExecuteNonQuery();
        }
    }

    public void DeleteLimit(string name)
    {
        lock (_gate)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "DELETE FROM limits WHERE name = $name;";
            command.Parameters.AddWithValue("$name", name);
            command.ExecuteNonQuery();
        }
    }

    // ------------------------------------------------------------------- purga

    public void Purge(TimeSpan retention)
    {
        long cutoff = ToUnixMs(DateTime.Now - retention);

        lock (_gate)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = """
                DELETE FROM usage WHERE ts < $cutoff;
                DELETE FROM ticks WHERE ts < $cutoff;
                DELETE FROM speedtests WHERE ts < $cutoff;
                """;
            command.Parameters.AddWithValue("$cutoff", cutoff);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Borra todo el historico (uso, velocidad y dispositivos).</summary>
    public void EraseHistory()
    {
        lock (_gate)
        {
            using SqliteCommand command = _connection.CreateCommand();
            command.CommandText = "DELETE FROM usage; DELETE FROM ticks; DELETE FROM speedtests; DELETE FROM devices;";
            command.ExecuteNonQuery();

            try
            {
                Execute("VACUUM;");
            }
            catch
            {
                // si el motor esta escribiendo, el espacio se recupera en el siguiente arranque
            }
        }
    }

    private static long ToUnixMs(DateTime value) => new DateTimeOffset(value).ToUnixTimeMilliseconds();

    private void Execute(string sql)
    {
        using SqliteCommand command = _connection.CreateCommand();
        command.CommandText = sql;
        command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _connection.Dispose();
        }
    }
}
