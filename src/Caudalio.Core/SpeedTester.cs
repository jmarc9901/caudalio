using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;

namespace Caudalio.Core;

/// <summary>
/// Test de velocidad de la linea contra un servidor HTTP: latencia, jitter,
/// descarga y subida. Mide bytes reales transferidos, no una estimacion.
/// </summary>
public sealed class SpeedTester
{
    private static readonly HttpClient Http = CreateClient();

    public async Task<SpeedTestResult> RunAsync(
        AppSettings settings, IProgress<SpeedProgress>? progress, CancellationToken ct)
    {
        progress?.Report(new SpeedProgress("Latencia", 0, 0));
        (double latency, double jitter) = await MeasureLatencyAsync(settings.LatencyUrl, 5, ct);

        (double down, _) = await MeasureDownloadAsync(
            settings.DownloadUrl, TimeSpan.FromSeconds(settings.DownloadSeconds), progress, ct);

        (double up, _) = await MeasureUploadAsync(
            settings.UploadUrl, TimeSpan.FromSeconds(settings.UploadSeconds), progress, ct);

        string server;
        try { server = new Uri(settings.DownloadUrl).Host; }
        catch { server = settings.DownloadUrl; }

        return new SpeedTestResult(DateTime.Now, latency, jitter, down, up, server);
    }

    public async Task<(double LatencyMs, double JitterMs)> MeasureLatencyAsync(
        string url, int samples, CancellationToken ct)
    {
        var values = new List<double>(samples);

        for (int i = 0; i < Math.Max(2, samples); i++)
        {
            var watch = Stopwatch.StartNew();
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
            watch.Stop();

            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"HTTP {(int)response.StatusCode} en la prueba de latencia.");

            values.Add(watch.Elapsed.TotalMilliseconds);
            await Task.Delay(60, ct);
        }

        double average = values.Average();
        double jitter = 0;
        for (int i = 1; i < values.Count; i++)
            jitter += Math.Abs(values[i] - values[i - 1]);

        jitter /= Math.Max(1, values.Count - 1);
        return (average, jitter);
    }

    public async Task<(double BitsPerSecond, long Bytes)> MeasureDownloadAsync(
        string url, TimeSpan duration, IProgress<SpeedProgress>? progress, CancellationToken ct)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(duration);

        long total = 0;
        var watch = Stopwatch.StartNew();

        try
        {
            using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, linked.Token);
            response.EnsureSuccessStatusCode();

            await using Stream stream = await response.Content.ReadAsStreamAsync(linked.Token);
            var buffer = new byte[64 * 1024];

            while (true)
            {
                int read = await stream.ReadAsync(buffer, linked.Token);
                if (read <= 0)
                    break;

                total += read;
                double seconds = watch.Elapsed.TotalSeconds;
                if (seconds > 0.4)
                {
                    progress?.Report(new SpeedProgress(
                        "Descarga",
                        Math.Min(1, seconds / Math.Max(0.5, duration.TotalSeconds)),
                        total * 8 / seconds));
                }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // duracion completada
        }

        watch.Stop();
        double elapsed = Math.Max(0.5, watch.Elapsed.TotalSeconds);
        return (total * 8 / elapsed, total);
    }

    public async Task<(double BitsPerSecond, long Bytes)> MeasureUploadAsync(
        string url, TimeSpan duration, IProgress<SpeedProgress>? progress, CancellationToken ct)
    {
        const long declaredLength = 64L * 1024 * 1024;

        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(duration);

        var block = new byte[64 * 1024];
        Random.Shared.NextBytes(block);

        long total = 0;
        var watch = Stopwatch.StartNew();

        void Report(long written)
        {
            double seconds = watch.Elapsed.TotalSeconds;
            if (seconds > 0.4)
            {
                progress?.Report(new SpeedProgress(
                    "Subida",
                    Math.Min(1, seconds / Math.Max(0.5, duration.TotalSeconds)),
                    written * 8 / seconds));
            }
        }

        try
        {
            using var content = new StreamingUploadContent(block, declaredLength, linked.Token, bytes =>
            {
                Interlocked.Exchange(ref total, bytes);
                Report(bytes);
            });

            using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = content };
            using var response = await Http.SendAsync(
                request, HttpCompletionOption.ResponseHeadersRead, linked.Token);

            if (!response.IsSuccessStatusCode)
                throw new HttpRequestException($"HTTP {(int)response.StatusCode} en la prueba de subida.");

            // Si el servidor corta antes de tiempo, se cuenta lo que acepto.
            Interlocked.Exchange(ref total, content.Written);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // duracion completada
        }
        catch (HttpRequestException) when (linked.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            // la peticion se corto al acabar el tiempo: vale lo enviado hasta ese punto
        }
        catch (IOException) when (linked.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            // idem
        }

        watch.Stop();
        long sent = Interlocked.Read(ref total);
        double elapsed = Math.Max(0.5, watch.Elapsed.TotalSeconds);
        return (sent * 8 / elapsed, sent);
    }

    private sealed class StreamingUploadContent : HttpContent
    {
        private readonly byte[] _block;
        private readonly long _length;
        private readonly CancellationToken _ct;
        private readonly Action<long> _onProgress;
        private long _written;

        public StreamingUploadContent(
            byte[] block, long length, CancellationToken ct, Action<long> onProgress)
        {
            _block = block;
            _length = length;
            _ct = ct;
            _onProgress = onProgress;
            Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            Headers.ContentLength = length;
        }

        public long Written => Interlocked.Read(ref _written);

        protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context)
        {
            long remaining = _length;
            while (remaining > 0)
            {
                _ct.ThrowIfCancellationRequested();
                int count = (int)Math.Min(_block.Length, remaining);
                await stream.WriteAsync(_block.AsMemory(0, count), _ct);
                await stream.FlushAsync(_ct);
                remaining -= count;
                long written = Interlocked.Add(ref _written, count);
                _onProgress(written);
            }
        }

        protected override bool TryComputeLength(out long length)
        {
            length = _length;
            return true;
        }
    }

    private static HttpClient CreateClient()
    {
        var handler = new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.None,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5)
        };

        var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Caudalio/1.0");
        return client;
    }
}
