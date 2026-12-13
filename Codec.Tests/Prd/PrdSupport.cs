using System.Reflection;
using System.Xml.Linq;
using Codec.Infrastructure;
using Codec.Models;
using Codec.Services;
using Codec.Services.Storage;
using Codec.ViewModels;
using Xunit;

namespace Codec.Tests.Prd
{
    [CollectionDefinition(Name, DisableParallelization = true)]
    public sealed class AppDataCollection
    {
        public const string Name = "App data";
    }

    internal static class Repo
    {
        private static readonly Lazy<string> RootPath = new(FindRoot);

        public static string Root => RootPath.Value;

        private static string FindRoot()
        {
            string? directory = AppContext.BaseDirectory;
            while (directory != null && !File.Exists(Path.Combine(directory, "Codec.slnx")))
                directory = Path.GetDirectoryName(directory);

            return directory ?? throw new InvalidOperationException("Codec.slnx not found above the test output.");
        }

        public static string Read(string relativePath) =>
            File.ReadAllText(Path.Combine(Root, relativePath.Replace('/', Path.DirectorySeparatorChar)));

        public static XDocument Xml(string relativePath) =>
            XDocument.Parse(Read(relativePath));

        public static IEnumerable<string> Files(string relativeDirectory, string pattern) =>
            Directory.EnumerateFiles(
                Path.Combine(Root, relativeDirectory.Replace('/', Path.DirectorySeparatorChar)),
                pattern,
                SearchOption.AllDirectories);

        public static T Const<T>(Type type, string name)
        {
            FieldInfo field = type.GetField(name, BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static)
                ?? throw new MissingFieldException(type.FullName, name);
            return (T)field.GetRawConstantValue()!;
        }
    }

    internal sealed class RecordingLauncher : IProcessLauncher
    {
        public List<System.Diagnostics.ProcessStartInfo> Started { get; } = new();

        public bool SteamRunning { get; set; }

        public void Start(System.Diagnostics.ProcessStartInfo startInfo) => Started.Add(startInfo);

        public bool IsRunning(string processName) => SteamRunning;
    }

    internal sealed class InlineDispatcher : IUiDispatcher
    {
        public bool CheckAccess => true;
        public void Post(Action action, UiDispatchPriority priority = UiDispatchPriority.Normal) => action();

        public Task InvokeAsync(Action action, UiDispatchPriority priority = UiDispatchPriority.Normal)
        {
            action();
            return Task.CompletedTask;
        }

        public Task<T> InvokeAsync<T>(Func<T> action, UiDispatchPriority priority = UiDispatchPriority.Normal) =>
            Task.FromResult(action());

        public Task InvokeAsync(Func<Task> action, UiDispatchPriority priority = UiDispatchPriority.Normal) => action();
    }

    internal sealed class NoFilePicker : IFilePickerService
    {
        public Task<string?> PickExecutableAsync(string? initialDirectory = null) => Task.FromResult<string?>(null);
        public Task<string?> PickLaunchScriptAsync(string? initialDirectory = null) => Task.FromResult<string?>(null);
    }

    internal sealed class FixedFilePicker(string? executable = null, string? script = null) : IFilePickerService
    {
        public Task<string?> PickExecutableAsync(string? initialDirectory = null) => Task.FromResult(executable);
        public Task<string?> PickLaunchScriptAsync(string? initialDirectory = null) => Task.FromResult(script);
    }

    internal sealed class NoWindow : IWindowService
    {
        public List<Uri> OpenedUris { get; } = [];
        public int HideCalls { get; private set; }
        public int ShowCalls { get; private set; }
        public int CloseCalls { get; private set; }

        public void HideMainWindow() => HideCalls++;
        public void ShowMainWindow() => ShowCalls++;
        public void CloseApplication() => CloseCalls++;

        public Task OpenExternalUriAsync(Uri uri)
        {
            OpenedUris.Add(uri);
            return Task.CompletedTask;
        }
    }

    internal static class Shelf
    {
        static Shelf()
        {
            Velopack.VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        }

        private static readonly System.Collections.Concurrent.ConcurrentBag<ServiceHost> Hosts = new();

        public static MainViewModel CreateViewModel() => CreateViewModel(out _);

        public static MainViewModel CreateViewModel(out ServiceHost host) =>
            CreateViewModel(out host, new NoFilePicker(), new NoWindow());

        public static MainViewModel CreateViewModel(out ServiceHost host, IFilePickerService picker, IWindowService window, IProcessLauncher? launcher = null)
        {
            host = new ServiceHost();
            Hosts.Add(host);
            return new MainViewModel(host, new InlineDispatcher(), picker, window, launcher);
        }

        public static void ClearStorage()
        {
            while (Hosts.TryTake(out ServiceHost? host))
            {
                host.LibraryStorage.Flush(TimeSpan.FromSeconds(2));
                host.AppSettings.Flush(TimeSpan.FromSeconds(2));
            }

            foreach (string file in Directory.EnumerateFiles(AppDataPaths.Root))
            {
                string name = Path.GetFileName(file);
                if (!name.StartsWith("library.json", StringComparison.OrdinalIgnoreCase) &&
                    !name.StartsWith("settings.json", StringComparison.OrdinalIgnoreCase) &&
                    !name.StartsWith("scan-cache.json", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                for (int attempt = 0; attempt < 50; attempt++)
                {
                    try
                    {
                        File.Delete(file);
                        break;
                    }
                    catch (IOException)
                    {
                        Thread.Sleep(20);
                    }
                }
            }
        }

        public static string WriteCover()
        {
            string cover = Path.Combine(AppDataPaths.Root, Guid.NewGuid().ToString("N") + ".png");
            File.WriteAllBytes(cover, [0]);
            return cover;
        }

        public static Game Game(
            string name,
            bool installed = true,
            DateTime? lastPlayedUtc = null,
            bool favourite = false,
            string source = "Heuristic Scan",
            long folderSize = 0,
            DateTime? dateAdded = null)
        {
            var game = new Game
            {
                Id = Guid.NewGuid(),
                Name = name,
                IsInstalled = installed,
                LastPlayedUtc = lastPlayedUtc,
                IsFavorite = favourite,
                ImportedFrom = source,
                FolderSize = folderSize,
                LibraryCapsuleCache = WriteCover()
            };

            if (dateAdded.HasValue)
                game.DateAdded = dateAdded.Value;

            return game;
        }

        public static async Task UntilAsync(Func<bool> condition)
        {
            for (int i = 0; i < 150 && !condition(); i++)
                await Task.Delay(20);

            Assert.True(condition());
        }
    }
}
