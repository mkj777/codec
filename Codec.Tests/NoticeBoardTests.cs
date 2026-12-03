using Codec.Notices;
using Xunit;

namespace Codec.Tests
{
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
    }
}
