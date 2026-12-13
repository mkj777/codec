using Codec.Notices;
using Xunit;

namespace Codec.Tests
{
    [Trait("Story", "US-090")]
    public sealed class NoticeBoardTests
    {
        private static readonly TimeSpan AutoHide = TimeSpan.FromSeconds(4);
        private static readonly TimeSpan Leave = TimeSpan.FromMilliseconds(260);

        /// <summary>
        /// Stands in for the view model: a set of active notices in order of importance, and
        /// dismissal that clears only the one it is asked to, then hands the board the rest.
        /// </summary>
        private sealed class Harness
        {
            private readonly List<NoticeSpec> _active = new();

            public Harness(int capacity = NoticeBoard.DefaultCapacity)
            {
                Board = new NoticeBoard(Clock, Clear, capacity, AutoHide, Leave);
            }

            public FakeScheduler Clock { get; } = new();

            public NoticeBoard Board { get; }

            public List<string> Cleared { get; } = new();

            public void Set(params NoticeSpec[] importanceOrder)
            {
                _active.Clear();
                _active.AddRange(importanceOrder);
                Board.Update(_active);
            }

            private void Clear(string id)
            {
                Cleared.Add(id);
                _active.RemoveAll(spec => spec.Id == id);
                Board.Update(_active);
            }

            public string[] ShownIds() => Board.Shown.Select(item => item.Id).ToArray();
        }

        private sealed class FakeScheduler : INoticeScheduler
        {
            private readonly List<Entry> _entries = new();
            private TimeSpan _now;

            public IDisposable Schedule(TimeSpan delay, Action action)
            {
                var entry = new Entry(_now + delay, action);
                _entries.Add(entry);
                return entry;
            }

            public void Advance(TimeSpan by)
            {
                TimeSpan target = _now + by;
                while (true)
                {
                    Entry? next = _entries
                        .Where(entry => !entry.Cancelled && entry.Due <= target)
                        .OrderBy(entry => entry.Due)
                        .FirstOrDefault();
                    if (next == null)
                        break;

                    _entries.Remove(next);
                    _now = next.Due;
                    next.Action();
                }

                _now = target;
            }

            private sealed class Entry(TimeSpan due, Action action) : IDisposable
            {
                public TimeSpan Due { get; } = due;
                public Action Action { get; } = action;
                public bool Cancelled { get; private set; }
                public void Dispose() => Cancelled = true;
            }
        }

        private static NoticeSpec Result(string id) => NoticeSpec.Result(id, NoticeKind.Done, id);

        private static NoticeSpec Standing(string id) => NoticeSpec.Standing(id, NoticeKind.Warning, id);

        private static NoticeSpec Working(string id, double? progress = null) => NoticeSpec.Working(id, id, progress);

        [Fact]
        public void MoreThanTheCap_ShowsTheMostImportant()
        {
            var harness = new Harness(capacity: 3);

            harness.Set(Standing("a"), Standing("b"), Standing("c"), Standing("d"));

            Assert.Equal(["a", "b", "c"], harness.ShownIds());
        }

        [Fact]
        public void AWaitingNotice_TakesTheFreedSlot()
        {
            var harness = new Harness(capacity: 2);
            harness.Set(Standing("a"), Standing("b"), Standing("c"));

            harness.Board.Dismiss("a");

            Assert.Equal(["b", "c"], harness.ShownIds());
        }

        [Fact]
        public void AMoreImportantArrival_PushesTheLeastImportantBackToWaiting()
        {
            var harness = new Harness(capacity: 2);
            harness.Set(Standing("b"), Standing("c"));

            harness.Set(Standing("a"), Standing("b"), Standing("c"));

            Assert.Equal(["b", "a"], harness.ShownIds());
        }

        [Fact]
        public void Cards_StayInArrivalOrder_OldestFirst()
        {
            var harness = new Harness();
            harness.Set(Standing("low"));

            harness.Set(Standing("high"), Standing("low"));

            // Importance picks which cards show; arrival decides where they sit.
            Assert.Equal(["low", "high"], harness.ShownIds());
        }

        [Fact]
        public void Dismiss_ClearsOnlyItsOwnNotice()
        {
            var harness = new Harness();
            harness.Set(Standing("a"), Standing("b"), Result("c"));

            harness.Board.Dismiss("b");

            Assert.Equal(["b"], harness.Cleared);
            Assert.Equal(["a", "c"], harness.ShownIds());
        }

