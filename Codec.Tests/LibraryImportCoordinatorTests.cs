using Codec.Models;
using Codec.Services.Importing;
using Codec.Services.Scanning;
using Xunit;

namespace Codec.Tests
{
    [Trait("Story", "US-050")]
    [Trait("Story", "US-052")]
    public sealed class LibraryImportCoordinatorTests
    {
        [Fact]
        public async Task EnqueueManualExecutableAsync_ReturnsMissing_ForMissingFile()
        {
            var pipeline = new FakePipeline(_ => GameImportResult.Invalid("invalid"));
            using var coordinator = CreateCoordinator(pipeline);

            var result = await coordinator.EnqueueManualExecutableAsync(Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.exe"));

            Assert.Equal(ImportEnqueueResultStatus.Missing, result.Status);
            Assert.Equal(0, pipeline.CallCount);
        }

        [Fact]
        public async Task EnqueueManualExecutableAsync_ReturnsDuplicate_ForExistingLibraryExecutable()
        {
            string exePath = CreateTempExe();
            try
            {
                var existing = new Game { Name = "Existing", Executable = exePath, FolderLocation = Path.GetDirectoryName(exePath) ?? string.Empty, ImportedFrom = "Added manually" };
                var pipeline = new FakePipeline(_ => GameImportResult.Invalid("should not run"));
                using var coordinator = CreateCoordinator(
                    pipeline,
                    () => Task.FromResult<IReadOnlyCollection<Game>>(new[] { existing }));

                var result = await coordinator.EnqueueManualExecutableAsync(exePath);

                Assert.Equal(ImportEnqueueResultStatus.Duplicate, result.Status);
                Assert.Equal(0, pipeline.CallCount);
            }
            finally
            {
                DeleteIfExists(exePath);
            }
        }

        [Fact]
        [Trait("QA", "SCN-010")]
        public async Task EnqueueManualExecutableAsync_CommitsAGameThatMovedFromAnUninstalledEntry()
        {
            string exePath = CreateTempExe();
            string[] assetPaths = Array.Empty<string>();
            var committed = new TaskCompletionSource<Game>(TaskCreationOptions.RunContinuationsAsynchronously);

            try
            {
                var old = new Game
                {
                    Name = "Moved",
                    Executable = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "game.exe"),
                    IgdbId = 77,
                    IsInstalled = false
                };
                var pipeline = new FakePipeline(request =>
                {
                    var game = CreateReadyImportedGame(request, out assetPaths);
                    game.IgdbId = 77;
                    return GameImportResult.Added(game, "added");
                });
                using var coordinator = CreateCoordinator(
                    pipeline,
                    () => Task.FromResult<IReadOnlyCollection<Game>>(new[] { old }),
                    commitImportedGameAsync: game =>
                    {
                        committed.TrySetResult(game);
                        return Task.CompletedTask;
                    });

                await coordinator.EnqueueManualExecutableAsync(exePath);
                Game imported = await committed.Task.WaitAsync(TimeSpan.FromSeconds(3));

                Assert.Equal(exePath, imported.Executable);
            }
            finally
            {
                DeleteIfExists(exePath);
                DeleteIfExists(assetPaths);
            }
        }

        [Fact]
        public async Task EnqueueManualExecutableAsync_ReturnsAccepted_ForNewExecutable()
        {
            string exePath = CreateTempExe();
            string[] assetPaths = Array.Empty<string>();
            var committed = new TaskCompletionSource<Game>(TaskCreationOptions.RunContinuationsAsynchronously);

            try
            {
                var pipeline = new FakePipeline(request =>
                {
                    var game = CreateReadyImportedGame(request, out assetPaths);
                    return GameImportResult.Added(game, "added");
                });

                using var coordinator = CreateCoordinator(
                    pipeline,
                    commitImportedGameAsync: game =>
                    {
                        committed.TrySetResult(game);
                        return Task.CompletedTask;
                    });

                var result = await coordinator.EnqueueManualExecutableAsync(exePath);
                var imported = await committed.Task.WaitAsync(TimeSpan.FromSeconds(3));

                Assert.Equal(ImportEnqueueResultStatus.Accepted, result.Status);
                Assert.Equal(exePath, imported.Executable);
            }
            finally
            {
                DeleteIfExists(exePath);
                DeleteIfExists(assetPaths);
            }
        }

