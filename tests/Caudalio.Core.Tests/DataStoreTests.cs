using Xunit;

namespace Caudalio.Core.Tests;

public sealed class DataStoreTests : IDisposable
{
    private readonly string _dir =
        Path.Combine(Path.GetTempPath(), "caudalio-store-" + Guid.NewGuid().ToString("N"));

    public DataStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* limpieza best-effort */ }
    }

    private string DbPath => Path.Combine(_dir, "history.db");

    private static ProcessTraffic Proc(string name, long down, long up, string? editor = "Editor",
        SignatureState signature = SignatureState.Embedded) =>
        new(100, name, null, editor!, signature, down, up);

    private static MonitorTick Tick(DateTime ts, long nicRx, long nicTx, params ProcessTraffic[] procs) => new()
    {
        Timestamp = ts,
        IntervalSeconds = 1,
        Processes = procs,
        NicRx = nicRx,
        NicTx = nicTx
    };

    private void SeedHistory()
    {
        // Anclar los ticks al segundo 10 de un minuto para que ambos caigan
        // siempre en el mismo intervalo de 60 s de GetTimeline, sea cual sea
        // el segundo en que se ejecute la prueba.
        DateTime now = DateTime.Now;
        DateTime t0 = new DateTime(
            now.Year, now.Month, now.Day, now.Hour, now.Minute, 10, now.Kind).AddMinutes(-5);
        DateTime t1 = t0.AddSeconds(1);

        using var writer = new TrafficDatabase(DbPath, TimeSpan.FromDays(30));
        writer.Record(Tick(t0, 1000, 200,
            Proc("chrome.exe", 1000, 500),
            Proc("svchost.exe", 200, 50, "Microsoft", SignatureState.Catalog)));
        writer.Record(Tick(t1, 400, 150,
            Proc("chrome.exe", 300, 100),
            Proc("raro.exe", 10, 20, null, SignatureState.Unsigned)));
    }

    [Fact]
    public void Totals_RankingAndOrdering()
    {
        SeedHistory();
        using var store = new DataStore(DbPath);
        DateTime from = DateTime.Now.AddHours(-1);
        DateTime to = DateTime.Now.AddMinutes(1);

        (long down, long up, long ticks) = store.GetTotals(from, to);
        Assert.Equal(1400, down);
        Assert.Equal(350, up);
        Assert.Equal(2, ticks);

        IReadOnlyList<ProcessAggregate> top = store.GetTopProcesses(from, to, 10);
        Assert.Equal(3, top.Count);
        Assert.Equal("chrome.exe", top[0].Name);
        Assert.Equal(1300, top[0].DownBytes);
        Assert.Equal(600, top[0].UpBytes);
        Assert.Equal(1900, top[0].TotalBytes);
        Assert.Equal(2, top[0].Samples);
        Assert.Equal("Editor", top[0].Editor);
        Assert.Equal(SignatureState.Embedded, top[0].Signature);

        Assert.Equal("svchost.exe", top[1].Name);
        Assert.Equal("Microsoft", top[1].Editor);
        Assert.Equal(SignatureState.Catalog, top[1].Signature);

        Assert.Equal("raro.exe", top[2].Name);
        Assert.Null(top[2].Editor);
        Assert.Equal(SignatureState.Unsigned, top[2].Signature);

        IReadOnlyList<ProcessAggregate> onlyFirst = store.GetTopProcesses(from, to, 1);
        Assert.Single(onlyFirst);
        Assert.Equal("chrome.exe", onlyFirst[0].Name);
    }

    [Fact]
    public void Queries_OutsideRange_ReturnEmpty()
    {
        SeedHistory();
        using var store = new DataStore(DbPath);
        DateTime from = DateTime.Now.AddDays(-10);
        DateTime to = DateTime.Now.AddDays(-9);

        Assert.Equal((0L, 0L, 0L), store.GetTotals(from, to));
        Assert.Empty(store.GetTopProcesses(from, to, 10));
        Assert.Empty(store.GetTimeline(from, to, 24));
    }

    [Fact]
    public void Timeline_AggregatesIntoBuckets()
    {
        SeedHistory();
        using var store = new DataStore(DbPath);
        DateTime from = DateTime.Now.AddMinutes(-10);
        DateTime to = DateTime.Now.AddMinutes(1);

        IReadOnlyList<TimelinePoint> points = store.GetTimeline(from, to, 24);

        Assert.Single(points);
        Assert.Equal(700, points[0].DownBps, 3);
        Assert.Equal(175, points[0].UpBps, 3);
    }

    [Fact]
    public void ExportCsv_WritesHeaderAndRows()
    {
        SeedHistory();
        using var store = new DataStore(DbPath);
        string csv = Path.Combine(_dir, "export.csv");

        int rows = store.ExportCsv(DateTime.Now.AddHours(-1), DateTime.Now.AddMinutes(1), csv);

        Assert.Equal(4, rows);
        string[] lines = File.ReadAllLines(csv);
        Assert.Equal(5, lines.Length);
        Assert.Equal("fecha;proceso;editor;descarga_bps;subida_bps", lines[0]);
        Assert.Contains(";chrome.exe;Editor;1000;500", lines[1]);
        Assert.Contains(";svchost.exe;Microsoft;200;50", lines[2]);
        Assert.Contains(";chrome.exe;Editor;300;100", lines[3]);
        Assert.Contains(";raro.exe;;10;20", lines[4]);
    }

    [Fact]
    public void ExportCsv_EscapesSeparatorsQuotesAndFormulaPrefixes()
    {
        DateTime now = DateTime.Now;
        using (var writer = new TrafficDatabase(DbPath, TimeSpan.FromDays(30)))
        {
            writer.Record(Tick(now, 11, 22,
                Proc("=cmd.exe", 10, 20, "Editor; \"raro\"", SignatureState.Unsigned),
                Proc("normal.exe", 1, 2, "+SUM(A1)")));
        }

        using var store = new DataStore(DbPath);
        string csv = Path.Combine(_dir, "escape.csv");

        int rows = store.ExportCsv(now.AddMinutes(-1), now.AddMinutes(1), csv);

        Assert.Equal(2, rows);
        string[] lines = File.ReadAllLines(csv);
        Assert.Equal(3, lines.Length);
        Assert.Contains(";'=cmd.exe;\"Editor; \"\"raro\"\"\";10;20", lines.Single(l => l.Contains("cmd.exe")));
        Assert.Contains(";normal.exe;'+SUM(A1);1;2", lines.Single(l => l.Contains("normal.exe")));
    }

    [Fact]
    public void Limits_SaveUpdateDelete()
    {
        using var store = new DataStore(DbPath);
        DateTime created = DateTime.Now.AddMinutes(-1);

        store.SaveLimit(new LimitRule("CAUD_B", @"C:\b.exe", "b.exe", 2_000_000, created, true));
        store.SaveLimit(new LimitRule("CAUD_A", @"C:\a.exe", "a.exe", 1_000_000, created, true));

        IReadOnlyList<LimitRule> rules = store.GetLimits();
        Assert.Equal(2, rules.Count);
        Assert.Equal("CAUD_A", rules[0].Name);
        Assert.Equal("a.exe", rules[0].AppName);
        Assert.Equal(@"C:\a.exe", rules[0].AppPath);
        Assert.Equal(1_000_000, rules[0].BitsPerSecond);
        Assert.True(rules[0].Active);

        store.SaveLimit(new LimitRule("CAUD_A", @"C:\a.exe", "a.exe", 5_000_000, created, false));
        LimitRule updated = store.GetLimits().Single(r => r.Name == "CAUD_A");
        Assert.Equal(5_000_000, updated.BitsPerSecond);
        Assert.False(updated.Active);

        store.DeleteLimit("CAUD_B");
        Assert.Equal("CAUD_A", Assert.Single(store.GetLimits()).Name);
    }

    [Fact]
    public void SpeedTests_RoundTripAndOrderNewestFirst()
    {
        using var store = new DataStore(DbPath);
        DateTime t0 = DateTime.Now.AddMinutes(-10);
        DateTime t1 = DateTime.Now.AddMinutes(-5);

        store.SaveSpeedTest(new SpeedTestResult(t0, 20, 3, 50_000_000, 10_000_000, "server-a"));
        store.SaveSpeedTest(new SpeedTestResult(t1, 25, 4, 80_000_000, 20_000_000, "server-b"));

        IReadOnlyList<SpeedTestResult> all = store.GetSpeedTests(10);
        Assert.Equal(2, all.Count);
        Assert.Equal("server-b", all[0].Server);
        Assert.Equal(80_000_000, all[0].DownMbps * 1_000_000d, 3);
        Assert.Equal(25, all[0].LatencyMs);
        Assert.Equal("server-a", all[1].Server);

        IReadOnlyList<SpeedTestResult> one = store.GetSpeedTests(1);
        Assert.Equal("server-b", Assert.Single(one).Server);
    }

    [Fact]
    public void Devices_UpsertKeepsFirstSeenAndMarksMissingOffline()
    {
        using var store = new DataStore(DbPath);
        DateTime first = DateTime.Now.AddHours(-2);

        store.UpsertDevices(new[]
        {
            new LanDevice("AA:BB:CC:DD:EE:01", "192.168.1.10", "TP-Link", null, "Router", true, first, first),
            new LanDevice("AA:BB:CC:DD:EE:02", "192.168.1.11", "Apple", "iphone", "Apple", true, first, first)
        });

        Assert.Equal(2, store.GetDevices().Count);

        DateTime second = DateTime.Now;
        store.UpsertDevices(new[]
        {
            new LanDevice("AA:BB:CC:DD:EE:01", "192.168.1.20", null, "router-casa", null!, true, second, second)
        });

        IReadOnlyList<LanDevice> devices = store.GetDevices();
        Assert.Equal(2, devices.Count);

        LanDevice router = devices[0];
        Assert.Equal("AA:BB:CC:DD:EE:01", router.Mac);
        Assert.True(router.Online);
        Assert.Equal("192.168.1.20", router.Ip);
        Assert.Equal("TP-Link", router.Vendor);
        Assert.Equal("router-casa", router.Hostname);
        Assert.Equal("Router", router.Kind);
        Assert.Equal(first, router.FirstSeen, TimeSpan.FromMilliseconds(1));

        LanDevice phone = devices[1];
        Assert.Equal("AA:BB:CC:DD:EE:02", phone.Mac);
        Assert.False(phone.Online);
        Assert.Equal("Apple", phone.Vendor);
        Assert.Equal("iphone", phone.Hostname);
    }

    [Fact]
    public void Purge_RemovesOldHistoryButKeepsRecentAndLimits()
    {
        DateTime old = DateTime.Now.AddDays(-10);
        DateTime recent = DateTime.Now.AddMinutes(-1);

        using (var writer = new TrafficDatabase(DbPath, TimeSpan.FromDays(30)))
        {
            writer.Record(Tick(old, 999, 999, Proc("viejo.exe", 999, 0)));
            writer.Record(Tick(recent, 111, 222, Proc("nuevo.exe", 111, 222)));
        }

        using (var store = new DataStore(DbPath))
        {
            store.SaveLimit(new LimitRule("CAUD_X", @"C:\x.exe", "x.exe", 1_000_000, DateTime.Now, true));
            store.SaveSpeedTest(new SpeedTestResult(old, 1, 1, 1, 1, "viejo"));
            store.SaveSpeedTest(new SpeedTestResult(recent, 2, 2, 2, 2, "nuevo"));
        }

        using (var store = new DataStore(DbPath))
        {
            store.Purge(TimeSpan.FromDays(3));

            (long down, long up, long ticks) = store.GetTotals(DateTime.Now.AddDays(-30), DateTime.Now.AddDays(1));
            Assert.Equal(111, down);
            Assert.Equal(222, up);
            Assert.Equal(1, ticks);

            IReadOnlyList<ProcessAggregate> top = store.GetTopProcesses(DateTime.Now.AddDays(-30), DateTime.Now.AddDays(1), 10);
            Assert.Equal("nuevo.exe", Assert.Single(top).Name);

            Assert.Equal("nuevo", Assert.Single(store.GetSpeedTests(10)).Server);
            Assert.Single(store.GetLimits());
        }
    }

    [Fact]
    public void EraseHistory_ClearsDataButKeepsLimits()
    {
        SeedHistory();
        using var store = new DataStore(DbPath);
        store.SaveLimit(new LimitRule("CAUD_X", @"C:\x.exe", "x.exe", 1_000_000, DateTime.Now, true));
        store.SaveSpeedTest(new SpeedTestResult(DateTime.Now, 1, 1, 1, 1, "s"));
        store.UpsertDevices(new[]
        {
            new LanDevice("AA:BB:CC:DD:EE:01", "192.168.1.10", null, null, null!, true, DateTime.Now, DateTime.Now)
        });

        store.EraseHistory();

        DateTime from = DateTime.Now.AddDays(-30);
        DateTime to = DateTime.Now.AddDays(1);
        Assert.Equal((0L, 0L, 0L), store.GetTotals(from, to));
        Assert.Empty(store.GetTopProcesses(from, to, 10));
        Assert.Empty(store.GetTimeline(from, to, 24));
        Assert.Empty(store.GetSpeedTests(10));
        Assert.Empty(store.GetDevices());
        Assert.Single(store.GetLimits());
    }
}
