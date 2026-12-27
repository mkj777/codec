using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Skia;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Codec.Infrastructure;
using Codec.Services;
using Codec.Services.Storage;
using Codec.Tests.Prd;
using Codec.ViewModels;
using Codec.Views;
using Xunit;

namespace Codec.Tests.Ui
{
    public static class HeadlessEntry
    {
        public static AppBuilder BuildAvaloniaApp() =>
            AppBuilder.Configure<Codec.App>()
                .UseSkia()
                .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
                .AfterSetup(_ => Application.Current!.PlatformSettings!.HotkeyConfiguration.OpenContextMenu
                    .Add(new KeyGesture(Key.F10, KeyModifiers.Shift)));
    }

    internal sealed class RecordingReset : AppResetService
    {
        public int Calls { get; private set; }

        public override void StartFullResetAndRestart() => Calls++;
    }

    /// <summary>
    /// The real main window in a headless Avalonia session. Every interaction goes through the
    /// window's own input, so a click reaches whatever is actually under the pointer.
    /// </summary>
    internal sealed class Screen
    {
        private static readonly Lazy<HeadlessUnitTestSession> Session =
            new(() => HeadlessUnitTestSession.StartNew(typeof(HeadlessEntry)));

        public MainWindow Window { get; }
        public MainViewModel ViewModel { get; }
        public ServiceHost Host { get; }
        public NoWindow WindowService { get; }
        public RecordingReset Reset { get; }

        private Screen(MainWindow window, MainViewModel viewModel, ServiceHost host, NoWindow windowService, RecordingReset reset)
        {
            Window = window;
            ViewModel = viewModel;
            Host = host;
            WindowService = windowService;
            Reset = reset;
        }

        /// <summary>
        /// Between two sessions Avalonia's UI thread belongs to whoever asks for it first. When a leftover task of
        /// the test before is faster, the session fails before the test has begun, and is started again.
        /// </summary>
        public static void Run(Action<Screen> test, bool steamConnected = false, int width = 1280, int height = 800, int games = 0, IFilePickerService? picker = null)
        {
            bool hasBegun = false;
            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    Session.Value.Dispatch(() =>
                    {
                        hasBegun = true;
                        Screen screen = Open(steamConnected, width, height, games, picker);
                        try
                        {
                            test(screen);
                        }
                        finally
                        {
                            screen.Window.Close();
                            Shelf.ClearStorage();
                        }
                        return 0;
                    }, CancellationToken.None).GetAwaiter().GetResult();
                    return;
                }
                catch (InvalidOperationException) when (!hasBegun && attempt < 20)
                {
                    Thread.Sleep(50);
                }
            }
        }

        private static Screen Open(bool steamConnected, int width, int height, int games, IFilePickerService? picker)
        {
            Shelf.ClearStorage();
            File.WriteAllText(
                Path.Combine(AppDataPaths.Root, "settings.json"),
                steamConnected
                    ? "{\"OnboardingCompleted\":true,\"SteamAccountName\":\"Tester\"}"
                    : "{\"OnboardingCompleted\":true}");
            if (steamConnected)
                File.WriteAllBytes(Path.Combine(AppDataPaths.Root, "steam-token.dat"), [1, 2, 3]);
            var windowService = new NoWindow();
            MainViewModel viewModel = Shelf.CreateViewModel(out ServiceHost host, picker ?? new NoFilePicker(), windowService);
            var reset = new RecordingReset();
            host.AppReset = reset;

            if (games > 0)
            {
                host.LibraryStorage.SaveAsync(StressLibrary.Games(games).ToList()).GetAwaiter().GetResult();
                host.LibraryStorage.Flush(TimeSpan.FromSeconds(5));
            }
            var window = new MainWindow { Width = width, Height = height, DataContext = viewModel };
            window.Show();
            var screen = new Screen(window, viewModel, host, windowService, reset);
            screen.Named<Control>("Startup").IsVisible = false;
            screen.Pump();
            if (games > 0)
            {
                screen.PumpUntil(() => viewModel.Games.Count >= games, 15000);
                screen.PumpUntil(() => screen.All<ListBoxItem>().Any(), 8000);
                screen.Settle();
            }
            return screen;
        }

        public void Pump(int frames = 12)
        {
            for (int index = 0; index < frames; index++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            }
            Dispatcher.UIThread.RunJobs();
        }

        public void Capture(string path)
        {
            Pump(4);
            Window.CaptureRenderedFrame()?.Save(path);
        }

        public void Settle()
        {
            string Snapshot() => string.Join('|', Everything().OfType<Border>()
                .Where(border => border.IsEffectivelyVisible && (border.Name == "Surface" || border.Classes.Contains("flyout-card")))
                .Select(border => BoundsOf(border).ToString()));

            string last = "";
            int steady = 0;
            for (int attempt = 0; attempt < 60 && steady < 4; attempt++)
            {
                Pump(2);
                string now = Snapshot();
                steady = now == last ? steady + 1 : 0;
                last = now;
                Thread.Sleep(15);
            }
        }

        /// <summary>How many times as long as on a player's PC something may take. The runners of CI are slow.</summary>
        public static readonly int Patience = Environment.GetEnvironmentVariable("CI") == null ? 1 : 5;

        public bool PumpUntil(Func<bool> condition, int milliseconds = 4000)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.ElapsedMilliseconds < milliseconds * Patience)
            {
                Pump(2);
                if (condition())
                    return true;
                Thread.Sleep(20);
            }
            return condition();
        }

        public IEnumerable<Visual> Everything() => Window.GetVisualDescendants();

        public IEnumerable<T> All<T>(Func<T, bool>? where = null) where T : Visual =>
            Everything().OfType<T>().Where(item => item.IsEffectivelyVisible && (where?.Invoke(item) ?? true));

        public T Named<T>(string name) where T : Control =>
            Everything().OfType<T>().First(item => item.Name == name);

        public TextBlock Text(string text) =>
            All<TextBlock>(block => block.Text == text).First();

        public Border Row(string label) =>
            Text(label).GetVisualAncestors().OfType<Border>().First(border => border.Classes.Contains("setting-row"));

        public ToggleSwitch SwitchOf(string label) =>
            Row(label).GetVisualDescendants().OfType<ToggleSwitch>().First();

        public Border? Flyout() =>
            All<Border>(border => border.Classes.Contains("flyout-card") && !border.Classes.Contains("debug-card")).FirstOrDefault();

        public Border Surface => Named<Border>("Surface");

        public bool IsInsideSettings(object? element) =>
            element is Visual visual && visual.GetSelfAndVisualAncestors().Any(item => item is SettingsView);

        public IInputElement? Focused => Window.FocusManager?.GetFocusedElement();

        public Button ButtonLabelled(string label) =>
            All<Button>(button => button.Content as string == label ||
                                  button.GetVisualDescendants().OfType<TextBlock>().Any(block => block.Text == label)).First();

        public Rect BoundsOf(Visual visual)
        {
            Point? origin = visual.TranslatePoint(default, Window);
            return new Rect(origin ?? default, ((Control)visual).Bounds.Size);
        }

        public void Click(Visual target)
        {
            Rect bounds = BoundsOf(target);
            Point point = bounds.Center;
            Window.MouseMove(point);
            Window.MouseDown(point, MouseButton.Left);
            Window.MouseUp(point, MouseButton.Left);
            Pump();
            Settle();
        }

        public void ClickAt(Point point)
        {
            Window.MouseMove(point);
            Window.MouseDown(point, MouseButton.Left);
            Window.MouseUp(point, MouseButton.Left);
            Pump();
            Settle();
        }

        public void Hover(Visual target)
        {
            Window.MouseMove(BoundsOf(target).Center);
            Pump();
        }

        public void Press(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
        {
            Window.KeyPress(key, modifiers, PhysicalKey.None, null);
            Window.KeyRelease(key, modifiers, PhysicalKey.None, null);
            Pump();
        }

        public void OpenSettings()
        {
            Click(Text("Options"));
            PumpUntil(() => ViewModel.IsSettingsVisible);
            Settle();
        }

        public Button OptionsButton(string label) =>
            All<Button>(button => IsInsideSettings(button) &&
                                  button.GetVisualDescendants().OfType<TextBlock>().Any(block => block.Text == label)).First();

        public Button SectionButton(string section) =>
            All<Button>(button => button.Classes.Contains("options-tab") &&
                                  Avalonia.Automation.AutomationProperties.GetName(button) == section).First();

        public void ResizeBelowTheMinimum(int width, int height)
        {
            Window.MinWidth = 0;
            Window.MinHeight = 0;
            Window.Width = width;
            Window.Height = height;
            Pump();
            Settle();
        }

        public void SelectSection(string section)
        {
            Click(SectionButton(section));
            Assert.Equal(section, ViewModel.SelectedOptionsSection);
        }
    }
}

