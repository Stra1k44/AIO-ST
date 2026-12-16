using System.Diagnostics;
using System.Net.NetworkInformation;
using AIO.St.Stress.Models;
using AIO.St.Stress.Support;

namespace AIO.St.Stress.Engines;

public sealed class NetworkStressEngine : IStressEngine
{
    private const int PingIntervalMs = 200;
    private const int PingTimeoutMs = 1000;

    public StressKind Kind => StressKind.Network;

    public StressResult Run(StressConfig config, IProgress<StressSample> progress, CancellationToken ct)
    {
        StressConfig cfg;
        try { cfg = config ?? new StressConfig(); } catch { cfg = new StressConfig(); }

        var samples = new List<StressSample>();
        int errors = 0;
        int pings = 0, replies = 0;
        double rttSum = 0;
        var sw = Stopwatch.StartNew();
        TimeSpan duration = cfg.Duration > TimeSpan.Zero ? cfg.Duration : TimeSpan.FromSeconds(60);
        string host = string.IsNullOrWhiteSpace(cfg.NetworkHost) ? "8.8.8.8" : cfg.NetworkHost!.Trim();

        while (sw.Elapsed < duration && !ct.IsCancellationRequested)
        {
            long pingStart = Stopwatch.GetTimestamp();
            bool ok = false;
            try
            {
                using var ping = new Ping();
                var reply = ping.Send(host, PingTimeoutMs);
                if (reply != null && reply.Status == IPStatus.Success)
                {
                    ok = true;
                    replies++;
                    rttSum += reply.RoundtripTime;
                }
            }
            catch
            {
                ok = false;
            }
            pings++;
            if (!ok) errors++;

            double now = sw.Elapsed.TotalSeconds;
            var s = new StressSample { Seconds = now, ThroughputMbps = 0 };
            samples.Add(s);
            ProgressUtil.Report(progress, s);

            long elapsedMs = (long)((Stopwatch.GetTimestamp() - pingStart) * 1000.0 / Stopwatch.Frequency);
            int sleep = (int)Math.Max(0, PingIntervalMs - elapsedMs);
            if (sleep > 0)
            {
                if (ct.WaitHandle.WaitOne(sleep)) break;
            }
            else if (ct.IsCancellationRequested)
            {
                break;
            }
        }

        double avgRtt = replies > 0 ? rttSum / replies : 0;
        string summary = $"Network: {errors} lost pings, avg RTT {avgRtt:0.0} ms, {pings} pings";
        return ResultBuilder.Build(StressKind.Network, sw.Elapsed, errors, samples, false, 0, "Mbps", summary);
    }
}
