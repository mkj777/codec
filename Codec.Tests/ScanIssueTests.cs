using System.Collections.Concurrent;
using System.Net.Http;
using Codec.Models;
using Codec.Notices;
using Codec.Services.Importing;
using Codec.Services.Logging;
using Codec.Services.Scanning;
using Xunit;

namespace Codec.Tests
{
    /// <summary>
    /// The games a scan found but could not add: that one of them never stops the others, that
    /// each is recorded with a plain reason, and that only a scan the player started shows them.
    /// Starting a scan opens a scan log, so these share the ScanLogFile collection.
    /// </summary>
    [Collection("ScanLogFile")]
    [Trait("Story", "US-050")]
    public sealed class ScanIssueTests : IDisposable
    {
        private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
        private readonly string _logBaseDirectory;

        public ScanIssueTests()
        {
            _logBaseDirectory = Path.Combine(Path.GetTempPath(), $"codec-issue-tests-{Guid.NewGuid():N}");
            Directory.CreateDirectory(_logBaseDirectory);
            ScanLogFile.SetBaseDirectoryForTests(_logBaseDirectory);
        }

        public void Dispose()
        {
            ScanLogFile.EndSession();
            ScanLogFile.SetBaseDirectoryForTests(null);
            try
            {
                Directory.Delete(_logBaseDirectory, recursive: true);
            }
            catch
            {
                // best effort for temp files
            }
        }

        [Fact]
        public async Task FailedGames_AreRecordedWithTheirReason()
        {
            var scanner = new FakeScanSource((sourceFailed, ct) =>
                FakeScanSource.Yield(Candidates("ok", "art", "gone", "utility", "twin"), ct));
            var pipeline = new FakePipeline(request => request.NameHint switch
            {
                "art" => GameImportResult.Failed("artwork", ImportIssueReason.ArtworkMissing),
                "gone" => GameImportResult.Invalid("exe missing", ImportIssueReason.FilesMissing),
                "utility" => GameImportResult.Invalid("looks like a utility"),
                "twin" => GameImportResult.Duplicate("already there"),
                _ => AddGame(request),
            });
            var (coordinator, snapshots) = Create(pipeline, scanner);
            using (coordinator)
            {
                await RunScanAsync(coordinator);

                var final = snapshots.Last(s => !s.IsActive);
                Assert.Equal(ScanOutcome.Incomplete, final.Outcome);
                Assert.Equal(
                    new[]
                    {
                        new ImportIssue("art", ImportIssueReason.ArtworkMissing),
                        new ImportIssue("gone", ImportIssueReason.FilesMissing),
                    },
                    final.Issues.OrderBy(issue => issue.Name));
            }
        }

        [Fact]
        public async Task AGameThatThrows_DoesNotStopTheOthers()
        {
            var scanner = new FakeScanSource((sourceFailed, ct) => FakeScanSource.Yield(Candidates("a", "bad", "c"), ct));
            var pipeline = new FakePipeline(request =>
                request.NameHint == "bad" ? throw new InvalidOperationException("boom") : AddGame(request));
            var (coordinator, snapshots) = Create(pipeline, scanner);
            using (coordinator)
            {
                await RunScanAsync(coordinator);

                var final = snapshots.Last(s => !s.IsActive);
                Assert.Equal(ScanOutcome.Incomplete, final.Outcome);
                Assert.Equal(2, final.AddedCount);
                Assert.Equal(new[] { new ImportIssue("bad", ImportIssueReason.Unexpected) }, final.Issues);
            }
        }

        [Fact]
        public async Task AGameThatCannotBeQueued_DoesNotStopTheScan()
        {
            var scanner = new FakeScanSource((sourceFailed, ct) => FakeScanSource.Yield(Candidates("first", "b", "c"), ct));
            var pipeline = new FakePipeline(AddGame);
            int snapshotCalls = 0;
            var (coordinator, snapshots) = Create(pipeline, scanner, beforeSnapshot: () =>
            {
                // The first library read belongs to the first candidate's queueing.
                if (Interlocked.Increment(ref snapshotCalls) == 1)
                    throw new IOException("library busy");
            });
            using (coordinator)
            {
                await RunScanAsync(coordinator);

                var final = snapshots.Last(s => !s.IsActive);
                Assert.Equal(ScanOutcome.Incomplete, final.Outcome);
                Assert.Equal(2, final.AddedCount);
                Assert.Equal(new[] { new ImportIssue("first", ImportIssueReason.Unexpected) }, final.Issues);
            }
        }

