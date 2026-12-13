using System.Diagnostics;
using System.Text.Json;
using Avalonia.Threading;

namespace Codec.Infrastructure;

/// <summary>
/// Started by --perf-log. Posts a probe to the UI thread every few milliseconds and records how
/// long each one waited, which is how long the UI thread was blocked, and rewrites the log with
/// the working set twice a second.
/// </summary>
internal static class PerfLog
{
    private const int ProbeIntervalMs = 4;
    private const int WriteIntervalMs = 500;
    private const double RecordedDelayMs = 8;

    private static readonly object Gate = new();
    private static readonly List<double[]> Delays = new();
    private static long _probes;
    private static long _loopStarted;
    private static string _path = "";

    public static void Start(string path)
    {
        _path = path;
        var thread = new Thread(Run) { IsBackground = true, Name = "perf-log" };
        thread.Start();
    }

    private static void Run()
    {
        var clock = Stopwatch.StartNew();
        long lastWrite = 0;
        while (true)
        {
            long posted = Stopwatch.GetTimestamp();
            Dispatcher.UIThread.Post(() => Record(posted), DispatcherPriority.Send);
            Thread.Sleep(ProbeIntervalMs);

            if (clock.ElapsedMilliseconds - lastWrite >= WriteIntervalMs)
            {
                lastWrite = clock.ElapsedMilliseconds;
                Write();
            }
        }
    }

    private static void Record(long posted)
    {
        double delay = Stopwatch.GetElapsedTime(posted).TotalMilliseconds;
        lock (Gate)
        {
            if (_loopStarted == 0)
                _loopStarted = Stopwatch.GetTimestamp();

            if (posted < _loopStarted)
                return;

            _probes++;
            if (delay >= RecordedDelayMs)
                Delays.Add([DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Math.Round(delay, 1)]);
        }
    }

    private static void Write()
    {
        try
        {
            using Process self = Process.GetCurrentProcess();
            object report;
            lock (Gate)
            {
                report = new
                {
                    startedUnixMs = new DateTimeOffset(self.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds(),
                    nowUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                    probes = _probes,
                    workingSetMb = Math.Round(self.WorkingSet64 / 1048576d, 1),
                    delays = Delays.ToArray()
                };
            }

            string temp = _path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(report));
            File.Move(temp, _path, overwrite: true);
        }
        catch (IOException)
        {
        }
    }
}
