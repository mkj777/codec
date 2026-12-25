using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Media;
using Avalonia.VisualTree;
using Codec.Tests.Prd;
using Xunit;

namespace Codec.Tests.Ui
{
    [Collection(AppDataCollection.Name)]
    [Trait("Category", "Layout")]
    public sealed class LayoutTests
    {
        private static readonly double[] TypeScale = [56, 48, 42, 28, 26, 24, 21, 18, 16, 15, 14.5, 13.5, 13, 12.5, 12];
        private static readonly int[] Weights = [500, 600, 700];

        public static TheoryData<int, int> Sizes => new() { { 980, 620 }, { 1920, 1080 } };

        private static void Check(List<string> violations, string what)
        {
            Assert.True(violations.Count == 0, $"{what}: {violations.Count} violation(s)\n  " + string.Join("\n  ", violations.Take(12)));
        }

        private static string Describe(Visual visual) =>
            visual is Control { Name: { Length: > 0 } name } ? name : visual.GetType().Name;

        [Theory, MemberData(nameof(Sizes))]
        [Trait("Story", "US-120")]
        public void Typography_EveryText_UsesTheScale_TheWeights_AndNunito(int width, int height) =>
            Screen.Run(screen =>
            {
                var violations = new List<string>();
                foreach (TextBlock text in screen.All<TextBlock>(block => !string.IsNullOrWhiteSpace(block.Text)))
                {
                    string label = $"'{text.Text![..Math.Min(24, text.Text.Length)]}' in {Describe(text)}";
                    if (!TypeScale.Contains(text.FontSize))
                        violations.Add($"{label}: size {text.FontSize} is not on the scale {string.Join("/", TypeScale)}");
                    if (!Weights.Contains((int)text.FontWeight))
                        violations.Add($"{label}: weight {(int)text.FontWeight} is not 500, 600 or 700");
                    if (!text.FontFamily.Name.Contains("Nunito", StringComparison.OrdinalIgnoreCase))
                        violations.Add($"{label}: font {text.FontFamily.Name} is not Nunito");
                }
                Check(violations, $"Typography at {width}x{height}");
            }, width: width, height: height, games: 60);

        [Theory, MemberData(nameof(Sizes))]
        [Trait("Story", "US-010")]
        public void Spacing_TheShelfKeepsItsInset_AndEqualGutters(int width, int height) =>
            Screen.Run(screen =>
            {
                var covers = screen.All<Border>(border => border.Classes.Contains("cover"))
                    .Select(cover => screen.BoundsOf(cover)).OrderBy(r => r.Y).ThenBy(r => r.X).ToList();
                Assert.True(covers.Count > 3, $"only {covers.Count} covers rendered at {width}x{height}");
                double railRight = screen.BoundsOf(screen.Named<Border>("Sidebar")).Right;
                double left = covers.Min(r => r.X) - railRight;
                double right = width - covers.Max(r => r.Right);
                var violations = new List<string>();
                if (Math.Abs(left - 32) > 2) violations.Add($"left inset is {left:0.#}, the system says 32");
                if (right < 32 - 2) violations.Add($"right inset is {right:0.#}, the system says at least 32");
                var rows = covers.GroupBy(r => Math.Round(r.Y)).OrderBy(g => g.Key).Select(g => g.OrderBy(r => r.X).ToList()).ToList();
                var gaps = rows.SelectMany(row => row.Zip(row.Skip(1), (a, b) => b.X - a.Right)).ToList();
                if (gaps.Count > 0 && gaps.Max() - gaps.Min() > 1.5)
                    violations.Add($"horizontal gutters differ: {gaps.Min():0.#} to {gaps.Max():0.#}");
                var vertical = rows.Zip(rows.Skip(1), (a, b) => b[0].Y - a[0].Bottom).ToList();
                if (vertical.Count > 0 && vertical.Max() - vertical.Min() > 1.5)
                    violations.Add($"vertical gutters differ: {vertical.Min():0.#} to {vertical.Max():0.#}");
                if (gaps.Count > 0 && vertical.Count > 0 && Math.Abs(gaps.Average() - vertical.Average()) > 2)
                    violations.Add($"horizontal gutter {gaps.Average():0.#} and vertical gutter {vertical.Average():0.#} differ");
                Check(violations, $"Shelf spacing at {width}x{height}");
            }, width: width, height: height, games: 60);