namespace Codec.Tests.Ui
{
    /// <summary>A library built to hurt: long names, other scripts, missing art, a mix of states.</summary>
    internal static class StressLibrary
    {
        private static readonly string[] Names =
        [
            "Hades", "Celeste", "Pokémon Legends: Arceus", "日本語のゲーム", "Ünïcödé Quest",
            "The Elder Scrolls V: Skyrim Special Edition - Anniversary Upgrade Collector's Bundle",
            "A", "Half-Life 2: Episode Two", "Sid Meier's Civilization VI Platinum Edition",
            "STAR WARS Jedi: Fallen Order™ Deluxe Edition", "100% Orange Juice", "Ōkami HD"
        ];

        private static string[] Covers()
        {
            string[] paths = new string[6];
            for (int index = 0; index < paths.Length; index++)
            {
                string path = Path.Combine(AppDataPaths.Root, $"stress-cover-{index}.png");
                if (!File.Exists(path))
                {
                    if (index == paths.Length - 1)
                    {
                        File.WriteAllBytes(path, [0]);
                    }
                    else
                    {
                        using var bitmap = new System.Drawing.Bitmap(300, 450);
                        using var graphics = System.Drawing.Graphics.FromImage(bitmap);
                        graphics.Clear(System.Drawing.Color.FromArgb(255, 40 + index * 30, 90, 160 - index * 20));
                        bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
                paths[index] = path;
            }
            return paths;
        }

        public static IEnumerable<Codec.Models.Game> Games(int count)
        {
            string[] covers = Covers();
            for (int index = 0; index < count; index++)
            {
                yield return new Codec.Models.Game
                {
                    LibraryCapsuleCache = covers[index % covers.Length],
                    Name = $"{Names[index % Names.Length]}{(index >= Names.Length ? " " + index : "")}",
                    IsInstalled = index % 3 != 0,
                    Executable = $"C:\\Games\\g{index}\\g{index}.exe",
                    IsFavorite = index % 7 == 0
                };
            }
        }
    }
}
