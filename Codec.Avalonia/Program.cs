using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Avalonia;
using Avalonia.Threading;
using Codec.Infrastructure;
using Codec.Services.Storage;
using Velopack;

namespace Codec;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Without this a crash is a silent disappearance: the process is a WinExe, so nothing
        // reaches a console and there is no window left to report into.
        string? dataDir = ArgumentValue(args, "--data-dir");
        if (dataDir is not null)
            AppDataPaths.Redirect(dataDir);

        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log("unhandled", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log("unobserved task", e.Exception); e.SetObserved(); };
        Dispatcher.UIThread.UnhandledException += (_, e) => Log("dispatcher", e.Exception);

        // Codec's copy is English, so numbers and dates follow it too. Left to the machine's
        // regional settings, a German system rendered "$6,99" and "Sept 07" next to English text.
        // The UI culture stays untouched: it selects which localized resources Windows hands back.
        var formatting = CultureInfo.GetCultureInfo("en-US");
        CultureInfo.DefaultThreadCurrentCulture = formatting;
        CultureInfo.CurrentCulture = formatting;

        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => AppResetService.DeleteAppData())
            .Run();

        string? perfLog = ArgumentValue(args, "--perf-log");
        if (perfLog is not null)
            PerfLog.Start(perfLog);

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    private static string? ArgumentValue(string[] args, string name)
    {
        int index = Array.IndexOf(args, name);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }

    private static void Log(string source, Exception? error)
    {
        if (error is null)
            return;

        try
        {
            string dir = AppDataPaths.Root;
            Directory.CreateDirectory(dir);
            File.AppendAllText(
                Path.Combine(dir, "crash.log"),
                $"{DateTime.Now:u} [{source}] {error}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception writeFailure)
        {
            Debug.WriteLine($"Could not write the crash log: {writeFailure.Message}");
        }
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