        [Theory, MemberData(nameof(Sizes))]
        [Trait("Story", "US-021")]
        public void Spacing_TheRail_HasEqualRowsAndGaps_AndItsStatedWidth(int width, int height) =>
            Screen.Run(screen =>
            {
                var violations = new List<string>();
                double railWidth = screen.Named<Border>("Sidebar").Bounds.Width;
                if (Math.Abs(railWidth - 240) > 1.5) violations.Add($"rail is {railWidth:0.#} wide, the system says 240");
                var rows = screen.All<ListBoxItem>().Select(item => screen.BoundsOf(item)).OrderBy(r => r.Y).ToList();
                Assert.True(rows.Count > 3, $"only {rows.Count} rail rows rendered");
                if (rows.Max(r => r.Height) - rows.Min(r => r.Height) > 1)
                    violations.Add($"rail row heights differ: {rows.Min(r => r.Height):0.#} to {rows.Max(r => r.Height):0.#}");
                var gaps = rows.Zip(rows.Skip(1), (a, b) => b.Y - a.Bottom).ToList();
                if (gaps.Max() - gaps.Min() > 1) violations.Add($"rail row gaps differ: {gaps.Min():0.#} to {gaps.Max():0.#}");
                if (rows.Max(r => r.X) - rows.Min(r => r.X) > 1) violations.Add("rail rows do not share one left edge");
                var rail = screen.Named<Border>("Sidebar");
                foreach (string label in new[] { "Add", "Scan", "Add games", "Scan for games" })
                {
                    if (screen.All<Button>(button => rail.IsVisualAncestorOf(button) && button.GetVisualDescendants().OfType<TextBlock>().Any(block => block.Text == label)).Any())
                        violations.Add($"the rail still holds '{label}'");
                }
                var options = screen.All<Button>(button => button.Classes.Contains("rail-settings")).Single();
                Rect foot = screen.BoundsOf(options);
                if (!options.GetVisualDescendants().OfType<TextBlock>().Any(block => block.Text == "Options")) violations.Add("the rail entry is not called Options");
                if (Math.Abs(foot.Bottom - screen.BoundsOf(rail).Bottom) > 1.5) violations.Add($"Options ends at {foot.Bottom:0.#}, not at the rail's foot {screen.BoundsOf(rail).Bottom:0.#}");
                if (rows.Max(r => r.Bottom) > foot.Top) violations.Add("the list runs into the Options entry");
                Check(violations, $"Rail at {width}x{height}");
            }, width: width, height: height, games: 60);

        [Theory, MemberData(nameof(Sizes))]
        [Trait("Story", "US-080")]
        public void Layout_TheCaptionStrip_IsAsStated(int width, int height) =>
            Screen.Run(screen =>
            {
                var violations = new List<string>();
                var buttons = screen.All<Button>(b => b.Classes.Contains("chrome")).ToList();
                if (buttons.Count != 3) violations.Add($"{buttons.Count} caption buttons found, expected 3");
                foreach (Button button in buttons)
                {
                    Rect r = screen.BoundsOf(button);
                    if (Math.Abs(r.Width - 46) > 0.5 || Math.Abs(r.Height - 36) > 0.5)
                        violations.Add($"{button.GetValue(Avalonia.Automation.AutomationProperties.NameProperty)} is {r.Width:0.#}x{r.Height:0.#}, the system says 46x36");
                    if (r.Y > 0.5) violations.Add($"{button.GetValue(Avalonia.Automation.AutomationProperties.NameProperty)} sits at y {r.Y:0.#}, not flush with the top");
                }
                if (buttons.Count > 0 && Math.Abs(buttons.Max(b => screen.BoundsOf(b).Right) - width) > 0.5)
                    violations.Add("the last caption button is not flush with the right edge");
                Check(violations, $"Caption strip at {width}x{height}");
            }, width: width, height: height, games: 60);

