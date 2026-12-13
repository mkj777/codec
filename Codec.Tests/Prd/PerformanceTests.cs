using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using Codec.Models;
using Codec.Services;
using Codec.Services.Storage;
using Xunit;

namespace Codec.Tests.Prd
{
    /// <summary>
    /// Publishes Codec the way it ships (Release, win-x64, ReadyToRun), starts it on a throwaway data folder with --perf-log and drives its
    /// window with posted messages. Explicit: it needs a desktop session and takes about a minute
    /// per test. Run with `dotnet test --filter Category=Performance -- xunit.explicit=only`.
    /// </summary>
    [Collection(AppDataCollection.Name)]
    [Trait("Category", "Performance")]
    public sealed class PerformanceTests : IDisposable
    {
        private const int LibrarySize = 300;

        public PerformanceTests() => Shelf.ClearStorage();

        public void Dispose() => Shelf.ClearStorage();

        [Fact(Explicit = true)]
        [Trait("Story", "US-002")]
        public async Task TheUiThread_IsNeverBlockedLongerThan50Ms_InTheFirst10SecondsOfAReleaseBuild()
        {
            await using PerfRun run = await PerfRun.StartAsync();

            await run.WaitUntilAfterLaunchAsync(TimeSpan.FromSeconds(11));
            PerfReport report = run.Read();

            double worst = report.WorstDelay(report.StartedUnixMs, report.StartedUnixMs + 10_000);
            Assert.True(worst <= 50, $"The UI thread was blocked for {worst} ms during the first 10 s. Worst: {report.Worst(report.StartedUnixMs, report.StartedUnixMs + 10_000)}");
        }

        [Fact(Explicit = true)]
        [Trait("Story", "US-022")]
        public async Task SweepingTheRail_NeverBlocksTheUiThreadLongerThan16Ms()
        {
            await using PerfRun run = await PerfRun.StartAsync();
            await run.WaitUntilAfterLaunchAsync(TimeSpan.FromSeconds(20));

            long from = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await run.SweepRailAsync(sweeps: 6);
            long to = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await Task.Delay(1000);

            PerfReport report = run.Read();
            double worst = report.WorstDelay(from, to);
            Assert.True(worst <= 16, $"The UI thread was blocked for {worst} ms during the rail sweep. Worst: {report.Worst(from, to)}");
        }

        [Fact(Explicit = true)]
        [Trait("Story", "US-111")]
        public async Task ScrollingALibraryOf300Games_NeverBlocksTheUiThreadLongerThan16Ms()
        {
            await using PerfRun run = await PerfRun.StartAsync();
            await run.WaitUntilAfterLaunchAsync(TimeSpan.FromSeconds(20));

            long from = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await run.ScrollShelfAsync(notches: 120);
            long to = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            await Task.Delay(1000);

            PerfReport report = run.Read();
            double worst = report.WorstDelay(from, to);
            Assert.True(worst <= 16, $"The UI thread was blocked for {worst} ms while scrolling. Worst: {report.Worst(from, to)}");
        }

        [Fact(Explicit = true)]
        [Trait("Story", "US-112")]
        public async Task WorkingSet_StaysAtOrUnder450MbOnceStartupWorkIsDone()
        {
            await using PerfRun run = await PerfRun.StartAsync();

            await run.WaitUntilAfterLaunchAsync(TimeSpan.FromSeconds(45));

            double workingSet = run.Read().WorkingSetMb;
            Assert.True(workingSet <= 450, $"The working set is {workingSet} MB.");
        }

        private sealed record PerfReport(long StartedUnixMs, long NowUnixMs, double WorkingSetMb, double[][] Delays)
        {
            public string Worst(long fromUnixMs, long toUnixMs) =>
                string.Join(", ", Delays.Where(sample => sample[0] >= fromUnixMs && sample[0] <= toUnixMs)
                    .OrderByDescending(sample => sample[1]).Take(8)
                    .Select(sample => $"{sample[1]} ms at +{(sample[0] - StartedUnixMs) / 1000d:0.0} s"));