        [Fact]
        public async Task GamesTheScannerCouldNotRead_BecomeIssues_ButFailedSourcesDoNot()
        {
            FakeScanSource? scanner = null;
            scanner = new FakeScanSource((sourceFailed, ct) => FakeScanSource.Yield(Candidates("a"), ct, beforeYield: () =>
            {
                sourceFailed?.Invoke("Epic Games");
                sourceFailed?.Invoke("Epic Games");
                sourceFailed?.Invoke("Heuristic Scan");
                sourceFailed?.Invoke(GameScanner.GameLookupSourceName);
                scanner!.CandidateFailed?.Invoke(new ImportIssue("Broken Game", ImportIssueReason.Unreadable));
            }));
            var (coordinator, snapshots) = Create(new FakePipeline(AddGame), scanner);
            using (coordinator)
            {
                await RunScanAsync(coordinator);

                var final = snapshots.Last(s => !s.IsActive);
                Assert.Equal(ScanOutcome.Incomplete, final.Outcome);
                // A launcher that could not be read found no games to name; it still makes
                // the scan incomplete.
                Assert.Equal(new[] { new ImportIssue("Broken Game", ImportIssueReason.Unreadable) }, final.Issues);
            }
        }

        [Fact]
        public async Task NextScan_StartsWithoutTheLastOnesIssues()
        {
            int run = 0;
            var scanner = new FakeScanSource((sourceFailed, ct) => FakeScanSource.Yield(Candidates($"g{Interlocked.Increment(ref run)}"), ct));
            var pipeline = new FakePipeline(request =>
                request.NameHint == "g1" ? GameImportResult.Failed("artwork", ImportIssueReason.ArtworkMissing) : AddGame(request));
            var (coordinator, snapshots) = Create(pipeline, scanner);
            using (coordinator)
            {
                await RunScanAsync(coordinator);
                Assert.Single(snapshots.Last(s => !s.IsActive).Issues);

                await RunScanAsync(coordinator);
                var final = snapshots.Last(s => !s.IsActive);
                Assert.Empty(final.Issues);
                Assert.Equal(ScanOutcome.Completed, final.Outcome);
            }
        }

        [Fact]
        public void EveryReason_HasItsOwnPlainLine()
        {
            Assert.Equal("Artwork could not be downloaded. Check your connection and scan again", ImportIssue.Describe(ImportIssueReason.ArtworkMissing));
            Assert.Equal("A file this game needs is missing. Check its folder and scan again", ImportIssue.Describe(ImportIssueReason.FilesMissing));
            Assert.Equal("Could not be checked online. Check your connection and scan again", ImportIssue.Describe(ImportIssueReason.CouldNotCheckOnline));
            Assert.Equal("This game could not be read. Check its folder and scan again", ImportIssue.Describe(ImportIssueReason.Unreadable));
            Assert.Equal("Something went wrong while adding it. Try scanning again", ImportIssue.Describe(ImportIssueReason.Unexpected));
            Assert.Equal("Could not be loaded just now. Sundown tries again by itself in a moment", new ImportIssue("Portal", ImportIssueReason.ArtworkMissing).ReasonTextWithRetry);
            Assert.Equal("A file this game needs is missing. Check its folder and scan again", new ImportIssue("Portal", ImportIssueReason.FilesMissing).ReasonTextWithRetry);

            var lines = Enum.GetValues<ImportIssueReason>().Select(ImportIssue.Describe).ToList();
            Assert.Equal(lines.Count, lines.Distinct().Count());
        }

        [Fact]
        public void AnImportThatThrows_IsToldInPlainWords()
        {
            Assert.Equal(ImportIssueReason.CouldNotCheckOnline, GameImportPipeline.ClassifyFailure(new HttpRequestException("503")));
            Assert.Equal(ImportIssueReason.CouldNotCheckOnline, GameImportPipeline.ClassifyFailure(new TaskCanceledException("timeout")));
            Assert.Equal(ImportIssueReason.Unreadable, GameImportPipeline.ClassifyFailure(new UnauthorizedAccessException()));
            Assert.Equal(ImportIssueReason.Unreadable, GameImportPipeline.ClassifyFailure(new IOException()));
            Assert.Equal(ImportIssueReason.Unexpected, GameImportPipeline.ClassifyFailure(new NullReferenceException()));
        }