        [Theory, MemberData(nameof(Sizes))]
        [Trait("Story", "US-070")]
        public void Layout_Options_StaysInsideTheWindow_ScrollsItsContent_AndAlignsItsRows(int width, int height) =>
            Screen.Run(screen =>
            {
                screen.OpenSettings();
                var violations = new List<string>();
                string[] sections = ["Library", "Steam", "App"];
                double? labelSize = null;
                foreach (string section in sections)
                {
                    screen.SelectSection(section);
                    Rect surface = screen.BoundsOf(screen.Surface);
                    if (Math.Abs(surface.Width - 440) > 1) violations.Add($"{section}: surface is {surface.Width:0.#} wide, the system says 440");
                    if (surface.Left < 0 || surface.Top < 0 || surface.Right > width || surface.Bottom > height)
                        violations.Add($"{section}: surface {surface} leaves the {width}x{height} window");

                    var rows = screen.All<Border>(b => b.Classes.Contains("setting-row") && screen.IsInsideSettings(b)).ToList();
                    var actions = screen.All<Button>(b => b.Classes.Contains("setting-action") && !b.Classes.Contains("disclosure") && screen.IsInsideSettings(b)).ToList();
                    var texts = rows.Cast<Control>().Concat(actions)
                        .Select(row => row.GetVisualDescendants().OfType<TextBlock>().First(t => t.Classes.Contains("setting-label")))
                        .Select(t => screen.BoundsOf(t).X).ToList();
                    if (texts.Count > 0 && texts.Max() - texts.Min() > 1) violations.Add($"{section}: row labels start at {texts.Min():0.#} to {texts.Max():0.#}, not one x");
                    var switches = screen.All<ToggleSwitch>(t => screen.IsInsideSettings(t)).Select(t => screen.BoundsOf(t).Right).ToList();
                    if (switches.Count > 1 && switches.Max() - switches.Min() > 1) violations.Add($"{section}: toggles end at {switches.Min():0.#} to {switches.Max():0.#}, not one x");

                    var plain = rows.Cast<Control>().Concat(actions)
                        .Where(r => !r.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Classes.Contains("caption")))
                        .Select(r => r.Bounds.Height).ToList();
                    if (plain.Count > 1 && plain.Max() - plain.Min() > 0.5) violations.Add($"{section}: rows without a caption differ in height: {plain.Min():0.#} to {plain.Max():0.#}");

                    ScrollViewer scroller = screen.Named<ScrollViewer>("SectionScroller");
                    Rect view = screen.BoundsOf(scroller);
                    if (view.Bottom > surface.Bottom + 0.5) violations.Add($"{section}: the content area ends at {view.Bottom:0.#}, below the surface at {surface.Bottom:0.#}");

                    double size = screen.All<TextBlock>(t => t.Classes.Contains("setting-label") && screen.IsInsideSettings(t)).First().FontSize;
                    labelSize ??= size;
                    if (size != labelSize) violations.Add($"{section}: label size {size} differs from {labelSize}");
                }
                Check(violations, $"Options at {width}x{height}");
            }, width: width, height: height, games: 60);

        [Fact]
        [Trait("Story", "US-070")]
        public void Layout_Options_TextKeepsItsSize_WhileTheSurfaceFollowsTheWindowHeight()
        {
            double[] sizes = new double[2];
            double[] heights = new double[2];
            int index = 0;
            foreach (int height in new[] { 1080, 440 })
            {
                int slot = index++;
                Screen.Run(screen =>
                {
                    screen.ResizeBelowTheMinimum(980, height);
                    screen.OpenSettings();
                    screen.SelectSection("App");
                    sizes[slot] = screen.All<TextBlock>(t => t.Text == "Scan on startup").First().FontSize;
                    Rect surface = screen.BoundsOf(screen.Surface);
                    heights[slot] = surface.Height;
                    Assert.True(surface.Top >= 0 && surface.Bottom <= height, $"surface {surface} leaves the window of height {height}");
                });
            }

            Assert.Equal(sizes[0], sizes[1]);
            Assert.True(heights[1] < heights[0], $"the surface did not shrink with the window: {heights[0]} then {heights[1]}");
        }