            public double WorstDelay(long fromUnixMs, long toUnixMs) =>
                Delays.Where(sample => sample[0] >= fromUnixMs && sample[0] <= toUnixMs)
                    .Select(sample => sample[1])
                    .DefaultIfEmpty(0)
                    .Max();
        }

        private sealed class PerfRun : IAsyncDisposable
        {
            private readonly Process _process;
            private readonly string _logPath;
            private IntPtr _window;

            private PerfRun(Process process, string logPath)
            {
                _process = process;
                _logPath = logPath;
            }

            public static async Task<PerfRun> StartAsync()
            {
                SetProcessDpiAwarenessContext(-4);
                SeedLibrary();

                string exe = await BuildReleaseAsync();
                string logPath = Path.Combine(Path.GetTempPath(), "codec-perf-" + Guid.NewGuid().ToString("N") + ".json");
                Process process = Process.Start(new ProcessStartInfo(exe, $"--data-dir \"{AppDataPaths.Root}\" --perf-log \"{logPath}\"")
                {
                    UseShellExecute = false,
                    WorkingDirectory = Path.GetDirectoryName(exe)!
                })!;

                var run = new PerfRun(process, logPath);
                for (int i = 0; i < 200 && run._window == IntPtr.Zero; i++)
                {
                    await Task.Delay(100);
                    process.Refresh();
                    run._window = process.MainWindowHandle;
                }

                Assert.NotEqual(IntPtr.Zero, run._window);
                return run;
            }

            public async Task WaitUntilAfterLaunchAsync(TimeSpan afterLaunch)
            {
                TimeSpan remaining = afterLaunch - (DateTime.Now - _process.StartTime);
                if (remaining > TimeSpan.Zero)
                    await Task.Delay(remaining);
            }