        [Fact]
        public void AFinishedNotice_HidesAfterItsDelay()
        {
            var harness = new Harness();
            harness.Set(Result("done"));

            harness.Clock.Advance(AutoHide - TimeSpan.FromMilliseconds(1));
            Assert.Equal(["done"], harness.ShownIds());

            harness.Clock.Advance(TimeSpan.FromMilliseconds(1));
            Assert.Equal(["done"], harness.Cleared);
            Assert.Empty(harness.ShownIds());
        }

        [Fact]
        public void StandingAndWorkingNotices_NeverHideByThemselves()
        {
            var harness = new Harness();
            harness.Set(Standing("warning"), Working("scan"));

            harness.Clock.Advance(TimeSpan.FromMinutes(5));

            Assert.Empty(harness.Cleared);
            Assert.Equal(["warning", "scan"], harness.ShownIds());
        }

        [Fact]
        public void WorkingNotices_CannotBeClosed()
        {
            var harness = new Harness();

            harness.Set(Working("scan"), Result("done"));

            NoticeItem[] items = harness.Board.Shown.ToArray();
            Assert.False(items[0].IsDismissible);
            Assert.True(items[1].IsDismissible);
        }

        [Fact]
        public void AWaitingFinishedNotice_StartsItsClockOnlyOnceShown()
        {
            var harness = new Harness(capacity: 1);
            harness.Set(Standing("first"), Result("waiting"));

            harness.Clock.Advance(TimeSpan.FromSeconds(10));
            Assert.Empty(harness.Cleared);

            harness.Board.Dismiss("first");
            harness.Clock.Advance(AutoHide);

            Assert.Equal(["first", "waiting"], harness.Cleared);
        }

        [Fact]
        public void ChangingText_RestartsTheClock()
        {
            var harness = new Harness();
            harness.Set(NoticeSpec.Result("scan", NoticeKind.Done, "Scan complete"));
            harness.Clock.Advance(TimeSpan.FromSeconds(3));

            harness.Set(NoticeSpec.Result("scan", NoticeKind.Warning, "Scan incomplete"));
            harness.Clock.Advance(TimeSpan.FromSeconds(3));

            Assert.Empty(harness.Cleared);
            harness.Clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(["scan"], harness.Cleared);
        }

        [Fact]
        public void Renew_GivesTheSameNoticeItsFullTimeAgain()
        {
            var harness = new Harness();
            harness.Set(Result("toast"));
            harness.Clock.Advance(TimeSpan.FromSeconds(3));

            harness.Board.Renew("toast");
            harness.Clock.Advance(TimeSpan.FromSeconds(3));

            Assert.Empty(harness.Cleared);
            harness.Clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(["toast"], harness.Cleared);
        }

        [Fact]
        public void ProgressMoving_UpdatesTheSameCard()
        {
            var harness = new Harness();
            harness.Set(Working("sync", 10));
            NoticeItem card = harness.Board.Items.Single();

            harness.Set(Working("sync", 55));

            Assert.Same(card, harness.Board.Items.Single());
            Assert.Equal(55, card.Progress);
            Assert.False(card.IsIndeterminate);
        }

        [Fact]
        public void WorkWithoutAPercentage_IsIndeterminate()
        {
            var harness = new Harness();

            harness.Set(Working("check"));

            Assert.True(harness.Board.Items.Single().IsIndeterminate);
        }

        [Fact]
        public void ACardThatWasBusy_KeepsItsProgressRoomWhenItsWorkEnds()
        {
            var harness = new Harness();
            harness.Set(Working("update"));

            harness.Set(NoticeSpec.Standing("update", NoticeKind.Error, "Update failed"));

            NoticeItem card = harness.Board.Items.Single();
            Assert.False(card.IsBusy);
            Assert.True(card.HasProgressTrack);
        }

        [Fact]
        public void ALeavingCard_StaysForItsExit_ThenGoes()
        {
            var harness = new Harness();
            harness.Set(Standing("a"));

            harness.Set();

            NoticeItem card = harness.Board.Items.Single();
            Assert.False(card.IsShown);

            harness.Clock.Advance(Leave);
            Assert.Empty(harness.Board.Items);
        }

        [Fact]
        public void ACardComingBackMidExit_IsKept()
        {
            var harness = new Harness();
            harness.Set(Standing("a"));
            NoticeItem card = harness.Board.Items.Single();
            harness.Set();

            harness.Set(Standing("a"));
            harness.Clock.Advance(Leave);

            Assert.Same(card, harness.Board.Items.Single());
            Assert.True(card.IsShown);
        }

        private static readonly NoticeDetailItem[] TwoProblems =
        [
            new("Alpha", "Artwork could not be downloaded"),
            new("Beta", "This game could not be read"),
        ];