        [Fact]
        [Trait("Story", "US-070")]
        public void Layout_Options_ScrollsInsteadOfOverflowing_WhenTheWindowIsShort()
        {
            Screen.Run(screen =>
            {
                screen.ResizeBelowTheMinimum(980, 400);
                screen.OpenSettings();
                screen.SelectSection("App");
                ScrollViewer scroller = screen.Named<ScrollViewer>("SectionScroller");
                Assert.True(scroller.Extent.Height > scroller.Viewport.Height, $"extent {scroller.Extent.Height} fits viewport {scroller.Viewport.Height}; nothing to scroll");
                Rect surface = screen.BoundsOf(screen.Surface);
                Assert.True(surface.Top >= 0 && surface.Bottom <= 400);
            });
        }

        [Theory, MemberData(nameof(Sizes))]
        [Trait("Story", "US-010")]
        [Trait("QA", "UI-002")]
        [Trait("QA", "UI-005")]
        [Trait("QA", "UI-006")]
        public void Layout_NothingOverlaps_AndEveryCentreHitsItsOwnControl(int width, int height) =>
            Screen.Run(screen =>
            {
                var violations = new List<string>();
                var covers = screen.All<Border>(b => b.Classes.Contains("cover")).Select(c => (c, r: screen.BoundsOf(c))).ToList();
                for (int i = 0; i < covers.Count; i++)
                    for (int j = i + 1; j < covers.Count; j++)
                    {
                        Rect overlap = covers[i].r.Intersect(covers[j].r);
                        if (overlap.Width > 0.5 && overlap.Height > 0.5) violations.Add($"covers {i} and {j} overlap by {overlap.Width:0.#}x{overlap.Height:0.#}");
                    }
                foreach (ListBoxItem item in screen.All<ListBoxItem>().Take(6))
                {
                    Point centre = screen.BoundsOf(item).Center;
                    Visual? hit = screen.Window.GetVisualAt(centre);
                    if (hit is null || !hit.GetSelfAndVisualAncestors().Contains(item))
                        violations.Add($"the centre {centre} of a rail row hits {hit?.GetType().Name ?? "nothing"}");
                }
                Check(violations, $"Overlap and hit testing at {width}x{height}");
            }, width: width, height: height, games: 60);

        [Fact]
        [Trait("Story", "US-001")]
        public void Timing_OptionsOpens_WithinAGenerousBudget() =>
            Screen.Run(screen =>
            {
                Point point = screen.BoundsOf(screen.Text("Options")).Center;
                screen.Window.MouseMove(point);
                var watch = Stopwatch.StartNew();
                screen.Window.MouseDown(point, Avalonia.Input.MouseButton.Left);
                screen.Window.MouseUp(point, Avalonia.Input.MouseButton.Left);
                bool open = screen.PumpUntil(() => screen.ViewModel.IsSettingsVisible && screen.Surface.Bounds.Width > 0, 2000);
                Assert.True(open, "Options never appeared within 2 s");
                Assert.True(watch.ElapsedMilliseconds <= 700 * Screen.Patience, $"Options took {watch.ElapsedMilliseconds} ms to show; the reveal is 220 ms, the budget is 700 ms");
            }, games: 60);

        [Fact]
        [Trait("Story", "US-030")]
        public void Timing_ClickingACover_OpensDetailsWithinAGenerousBudget() =>
            Screen.Run(screen =>
            {
                var hit = screen.All<Button>(b => b.Classes.Contains("cover-hitbox")).First();
                Point point = screen.BoundsOf(hit).Center;
                screen.Window.MouseMove(point);
                var watch = Stopwatch.StartNew();
                screen.Window.MouseDown(point, Avalonia.Input.MouseButton.Left);
                screen.Window.MouseUp(point, Avalonia.Input.MouseButton.Left);
                bool open = screen.PumpUntil(() => screen.ViewModel.IsDetailsVisible, 2000);
                Assert.True(open, "Details never opened after clicking a cover");
                Assert.True(watch.ElapsedMilliseconds <= 600 * Screen.Patience, $"Details took {watch.ElapsedMilliseconds} ms to open, the budget is 600 ms");
            }, games: 60);
    }
}