        [Fact]
        public async Task EnqueueManualExecutableAsync_AsksForTheFolderFirst_AndForTheProgramWhenNobodyKnowsThat()
        {
            string folder = Path.Combine(Path.GetTempPath(), $"codec-manual-{Guid.NewGuid():N}", "My old copy");
            Directory.CreateDirectory(folder);
            string exePath = Path.Combine(folder, "Celeste.exe");
            File.WriteAllText(exePath, "stub");
            File.WriteAllText(Path.Combine(folder, "steam_api64.dll"), "stub");
            var asked = new List<string>();

            try
            {
                var pipeline = new FakePipeline(request =>
                {
                    asked.Add(request.NameHint);
                    return GameImportResult.Invalid("unknown");
                });
                using var coordinator = CreateCoordinator(pipeline);

                await coordinator.EnqueueManualExecutableAsync(exePath);
                await coordinator.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(3));

                Assert.Equal(["My old copy", "Celeste"], asked);
            }
            finally
            {
                Directory.Delete(Path.GetDirectoryName(folder)!, recursive: true);
            }
        }

        [Fact]
        public async Task EnqueueManualExecutableAsync_SuppressesDuplicateWhileInFlight()
        {
            string exePath = CreateTempExe();
            var releaseImport = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);

            try
            {
                var pipeline = new FakePipeline(async request =>
                {
                    await releaseImport.Task;
                    return GameImportResult.Added(new Game
                    {
                        Name = request.NameHint,
                        Executable = request.ExecutablePath,
                        FolderLocation = request.FolderLocation,
                        ImportedFrom = request.ImportSource,
                        IsFullyImported = true
                    }, "added");
                });

                using var coordinator = CreateCoordinator(pipeline);

                var first = await coordinator.EnqueueManualExecutableAsync(exePath);
                var second = await coordinator.EnqueueManualExecutableAsync(exePath);
                releaseImport.TrySetResult(null);

                Assert.Equal(ImportEnqueueResultStatus.Accepted, first.Status);
                Assert.Equal(ImportEnqueueResultStatus.Duplicate, second.Status);
            }
            finally
            {
                DeleteIfExists(exePath);
            }
        }

        [Fact]
        public async Task Coordinator_CommitsOnlyFullyImportedGames()
        {
            string exePath = CreateTempExe();
            string[] assetPaths = Array.Empty<string>();
            var commitSeen = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);

            try
            {
                var pipeline = new FakePipeline(request =>
                {
                    var game = CreateReadyImportedGame(request, out assetPaths);
                    return GameImportResult.Added(game, "added");
                });

                using var coordinator = CreateCoordinator(
                    pipeline,
                    commitImportedGameAsync: game =>
                    {
                        commitSeen.TrySetResult(game.IsFullyImported);
                        return Task.CompletedTask;
                    });

                await coordinator.EnqueueManualExecutableAsync(exePath);
                bool wasFullyImported = await commitSeen.Task.WaitAsync(TimeSpan.FromSeconds(3));

                Assert.True(wasFullyImported);
            }
            finally
            {
                DeleteIfExists(exePath);
                DeleteIfExists(assetPaths);
            }
        }

        [Fact]
        public async Task Coordinator_CommitsAGameWhoseDetailsFollow()
        {
            string exePath = CreateTempExe();
            var committed = new TaskCompletionSource<Game>(TaskCreationOptions.RunContinuationsAsynchronously);

            try
            {
                var pipeline = new FakePipeline(request => GameImportResult.Added(
                    new Game { Name = request.NameHint, Executable = request.ExecutablePath, ImportedFrom = request.ImportSource },
                    "added") with { DetailsFollow = true });
                using var coordinator = CreateCoordinator(
                    pipeline,
                    commitImportedGameAsync: game =>
                    {
                        committed.TrySetResult(game);
                        return Task.CompletedTask;
                    });

                await coordinator.EnqueueManualExecutableAsync(exePath);
                Game game = await committed.Task.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);

                Assert.False(game.IsFullyImported);
            }
            finally
            {
                DeleteIfExists(exePath);
            }
        }

        [Fact]
        public async Task Coordinator_ContinuesProcessingAfterFailure()
        {
            string firstExe = CreateTempExe();
            string secondExe = CreateTempExe();
            string[] assetPaths = Array.Empty<string>();
            var commitSeen = new TaskCompletionSource<Game>(TaskCreationOptions.RunContinuationsAsynchronously);

            try
            {
                // Keyed on the file, not on call order: two workers may take the items in
                // either order, and a shared counter raced between them.
                var pipeline = new FakePipeline(request =>
                {
                    if (string.Equals(request.ExecutablePath, firstExe, StringComparison.OrdinalIgnoreCase))
                    {
                        return GameImportResult.Failed("boom");
                    }

                    var game = CreateReadyImportedGame(request, out assetPaths);
                    return GameImportResult.Added(game, "added");
                });

                using var coordinator = CreateCoordinator(
                    pipeline,
                    commitImportedGameAsync: game =>
                    {
                        commitSeen.TrySetResult(game);
                        return Task.CompletedTask;
                    });

                await coordinator.EnqueueManualExecutableAsync(firstExe);
                await coordinator.EnqueueManualExecutableAsync(secondExe);
                var committedGame = await commitSeen.Task.WaitAsync(TimeSpan.FromSeconds(3));
                await coordinator.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);

                Assert.Equal(secondExe, committedGame.Executable);
                Assert.Equal(2, pipeline.CallCount);
            }
            finally
            {
                DeleteIfExists(firstExe);
                DeleteIfExists(secondExe);
                DeleteIfExists(assetPaths);
            }
        }

        [Fact]
        public async Task Coordinator_DoesNotCommitAddedGame_WhenDisplayedAssetsAreNotReady()
        {
            string exePath = CreateTempExe();
            bool wasCommitted = false;

            try
            {
                var pipeline = new FakePipeline(request =>
                    GameImportResult.Added(new Game
                    {
                        Name = request.NameHint,
                        Executable = request.ExecutablePath,
                        FolderLocation = request.FolderLocation,
                        ImportedFrom = request.ImportSource,
                        IsFullyImported = true,
                        HasHeroAssetSource = true,
                        HasLogoAssetSource = true
                    }, "added"));

                using var coordinator = CreateCoordinator(
                    pipeline,
                    commitImportedGameAsync: game =>
                    {
                        wasCommitted = true;
                        return Task.CompletedTask;
                    });

                await coordinator.EnqueueManualExecutableAsync(exePath);
                await Task.Delay(150);

                Assert.False(wasCommitted);
            }
            finally
            {
                DeleteIfExists(exePath);
            }
        }

        [Fact]
        public async Task Coordinator_ProcessesConfiguredImportsConcurrently()
        {
            string[] executables = Enumerable.Range(0, 3).Select(_ => CreateTempExe()).ToArray();
            var release = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var saturated = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            int active = 0;
            int peak = 0;

            try
            {
                var pipeline = new FakePipeline(async _ =>
                {
                    int current = Interlocked.Increment(ref active);
                    int observed;
                    do
                    {
                        observed = Volatile.Read(ref peak);
                    }
                    while (current > observed && Interlocked.CompareExchange(ref peak, current, observed) != observed);

                    if (current == 3) saturated.TrySetResult(null);
                    await release.Task;
                    Interlocked.Decrement(ref active);
                    return GameImportResult.Failed("expected test result");
                });

                var options = new ScanConcurrencyOptions(2, 2, 3, 3, 1, 1, 8, 4);
                using var coordinator = CreateCoordinator(pipeline, concurrency: options);
                foreach (string executable in executables)
                {
                    await coordinator.EnqueueManualExecutableAsync(executable);
                }

                await saturated.Task.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
                Assert.Equal(3, Volatile.Read(ref peak));
                release.TrySetResult(null);
                await coordinator.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
            }
            finally
            {
                release.TrySetResult(null);
                DeleteIfExists(executables);
            }
        }

        [Fact]
        public async Task Coordinator_SerializesFinalIdentityCheckAcrossWorkers()
        {
            string[] executables = Enumerable.Range(0, 2).Select(_ => CreateTempExe()).ToArray();
            string cover = CreateTempAsset(".png");
            string hero = CreateTempAsset(".png");
            var library = new List<Game>();
            var release = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            var saturated = new TaskCompletionSource<object?>(TaskCreationOptions.RunContinuationsAsynchronously);
            int active = 0;
            int commits = 0;

            try
            {
                var pipeline = new FakePipeline(async request =>
                {
                    if (Interlocked.Increment(ref active) == 2) saturated.TrySetResult(null);
                    await release.Task;
                    return GameImportResult.Added(new Game
                    {
                        Name = request.NameHint,
                        Executable = request.ExecutablePath,
                        FolderLocation = request.FolderLocation,
                        ImportedFrom = request.ImportSource,
                        SteamID = 424242,
                        IsFullyImported = true,
                        LibraryCapsuleCache = cover,
                        LibraryHeroCache = hero,
                        HasLogoAssetSource = false
                    }, "added");
                });

                Task<IReadOnlyCollection<Game>> Snapshot()
                {
                    lock (library) return Task.FromResult<IReadOnlyCollection<Game>>(library.ToList());
                }

                Task Commit(Game game)
                {
                    lock (library) library.Add(game);
                    Interlocked.Increment(ref commits);
                    return Task.CompletedTask;
                }

                var options = new ScanConcurrencyOptions(2, 2, 2, 2, 1, 1, 8, 4);
                using var coordinator = CreateCoordinator(pipeline, Snapshot, Commit, options);
                foreach (string executable in executables)
                {
                    await coordinator.EnqueueManualExecutableAsync(executable);
                }

                await saturated.Task.WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);
                release.TrySetResult(null);
                await coordinator.WaitForIdleAsync().WaitAsync(TimeSpan.FromSeconds(3), TestContext.Current.CancellationToken);

                Assert.Equal(1, Volatile.Read(ref commits));
                Assert.Single(library);
            }
            finally
            {
                release.TrySetResult(null);
                DeleteIfExists(executables);
                DeleteIfExists(cover, hero);
            }
        }

        private static LibraryImportCoordinator CreateCoordinator(
            IGameImportPipeline pipeline,
            Func<Task<IReadOnlyCollection<Game>>>? librarySnapshotProvider = null,
            Func<Game, Task>? commitImportedGameAsync = null,
            ScanConcurrencyOptions? concurrency = null)
        {
            // None of these tests start a scan, and a fake keeps the real scanner's disk and
            // network out of reach.
            return new LibraryImportCoordinator(
                pipeline,
                FakeScanSource.Empty,
                librarySnapshotProvider ?? (() => Task.FromResult<IReadOnlyCollection<Game>>(Array.Empty<Game>())),
                commitImportedGameAsync ?? (_ => Task.CompletedTask),
                postScanMaintenanceAsync: null,
                concurrency);
        }

        private static string CreateTempExe()
        {
            string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.exe");
            File.WriteAllText(path, "stub");
            return path;
        }

        private static Game CreateReadyImportedGame(GameImportRequest request, out string[] assetPaths)
        {
            string coverPath = CreateTempAsset(".png");
            string heroPath = CreateTempAsset(".png");
            assetPaths = new[] { coverPath, heroPath };

            return new Game
            {
                Name = request.NameHint,
                Executable = request.ExecutablePath,
                FolderLocation = request.FolderLocation,
                ImportedFrom = request.ImportSource,
                IsFullyImported = true,
                LibraryCapsuleCache = coverPath,
                LibraryHeroCache = heroPath,
                HasLogoAssetSource = false
            };
        }

        private static string CreateTempAsset(string extension)
        {
            string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}{extension}");
            File.WriteAllText(path, "asset");
            return path;
        }

        private static void DeleteIfExists(params string[] paths)
        {
            foreach (string path in paths)
            {
                try
                {
                    if (File.Exists(path))
                    {
                        File.Delete(path);
                    }
                }
                catch
                {
                    // best effort for temp files
                }
            }
        }

    }

    internal sealed class FakePipeline : IGameImportPipeline
    {
        private readonly Func<GameImportRequest, Task<GameImportResult>> _handler;
        private int _callCount;

        public FakePipeline(Func<GameImportRequest, GameImportResult> handler)
            : this(request => Task.FromResult(handler(request)))
        {
        }

        public FakePipeline(Func<GameImportRequest, Task<GameImportResult>> handler)
        {
            _handler = handler;
        }

        public int CallCount => Volatile.Read(ref _callCount);

        public async Task<GameImportResult> ImportAsync(GameImportRequest request, IReadOnlyCollection<Game> librarySnapshot, CancellationToken cancellationToken = default)
        {
            // Import workers run in parallel; a plain ++ lost counts between them.
            Interlocked.Increment(ref _callCount);
            return await _handler(request);
        }
    }
}
