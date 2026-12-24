using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Channels;
using Codec.Helpers;
using Codec.Models;
using Codec.Services;
using Codec.Services.Fetching;
using Codec.Services.Importing;
using Codec.Services.Scanning;
using Codec.Services.Storage;

namespace Codec.Host;

/// <summary>
/// One stretch of background work on the library: scans, imports, Steam, artwork. It reads the library once, reports
/// every change to the app, which owns and saves the files, and ends when nothing is left to do.
/// </summary>
internal sealed partial class Session
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    private static readonly JsonSerializerOptions Json = new() { TypeInfoResolver = CodecJson.Resolver };

    private readonly object _gate = new();
    private readonly ServiceHost _services;
    private readonly Wire _wire;
    private readonly LibraryImportCoordinator _imports;
    private readonly List<Game> _games;
    private readonly AppSettings _settings;
    private readonly Dictionary<Guid, byte[]> _sent;
    private readonly Channel<string?> _inbox = Channel.CreateUnbounded<string?>();
    private readonly SemaphoreSlim _installStates = new(1, 1);
    private readonly PriorityPause _artworkPause = new();
    private byte[] _sentSettings;
    private int _running;
    private bool _scanIsBackground;
    private volatile bool _importActive;

    private Session(ServiceHost services, Wire wire, List<Game> games, AppSettings settings)
    {
        _services = services;
        _wire = wire;
        _games = games;
        _settings = settings;
        _sent = games.ToDictionary(game => game.Id, Serialize);
        _sentSettings = Serialize(settings);
        _imports = new LibraryImportCoordinator(
            services.GameImportPipeline,
            new GameScanner(services.GameName, services.Igdb, services.ScanResources),
            () => Task.FromResult<IReadOnlyCollection<Game>>(Read(() => _games.Where(game => !IsPendingSteamRecord(game)).ToList())),
            CommitAsync,
            CompleteMetadataAsync,
            services.ScanConcurrency);
        _imports.StatusChanged += (_, snapshot) => ReportImport(snapshot);
        _imports.NotificationRaised += (_, notice) =>
        {
            if (notice.IsManual && notice.Severity != ImportNotificationSeverity.Success)
                ReportAdd(notice.ResultStatus?.ToString() ?? nameof(GameImportResultStatus.Failed));
        };
        services.SteamAuth.ChallengeUrlChanged += ReportSteamCode;
    }

    public static async Task<Session> OpenAsync(Wire wire)
    {
        var services = new ServiceHost();
        AppSettings settings = await services.AppSettings.LoadAsync();
        List<Game> games = await services.LibraryStorage.LoadAsync();
        return new Session(services, wire, games, settings);
    }

    public async Task RunAsync(Stream input)
    {
        _ = Task.Run(async () =>
        {
            using var reader = new StreamReader(input, new UTF8Encoding(false));
            while (await reader.ReadLineAsync() is { } line)
                _inbox.Writer.TryWrite(line);
            _inbox.Writer.TryWrite(null);
        });

        while (true)
        {
            string? line;
            using (var patience = new CancellationTokenSource())
            {
                if (Volatile.Read(ref _running) == 0)
                    patience.CancelAfter(Patience);
                try
                {
                    line = await _inbox.Reader.ReadAsync(patience.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
            if (line == null)
            {
                _imports.Cancel();
                _steamCancellation?.Cancel();
                return;
            }
            if (line.Length > 0)
                Handle(line);
        }

        _wire.Send("rest");
        while (await _inbox.Reader.ReadAsync() is { } answer)
        {
            if (!answer.Contains("\"saved\"", StringComparison.Ordinal))
                continue;
            string library = Path.Combine(AppDataPaths.Root, "library.json");
            if (File.Exists(library))
                _services.GameAssets.CommitPendingPrunes(await File.ReadAllTextAsync(library));
            return;
        }
    }

    private void Handle(string line)
    {
        using JsonDocument command = JsonDocument.Parse(line);
        JsonElement root = command.RootElement;
        string Text(string name) => root.GetProperty(name).GetString() ?? string.Empty;
        switch (Text("do"))
        {
            case "maintain":
                bool scan = root.TryGetProperty("scan", out JsonElement allowed) && allowed.GetBoolean();
                Start("maintenance", () => _services.ScanResources.RunAsBackgroundAsync(() => MaintainAsync(scan)));
                break;
            case "scan":
                Start("scan", () => ScanAsync(background: false));
                break;
            case "cancel":
                _imports.Cancel();
                break;
            case "add":
                string path = Text("path");
                Start("add", () => AddAsync(path));
                break;
            case "covers":
                Start("covers", RefreshCoversAsync);
                break;
            case "steam":
                bool code = root.TryGetProperty("code", out JsonElement wanted) && wanted.GetBoolean();
                Start("Steam", () => SyncSteamAsync(code, background: false));
                break;
            case "steam-cancel":
                _steamCancellation?.Cancel();
                break;
            case "steam-leave":
                Start("Steam", DisconnectSteamAsync);
                break;
            case "achievements":
                Start("achievements", RefreshAchievementsAsync);
                break;
            case "update":
                bool asked = root.TryGetProperty("asked", out JsonElement byPlayer) && byPlayer.GetBoolean();
                Start("update", () => UpdateAsync(asked));
                break;
            case "restart":
                Start("restart", RestartAsync);
                break;
            case "patch":
                Patch(root.GetProperty("id").GetGuid(), root.GetProperty("set"));
                break;
        }
    }

    private void Start(string name, Func<Task> work)
    {
        Interlocked.Increment(ref _running);
        _ = Task.Run(async () =>
        {
            await StepAsync(name, work);
            Interlocked.Decrement(ref _running);
            _inbox.Writer.TryWrite(string.Empty);
        });
    }

    private async Task StepAsync(string name, Func<Task> work)
    {
        try
        {
            await work();
        }
        catch (Exception error)
        {
            _wire.Send("fault", writer =>
            {
                writer.WriteString("step", name);
                writer.WriteString("error", error.Message);
            });
        }
    }

    private T Read<T>(Func<T> read)
    {
        lock (_gate)
            return read();
    }

    /// <summary>Changes games in one step and reports each one whose data differs afterwards.</summary>
    private void Change(Func<IEnumerable<Game>> change)
    {
        lock (_gate)
        {
            foreach (Game game in change().ToList())
                Report(game);
        }
    }

    private void Report(Game game)
    {
        byte[] now = Serialize(game);
        _sent.TryGetValue(game.Id, out byte[]? before);
        if (before != null && before.AsSpan().SequenceEqual(now))
            return;
        _sent[game.Id] = now;
        _wire.Send("game", writer =>
        {
            writer.WriteString("id", game.Id);
            Wire.WriteChanges(writer, before, now);
        });
    }

    /// <summary>What the player changed in the app while this work was running.</summary>
    private void Patch(Guid id, JsonElement set)
    {
        lock (_gate)
        {
            if (_games.Find(item => item.Id == id) is not { } game)
                return;
            foreach (JsonProperty property in set.EnumerateObject())
            {
                JsonElement value = property.Value;
                switch (property.Name)
                {
                    case nameof(Game.IsFavorite): game.IsFavorite = value.GetBoolean(); break;
                    case nameof(Game.IsHidden): game.IsHidden = value.GetBoolean(); break;
                    case nameof(Game.LastPlayedUtc): game.LastPlayedUtc = value.GetDateTime(); break;
                    case nameof(Game.Executable): game.Executable = value.GetString() ?? string.Empty; break;
                    case nameof(Game.FolderLocation): game.FolderLocation = value.GetString() ?? string.Empty; break;
                    case nameof(Game.LaunchScript): game.LaunchScript = value.GetString(); break;
                    case nameof(Game.UseLaunchScriptOverride): game.UseLaunchScriptOverride = value.GetBoolean(); break;
                    case nameof(Game.UseExecutableOverride): game.UseExecutableOverride = value.GetBoolean(); break;
                }
            }
            _sent[id] = Serialize(game);
        }
    }

    private void ReportSettings()
    {
        lock (_gate)
        {
            byte[] now = Serialize(_settings);
            byte[] before = _sentSettings;
            if (before.AsSpan().SequenceEqual(now))
                return;
            _sentSettings = now;
            _wire.Send("settings", writer => Wire.WriteChanges(writer, before, now));
        }
    }

    private static byte[] Serialize<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, (JsonTypeInfo<T>)Json.GetTypeInfo(typeof(T)));

    private List<Game> Copies() => Read(() => _games.Select(game => game.CreateHydrationSnapshot()).ToList());

    private async Task MaintainAsync(bool scan)
    {
        await StepAsync("icons", BackfillIconsAsync);
        await StepAsync("install states", RefreshInstallStatesAsync);
        if (scan)
            await StepAsync("startup scan", () => ScanAsync(background: true));
        if (IsSteamConnected)
            await StepAsync("Steam sync", () => SyncSteamAsync(useCode: false, background: true));
        await StepAsync("prices and reviews", RefreshStoreFactsAsync);
        await StepAsync("artwork", RefreshStaleArtworkAsync);
        await StepAsync("update", () => UpdateAsync(asked: false));
    }

    private async Task ScanAsync(bool background)
    {
        using IDisposable pause = _artworkPause.Hold();
        _scanIsBackground = background;
        await _imports.StartScanAsync();
        await _imports.WaitForIdleAsync();
        await RefreshInstallStatesAsync();
    }

    private void ReportImport(GameImportStatusSnapshot snapshot)
    {
        _importActive = snapshot.IsActive;
        if (!snapshot.IsActive)
        {
            if (!string.IsNullOrEmpty(_imports.DetectedSteamClientPath))
                _settings.SteamClientPath = _imports.DetectedSteamClientPath;
            if (!string.IsNullOrEmpty(_imports.DetectedEpicLauncherPath))
                _settings.EpicLauncherPath = _imports.DetectedEpicLauncherPath;
            ReportSettings();
        }
        _wire.Send("import", writer =>
        {
            writer.WriteBoolean("active", snapshot.IsActive);
            writer.WriteBoolean("scanning", snapshot.IsScanning);
            writer.WriteBoolean("background", _scanIsBackground);
            writer.WriteString("message", snapshot.Message);
            writer.WriteNumber("queued", snapshot.QueuedCount);
            writer.WriteNumber("processing", snapshot.ProcessingCount);
            writer.WriteNumber("added", snapshot.AddedCount);
            writer.WriteNumber("skipped", snapshot.SkippedCount);
            writer.WriteNumber("failed", snapshot.FailedCount);
            writer.WriteString("outcome", snapshot.Outcome.ToString());
            writer.WriteStartArray("issues");
            foreach (ImportIssue issue in snapshot.Issues)
            {
                writer.WriteStartObject();
                writer.WriteString("name", issue.Name);
                writer.WriteString("reason", issue.ReasonText);
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
        });
        if (!snapshot.IsActive)
            _scanIsBackground = false;
    }

    private void ReportAdd(string status) => _wire.Send("add", writer => writer.WriteString("status", status));

    private async Task AddAsync(string path)
    {
        ImportEnqueueResult result = await _imports.EnqueueManualExecutableAsync(path);
        if (!result.IsAccepted)
            ReportAdd(result.Status.ToString());
        await _imports.WaitForIdleAsync();
    }

    /// <summary>A record the Steam sync left for a game that nobody imported yet; it must not count as a duplicate.</summary>
    private static bool IsPendingSteamRecord(Game game) => game.IsSteamOwned && !game.IsFullyImported && !game.IsHidden;

    private Game? FindSameGame(Game scanned)
    {
        foreach (Game existing in _games)
        {
            if ((scanned.SteamID is int appId && existing.SteamID == appId) || MovedInstall.Matches(existing, scanned))
                return existing;
            if (IsPendingSteamRecord(existing) &&
                !string.IsNullOrWhiteSpace(scanned.Executable) &&
                string.Equals(existing.Executable, scanned.Executable, StringComparison.OrdinalIgnoreCase))
            {
                return existing;
            }
        }
        return null;
    }

    private Task CommitAsync(Game game)
    {
        Change(() =>
        {
            if (RiotGameDuplicateHelper.IsDuplicateGame(game.ImportedFrom, game.FolderLocation, game.LaunchScript, _games))
                return DropRiotDuplicates();

            if (FindSameGame(game) is { } existing)
            {
                bool wasSteamOwned = existing.IsSteamOwned;
                bool moved = MovedInstall.Matches(existing, game);
                existing.MergeFetchedMetadataFrom(game);
                if (moved)
                    MovedInstall.Apply(existing, game);
                existing.IsSteamOwned |= wasSteamOwned;
                return [existing, .. DropRiotDuplicates()];
            }
            _games.Add(game);
            return [game, .. DropRiotDuplicates()];
        });
        return Task.CompletedTask;
    }

    private IEnumerable<Game> DropRiotDuplicates()
    {
        List<Game> kept = RiotGameDuplicateHelper.DeduplicateByIdentity(_games);
        if (kept.Count == _games.Count)
            return [];
        foreach (Game gone in _games.Except(kept).ToList())
        {
            _games.Remove(gone);
            _sent.Remove(gone.Id);
            _wire.Send("gone", writer => writer.WriteString("id", gone.Id));
        }
        return kept.Where(game => game.IsRiotLaunchTarget);
    }

    private async Task RefreshInstallStatesAsync()
    {
        await _installStates.WaitAsync();
        try
        {
            List<Game> copies = Copies();
            var seen = copies.ToDictionary(game => game.Id, game => (game.IsInstalled, game.FolderLocation));
            IReadOnlyList<InstallStateUpdate> updates = await _services.InstallState.CheckAsync(copies);
            Change(() => updates.Select(update =>
            {
                Game? game = _games.Find(item => item.Id == update.GameId);
                if (game == null || !seen.TryGetValue(game.Id, out var before) || before != (game.IsInstalled, game.FolderLocation))
                    return null;
                update.ApplyTo(game);
                return game;
            }).OfType<Game>());
        }
        finally
        {
            _installStates.Release();
        }
    }
}

/// <summary>Lets work the player waits for go before the artwork refresh.</summary>
internal sealed class PriorityPause
{
    private readonly object _gate = new();
    private int _holders;
    private TaskCompletionSource? _free;

    public IDisposable Hold()
    {
        lock (_gate)
        {
            if (_holders++ == 0)
                _free = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        return new Release(this);
    }

    public Task WaitAsync()
    {
        lock (_gate)
            return _free?.Task ?? Task.CompletedTask;
    }

    private sealed class Release(PriorityPause pause) : IDisposable
    {
        public void Dispose()
        {
            lock (pause._gate)
            {
                if (--pause._holders > 0)
                    return;
                pause._free?.TrySetResult();
                pause._free = null;
            }
        }
    }
}
