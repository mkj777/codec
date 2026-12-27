using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Headless;
using Avalonia.VisualTree;
using Codec.Tests.Prd;
using Xunit;

namespace Codec.Tests.Ui
{
    [Collection(AppDataCollection.Name)]
    public sealed class QaUiTests
    {
        private static string FocusedName(Screen screen) =>
            screen.Focused is Control control ? $"{control.GetType().Name}{(control.Name is { Length: > 0 } n ? " " + n : "")} [{string.Join(' ', control.Classes)}]" : "nothing";

        [Fact]
        [Trait("Story", "US-124")]
        [Trait("QA", "UI-010")]
        public void Escape_InTheSearchBox_ClearsFirst_ThenLeavesTheField() =>
            Screen.Run(screen =>
            {
                TextBox search = screen.Named<TextBox>("SearchBox");
                search.Focus();
                screen.Pump();
                search.Text = "hel";
                screen.Pump();

                screen.Press(Key.Escape);
                Assert.True(string.IsNullOrEmpty(search.Text), $"the first Escape left '{search.Text}' in the search box");
                Assert.True(ReferenceEquals(screen.Focused, search), $"the first Escape moved focus to {FocusedName(screen)}; it should only clear");

                screen.Press(Key.Escape);
                Assert.False(ReferenceEquals(screen.Focused, search), "the second Escape left focus in the search box");
            }, games: 60);

        [Fact]
        [Trait("Story", "US-124")]
        [Trait("QA", "UI-010")]
        public void Tab_ReachesTheRailRows_AndTheCovers() =>
            Screen.Run(screen =>
            {
                var seen = new List<string>();
                for (int step = 0; step < 40; step++)
                {
                    screen.Press(Key.Tab);
                    seen.Add(FocusedName(screen));
                }
                Assert.True(seen.Any(s => s.StartsWith("ListBoxItem")), "Tab never reached a rail row in 40 presses. Visited: " + string.Join(" | ", seen.Distinct().Take(8)));
                Assert.True(seen.Any(s => s.Contains("cover-hitbox")), "Tab never reached a cover in 40 presses. Visited: " + string.Join(" | ", seen.Distinct().Take(8)));
            }, games: 60);

        [Fact]
        [Trait("Story", "US-124")]
        [Trait("QA", "UI-010")]
        public void ArrowDown_StepsThroughTheRailRows() =>
            Screen.Run(screen =>
            {
                var rows = screen.All<ListBoxItem>().OrderBy(item => screen.BoundsOf(item).Y).ToList();
                rows[0].Focus(NavigationMethod.Tab);
                screen.Pump();
                screen.Press(Key.Down);
                Assert.True(ReferenceEquals(screen.Focused, rows[1]), $"Down from the first rail row moved focus to {FocusedName(screen)}, not the second row");
                screen.Press(Key.Up);
                Assert.True(ReferenceEquals(screen.Focused, rows[0]), $"Up moved focus to {FocusedName(screen)}, not back to the first row");
            }, games: 60);

        [Fact]
        [Trait("Story", "US-124")]
        [Trait("QA", "UI-010")]
        public void ArrowKeys_MoveBetweenCovers() =>
            Screen.Run(screen =>
            {
                var covers = screen.All<Button>(b => b.Classes.Contains("cover-hitbox")).OrderBy(b => screen.BoundsOf(b).Y).ThenBy(b => screen.BoundsOf(b).X).ToList();
                covers[0].Focus(NavigationMethod.Tab);
                screen.Pump();
                screen.Press(Key.Right);
                Assert.True(ReferenceEquals(screen.Focused, covers[1]), $"Right from the first cover moved focus to {FocusedName(screen)}");
                screen.Press(Key.Left);
                Assert.True(ReferenceEquals(screen.Focused, covers[0]), $"Left moved focus to {FocusedName(screen)}, not back to the first cover");
            }, games: 60);

        [Fact]
        [Trait("Story", "US-124")]
        [Trait("QA", "UI-010")]
        public void ShiftF10_OnAFocusedCover_OpensTheGameMenu() =>
            Screen.Run(screen =>
            {
                Button cover = screen.All<Button>(b => b.Classes.Contains("cover-hitbox")).First();
                cover.Focus(NavigationMethod.Tab);
                screen.Pump();
                screen.Press(Key.F10, RawInputModifiers.Shift);
                Assert.True(screen.Named<Popup>("GameMenu").IsOpen, $"Shift+F10 with {FocusedName(screen)} focused did not open the game menu");
            }, games: 60);

        [Fact]
        [Trait("Story", "US-124")]
        [Trait("QA", "UI-010")]
        public void KeyboardFocus_ShowsARing_ButAClickDoesNot() =>
            Screen.Run(screen =>
            {
                ListBoxItem row = screen.All<ListBoxItem>().First();
                row.Focus(NavigationMethod.Tab);
                screen.Pump();
                Assert.True(row.Classes.Contains(":focus-visible") || ((IPseudoClasses)row.Classes).Contains(":focus-visible"), "a rail row focused by keyboard is not :focus-visible");

                ListBoxItem other = screen.All<ListBoxItem>().Skip(2).First();
                screen.Click(other);
                Assert.False(((IPseudoClasses)other.Classes).Contains(":focus-visible"), "a rail row focused by a mouse click shows the keyboard focus ring");
            }, games: 60);

        [Fact]
        [Trait("Story", "US-040")]
        [Trait("QA", "LIB-009")]
        public void Play_OnAGameWhoseFileIsGone_SaysItCouldNotStart() =>
            Screen.Run(screen =>
            {
                Button cover = screen.All<Button>(b => b.Classes.Contains("cover-hitbox")).First();
                screen.Click(cover);
                Assert.True(screen.PumpUntil(() => screen.ViewModel.IsDetailsVisible, 3000), "details did not open");
                Button play = screen.All<Button>(b => b.Classes.Contains("hero-play")).First();
                screen.Click(play);
                bool shown = screen.PumpUntil(() => screen.All<TextBlock>(t => t.Text?.Contains("Couldn't start") == true).Any(), 3000);
                string texts = string.Join(" | ", screen.All<TextBlock>().Select(t => t.Text).Where(t => !string.IsNullOrWhiteSpace(t)).Distinct().Take(15));
                Assert.True(shown, "no 'Couldn't start' notice after pressing Play on a missing file. Visible texts: " + texts);
            }, games: 60);
    }
}