            public PerfReport Read()
            {
                using FileStream stream = new(_logPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                using JsonDocument document = JsonDocument.Parse(stream);
                JsonElement root = document.RootElement;
                return new PerfReport(
                    root.GetProperty("startedUnixMs").GetInt64(),
                    root.GetProperty("nowUnixMs").GetInt64(),
                    root.GetProperty("workingSetMb").GetDouble(),
                    root.GetProperty("delays").EnumerateArray()
                        .Select(sample => sample.EnumerateArray().Select(value => value.GetDouble()).ToArray())
                        .ToArray());
            }

            public async Task SweepRailAsync(int sweeps)
            {
                GetClientRect(_window, out Rect client);
                int top = 150;
                int bottom = client.Bottom - 60;
                for (int sweep = 0; sweep < sweeps; sweep++)
                {
                    for (int y = top; y < bottom; y += 12)
                    {
                        PostMessage(_window, WmMouseMove, IntPtr.Zero, Pack(120, y));
                        await Task.Delay(8);
                    }

                    for (int y = bottom; y > top; y -= 12)
                    {
                        PostMessage(_window, WmMouseMove, IntPtr.Zero, Pack(120, y));
                        await Task.Delay(8);
                    }
                }
            }

            public async Task ScrollShelfAsync(int notches)
            {
                GetClientRect(_window, out Rect client);
                var point = new Point { X = 240 + (client.Right - 240) / 2, Y = client.Bottom / 2 };
                PostMessage(_window, WmMouseMove, IntPtr.Zero, Pack(point.X, point.Y));
                ClientToScreen(_window, ref point);

                for (int notch = 0; notch < notches; notch++)
                {
                    int direction = notch / 60 % 2 == 0 ? -120 : 120;
                    IntPtr wheel = (IntPtr)(direction << 16);
                    PostMessage(_window, WmMouseWheel, wheel, Pack(point.X, point.Y));
                    await Task.Delay(40);
                }
            }

            public async ValueTask DisposeAsync()
            {
                try
                {
                    if (!_process.HasExited)
                    {
                        _process.CloseMainWindow();
                        if (!_process.WaitForExit(5000))
                            _process.Kill();
                    }
                }
                finally
                {
                    _process.Dispose();
                    await Task.CompletedTask;
                }
            }

            private static void SeedLibrary()
            {
                string cover = Path.Combine(AppDataPaths.Root, "perf-cover.png");
                File.WriteAllBytes(cover, Png(200, 300));

                string folder = Path.Combine(AppDataPaths.Root, "perf-games");
                Directory.CreateDirectory(folder);

                var games = Enumerable.Range(1, LibrarySize).Select(index => new Game
                {
                    Id = Guid.NewGuid(),
                    Name = $"Perf Game {index:000}",
                    ImportedFrom = "Heuristic Scan",
                    IsInstalled = true,
                    FolderLocation = folder,
                    LibraryCapsuleCache = cover
                }).ToList();

                Shelf.CreateViewModel(out ServiceHost host);
                host.LibraryStorage.SaveAsync(games).GetAwaiter().GetResult();
                host.LibraryStorage.Flush(TimeSpan.FromSeconds(5));
                host.AppSettings.SaveAsync(new AppSettings { OnboardingCompleted = true }).GetAwaiter().GetResult();
                host.AppSettings.Flush(TimeSpan.FromSeconds(5));
            }

            private static async Task<string> BuildReleaseAsync()
            {
                string project = Path.Combine(Repo.Root, "Codec.Avalonia", "Codec.Avalonia.csproj");
                string output = Path.Combine(Path.GetTempPath(), "codec-perf-build");
                using Process publish = Process.Start(new ProcessStartInfo(
                    "dotnet", $"publish \"{project}\" -c Release -r win-x64 --self-contained false --nologo -v q -o \"{output}\"")
                {
                    UseShellExecute = false,
                    RedirectStandardOutput = true
                })!;
                string log = await publish.StandardOutput.ReadToEndAsync();
                await publish.WaitForExitAsync();
                Assert.True(publish.ExitCode == 0, log);

                return Path.Combine(output, "Codec.exe");
            }

            private static byte[] Png(int width, int height)
            {
                using var raw = new MemoryStream();
                for (int y = 0; y < height; y++)
                {
                    raw.WriteByte(0);
                    for (int x = 0; x < width; x++)
                    {
                        raw.WriteByte((byte)(x * 255 / width));
                        raw.WriteByte((byte)(y * 255 / height));
                        raw.WriteByte(120);
                    }
                }

                using var compressed = new MemoryStream();
                using (var zlib = new ZLibStream(compressed, CompressionLevel.Fastest, leaveOpen: true))
                    zlib.Write(raw.ToArray());

                using var png = new MemoryStream();
                png.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
                Chunk(png, "IHDR", [.. Be(width), .. Be(height), 8, 2, 0, 0, 0]);
                Chunk(png, "IDAT", compressed.ToArray());
                Chunk(png, "IEND", []);
                return png.ToArray();
            }

            private static byte[] Be(int value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

            private static void Chunk(Stream stream, string type, byte[] data)
            {
                byte[] name = System.Text.Encoding.ASCII.GetBytes(type);
                stream.Write(Be(data.Length));
                stream.Write(name);
                stream.Write(data);
                stream.Write(Be((int)Crc32([.. name, .. data])));
            }

            private static uint Crc32(byte[] bytes)
            {
                uint crc = 0xFFFFFFFF;
                foreach (byte value in bytes)
                {
                    crc ^= value;
                    for (int bit = 0; bit < 8; bit++)
                        crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
                }

                return ~crc;
            }

            private static IntPtr Pack(int x, int y) => (IntPtr)((y << 16) | (x & 0xFFFF));

            private const uint WmMouseMove = 0x0200;
            private const uint WmMouseWheel = 0x020A;

            [StructLayout(LayoutKind.Sequential)]
            private struct Rect { public int Left, Top, Right, Bottom; }

            [StructLayout(LayoutKind.Sequential)]
            private struct Point { public int X, Y; }

            [DllImport("user32.dll")] private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
            [DllImport("user32.dll")] private static extern bool GetClientRect(IntPtr window, out Rect rect);
            [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr window, ref Point point);
            [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr value);
        }
    }
}