        private static NoticeSpec IncompleteScan(IReadOnlyList<NoticeDetailItem> problems) =>
            ScanResultNotice.WithProblems(NoticeSpec.Result("scan-result", NoticeKind.Warning, "Scan incomplete"), problems);

        [Fact]
        public void AResultWithProblems_StaysUntilClosed_AndCarriesTheList()
        {
            var harness = new Harness();
            harness.Set(IncompleteScan(TwoProblems));

            harness.Clock.Advance(AutoHide * 3);

            NoticeItem card = harness.Board.Shown.Single();
            Assert.Empty(harness.Cleared);
            Assert.True(card.IsDismissible);
            Assert.Equal("Scan incomplete", card.Text);
            Assert.Equal("2 games could not be added", card.Detail);
            Assert.Equal(TwoProblems, card.Items);
            Assert.True(card.HasItems);
        }

        [Fact]
        public void AResultWithoutProblems_IsLeftAsItWas()
        {
            NoticeSpec plain = NoticeSpec.Result("scan-result", NoticeKind.Warning, "Scan incomplete");

            NoticeSpec spec = ScanResultNotice.WithProblems(plain, []);

            Assert.Same(plain, spec);
            Assert.True(spec.AutoHides);
            Assert.Empty(spec.Items);
        }

        [Fact]
        public void TheCount_ReadsInTheSingularForOne()
        {
            Assert.Equal("1 game could not be added", ScanResultNotice.CountText(1));
            Assert.Equal("3 games could not be added", ScanResultNotice.CountText(3));
        }

        [Fact]
        public void ACardWithRows_OpensOnlyWhenToggled_AndClosesWhenTheRowsGo()
        {
            var harness = new Harness();
            harness.Set(IncompleteScan(TwoProblems));
            NoticeItem card = harness.Board.Shown.Single();

            Assert.False(card.IsExpanded);
            card.ToggleExpandedCommand.Execute(null);
            Assert.True(card.IsExpanded);

            // The same rows again must not rebuild or close the open list.
            IReadOnlyList<NoticeDetailItem> rows = card.Items;
            harness.Set(IncompleteScan(TwoProblems.ToArray()));
            Assert.Same(rows, card.Items);
            Assert.True(card.IsExpanded);

            harness.Set(NoticeSpec.Standing("scan-result", NoticeKind.Warning, "Scan incomplete"));
            Assert.False(card.HasItems);
            Assert.False(card.IsExpanded);
        }

        [Fact]
        public void ACardWithoutRows_CannotBeOpened()
        {
            var harness = new Harness();
            harness.Set(Standing("a"));
            NoticeItem card = harness.Board.Shown.Single();

            card.ToggleExpandedCommand.Execute(null);

            Assert.False(card.IsExpanded);
        }

        [Fact]
        public void TheScanResultLine_SaysNothingAddedPlainly()
        {
            Assert.Equal("No new games added", ScanResultNotice.AddedText(0));
            Assert.Equal("1 game added", ScanResultNotice.AddedText(1));
            Assert.Equal("14 games added", ScanResultNotice.AddedText(14));
        }

        [Fact]
        public void TheImportCounts_HideProcessingAtZeroButAlwaysShowAdded()
        {
            Assert.Equal([new NoticeCount(NoticeCountKind.Added, 0)], NoticeCount.ForImport(0, 0));
            Assert.Equal(
                [new NoticeCount(NoticeCountKind.Added, 14), new NoticeCount(NoticeCountKind.Processing, 37)],
                NoticeCount.ForImport(14, 37));
        }

        [Fact]
        public void ChangingCounts_UpdateTheSameCard_WithoutLeavingOrReturning()
        {
            var harness = new Harness();
            harness.Set(NoticeSpec.Working("import", "Adding games", 10, counts: NoticeCount.ForImport(1, 5)));
            NoticeItem card = harness.Board.Shown.Single();
            Assert.True(card.HasCounts);

            harness.Set(NoticeSpec.Working("import", "Adding games", 10, counts: NoticeCount.ForImport(4, 2)));

            Assert.Same(card, harness.Board.Items.Single());
            Assert.True(card.IsShown);
            Assert.Equal(NoticeCount.ForImport(4, 2), card.Counts);

            harness.Set(NoticeSpec.Working("import", "Adding games", 10, counts: NoticeCount.ForImport(6, 0)));
            Assert.Same(card, harness.Board.Items.Single());
            Assert.Single(card.Counts);
        }
    }
}
