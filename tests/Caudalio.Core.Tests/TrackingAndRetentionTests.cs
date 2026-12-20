using Xunit;

namespace Caudalio.Core.Tests;

public sealed class TrafficDatabaseTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "caudalio-traffic-" + Guid.NewGuid().ToString("N"));

    public TrafficDatabaseTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* limpieza best-effort */ }
    }

    private string DbPath => Path.Combine(_dir, "history.db");

    [Fact]
    public void Record_StoresOneRowPerProcess()
    {
        using var db = new TrafficDatabase(DbPath);
        Assert.Equal(7, db.Retention.TotalDays);

        db.Record(new MonitorTick
        {
            Timestamp = DateTime.Now,
            IntervalSeconds = 1,
            NicRx = 100,
            NicTx = 50,
            Processes = new[]
            {
                new ProcessTraffic(1, "a.exe", null, "-", SignatureState.Unsigned, 10, 20),
                new ProcessTraffic(2, "b.exe", @"C:\b.exe", "Editor", SignatureState.Embedded, 30, 40)
            }
        });

        Assert.Equal(2, db.CountUsageRows());
    }

    [Fact]
    public void Record_SameTimestampTwice_UpdatesTotalsInsteadOfFailing()
    {
        DateTime ts = DateTime.Now.AddSeconds(-5);

        using (var db = new TrafficDatabase(DbPath, TimeSpan.FromDays(7)))
        {
            db.Record(new MonitorTick
            {
                Timestamp = ts,
                IntervalSeconds = 1,
                NicRx = 100,
                NicTx = 10,
                Processes = new[] { new ProcessTraffic(1, "a.exe", null, "-", SignatureState.Unsigned, 100, 10) }
            });
            db.Record(new MonitorTick
            {
                Timestamp = ts,
                IntervalSeconds = 1,
                NicRx = 250,
                NicTx = 25,
                Processes = new[] { new ProcessTraffic(1, "a.exe", null, "-", SignatureState.Unsigned, 250, 25) }
            });
        }

        using var store = new DataStore(DbPath);
        (long down, long up, long ticks) = store.GetTotals(ts.AddSeconds(-1), ts.AddSeconds(1));
        Assert.Equal(250, down);
        Assert.Equal(25, up);
        Assert.Equal(1, ticks);
    }

    [Fact]
    public void OpeningWithShorterRetention_PurgesOldRows()
    {
        DateTime old = DateTime.Now.AddDays(-10);
        DateTime recent = DateTime.Now.AddMinutes(-2);

        using (var db = new TrafficDatabase(DbPath, TimeSpan.FromDays(30)))
        {
            db.Record(new MonitorTick
            {
                Timestamp = old,
                IntervalSeconds = 1,
                Processes = new[] { new ProcessTraffic(1, "viejo.exe", null, "-", SignatureState.Unsigned, 1, 1) }
            });
            db.Record(new MonitorTick
            {
                Timestamp = recent,
                IntervalSeconds = 1,
                Processes = new[]
                {
                    new ProcessTraffic(2, "nuevo.exe", null, "-", SignatureState.Unsigned, 1, 1),
                    new ProcessTraffic(3, "otro.exe", null, "-", SignatureState.Unsigned, 1, 1)
                }
            });
            Assert.Equal(3, db.CountUsageRows());
        }

        using (var db = new TrafficDatabase(DbPath, TimeSpan.FromDays(3)))
        {
            Assert.Equal(2, db.CountUsageRows());
        }
    }
}