        [Fact]
        public void TheName_FallsBackToFolderThenFile()
        {
            Assert.Equal("Hades", LibraryImportCoordinator.DisplayName(" Hades ", @"C:\Games\X", @"C:\Games\X\x.exe"));
            Assert.Equal("Hades II", LibraryImportCoordinator.DisplayName("", @"C:\Games\Hades II\", @"C:\Games\Hades II\h.exe"));
            Assert.Equal("Hades", LibraryImportCoordinator.DisplayName(null, null, @"C:\Hades.exe"));
            Assert.Equal("Unknown game", LibraryImportCoordinator.DisplayName(null, null, null));
        }

        [Fact]
        public void AScanThePlayerStarted_ShowsItsProblems_SortedByName()
        {
            var issues = new[]
            {
                new ImportIssue("Zeta", ImportIssueReason.Unreadable),
                new ImportIssue("alpha", ImportIssueReason.ArtworkMissing),
                new ImportIssue("Zeta", ImportIssueReason.Unreadable),
            };

            var rows = ScanResultNotice.ProblemsToShow(issues, startedByUser: true);

            Assert.Equal(
                new[]
                {
                    new NoticeDetailItem("alpha", "Artwork could not be downloaded. Check your connection and scan again"),
                    new NoticeDetailItem("Zeta", "This game could not be read. Check its folder and scan again"),
                },
                rows);
        }

        [Fact]
        public void TheScanAtAppStart_ShowsNoProblems_AndItsResultStillHidesByItself()
        {
            var issues = new[] { new ImportIssue("Zeta", ImportIssueReason.Unreadable) };

            var rows = ScanResultNotice.ProblemsToShow(issues, startedByUser: false);
            NoticeSpec spec = ScanResultNotice.WithProblems(
                NoticeSpec.Result("scan-result", NoticeKind.Warning, "Scan incomplete"), rows);

            Assert.Empty(rows);
            Assert.Empty(spec.Items);
            Assert.True(spec.AutoHides);
            Assert.Equal(string.Empty, spec.Detail);
        }

        private static async Task RunScanAsync(LibraryImportCoordinator coordinator)
        {
            await coordinator.StartScanAsync();
            await coordinator.WaitForIdleAsync().WaitAsync(Timeout, TestContext.Current.CancellationToken);
        }

        private static (LibraryImportCoordinator Coordinator, ConcurrentQueue<GameImportStatusSnapshot> Snapshots) Create(
            IGameImportPipeline pipeline,
            IGameScanSource scanner,
            Action? beforeSnapshot = null)
        {
            var library = new List<Game>();
            var snapshots = new ConcurrentQueue<GameImportStatusSnapshot>();
            var coordinator = new LibraryImportCoordinator(
                pipeline,
                scanner,
                () =>
                {
                    beforeSnapshot?.Invoke();
                    lock (library) return Task.FromResult<IReadOnlyCollection<Game>>(library.ToList());
                },
                game =>
                {
                    lock (library) library.Add(game);
                    return Task.CompletedTask;
                },
                postScanMaintenanceAsync: null,
                new ScanConcurrencyOptions(2, 2, 2, 2, 1, 1, 8, 4));
            coordinator.StatusChanged += (_, snapshot) => snapshots.Enqueue(snapshot);
            return (coordinator, snapshots);
        }

        private static GameImportResult AddGame(GameImportRequest request) =>
            GameImportResult.Added(new Game
            {
                Name = request.NameHint,
                Executable = request.ExecutablePath,
                FolderLocation = request.FolderLocation,
                ImportedFrom = request.ImportSource,
                IsFullyImported = true
            }, "added");

        // Paths are never opened: the fake pipeline stands in for everything that would.
        private static IReadOnlyList<ValidatedScanCandidate> Candidates(params string[] names) =>
            names.Select(name => new ValidatedScanCandidate(
                SteamAppId: null,
                GameName: name,
                RawgId: null,
                ImportSource: "Heuristic Scan",
                ExecutablePath: Path.Combine(Path.GetTempPath(), "codec-issue-tests", name, $"{name}.exe"),
                FolderLocation: Path.Combine(Path.GetTempPath(), "codec-issue-tests", name)))
            .ToList();
    }
}
