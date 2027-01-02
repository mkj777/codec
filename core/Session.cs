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

    /// <summary>The launchers the app follows, by the name it has for them.</summary>
    private readonly Dictionary<string, FollowedLauncher> _launchers = new()
    {
        ["steam"] = new(game => game.IsSteamLaunchTarget, (session, adds) => session.SyncSteamAsync(adds)) { ListsInstallsApart = true },
        ["epic"] = new(game => game.IsEpicLaunchTarget, (session, adds) => session.SyncEpicAsync(adds)),
    };

    private static readonly JsonSerializerOptions Json = new() { TypeInfoResolver = CodecJson.Resolver };

    private readonly object _gate = new();
    private readonly ServiceHost _services;
    private readonly Wire _wire;
    private readonly Pace _pace = new();
    private readonly LibraryImportCoordinator _imports;
    private readonly List<Game> _games;
    private readonly AppSettings _settings;
    private readonly Dictionary<Guid, byte[]> _sent;
    private readonly Channel<string?> _inbox = Channel.CreateUnbounded<string?>();
    private readonly SemaphoreSlim _installStates = new(1, 1);
    private readonly PriorityPause _artworkPause = new();
    private readonly long _began = Environment.TickCount64;
    private byte[] _sentSettings;
    private int _running;
    private volatile bool _hasScanned;

    internal Session(ServiceHost services, Wire wire, List<Game> games, AppSettings settings)
    {
        _services = services;
        _wire = wire;
        _games = games;
        _settings = settings;
        _sent = games.ToDictionary(game => game.Id, Serialize);
        _sentSettings = Serialize(settings);
        _completing = new SemaphoreSlim(services.ScanConcurrency.ValidationWorkers);
        _imports = new LibraryImportCoordinator(
            new FirstStage(this, services.GameImportPipeline),
            new GameScanner(services.GameName, services.Igdb, services.ScanResources),
            () => Task.FromResult<IReadOnlyCollection<Game>>(Read(() => _games.Where(game => !IsOnlyOnSteam(game)).ToList())),
            CommitAsync,
            concurrency: services.ScanConcurrency);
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
        // Without the games it knows, a scan would add every one of them again.
        if (services.AppSettings.LastLoadOutcome == StorageLoadOutcome.Unreadable ||
            services.LibraryStorage.LastLoadOutcome == StorageLoadOutcome.Unreadable)
        {
            throw new IOException("The library or the settings cannot be read right now.");
        }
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

        _wire.Send("rest", writer =>
        {
            if (!Connections.Shared.LeftOpenSince(_began) || (!_hasScanned && Unfinished().Count == 0))
                return;
            writer.WriteStartObject("later");
            writer.WriteString("do", "catch-up");
            writer.WriteBoolean("scan", _hasScanned);
            writer.WriteEndObject();
        });
        while (await _inbox.Reader.ReadAsync() is { } answer)
        {
            if (answer != "{\"do\":\"saved\"}")
            {
                GiveBack(answer);
                continue;
            }
            string library = Path.Combine(AppDataPaths.Root, "library.json");
            if (File.Exists(library))
                _services.GameAssets.CommitPendingPrunes(await File.ReadAllTextAsync(library));
            return;
        }
    }

    /// <summary>
    /// The app sent this before it read that the work is over, so its next process has to do it. What the player
    /// changed about a game is saved by then and needs no second time.
    /// </summary>
    private void GiveBack(string line)
    {
        if (line.Length == 0)
            return;
        using JsonDocument command = JsonDocument.Parse(line);
        if (command.RootElement.GetProperty("do").GetString() != "patch")
            _wire.Send("again", writer => { writer.WritePropertyName("command"); command.RootElement.WriteTo(writer); });
    }

    private void Handle(string line)
    {
        using JsonDocument command = JsonDocument.Parse(line);
        JsonElement root = command.RootElement;
        string Text(string name) => root.GetProperty(name).GetString() ?? string.Empty;
        bool Flag(string name) => root.TryGetProperty(name, out JsonElement value) && value.GetBoolean();
        switch (Text("do"))
        {
            case "maintain":
                bool scan = Flag("scan");
                Start("maintenance", () => _services.ScanResources.RunAsBackgroundAsync(() => MaintainAsync(scan)), isAwaited: false);
                break;
            case "catch-up":
                bool scanAgain = Flag("scan");
                Start("catching up", () => _services.ScanResources.RunAsBackgroundAsync(() => CatchUpAsync(scanAgain)), isAwaited: false);
                break;
            case "prepare":
                Start("preparation", PrepareAsync);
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
            case "installs":
                FollowedLauncher launcher = _launchers[Text("launcher")];
                Start("install states", () => RefreshInstallStatesAsync(launcher));
                break;
            case "covers":
                Start("covers", RefreshCoversAsync);
                break;
            case "steam":
                bool code = Flag("code");
                Start("Steam", () => SyncSteamAsync(code, background: false));
                break;
            case "steam-cancel":
                _steamCancellation?.Cancel();
                break;
            case "steam-leave":
                Start("Steam", DisconnectSteamAsync);
                break;
            case "achievements":
                Start("achievements", () => SyncSteamAsync(_settings.OnboardingCompleted));
                break;
            case "update":
                bool asked = Flag("asked");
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

    private Task Start(string name, Func<Task> work, bool isAwaited = true)
    {
        Interlocked.Increment(ref _running);
        _pace.Begin(isAwaited);
        return Task.Run(async () =>
        {
            await StepAsync(name, work);
            _pace.End(isAwaited);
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

    private List<Game> Copies(Func<Game, bool>? which = null) =>
        Read(() => _games.Where(which ?? (_ => true)).Select(game => game.CreateHydrationSnapshot()).ToList());

    private async Task MaintainAsync(bool scan)
    {
        await StepAsync("install states of the launchers", RefreshLauncherInstallStatesAsync);
        HashSet<Guid> lost = Read(() => _games.Where(game => !game.IsHidden && game.IsFullyImported && HasLostArtwork(game)).Select(game => game.Id).ToHashSet());
        await Task.WhenAll(
            StepAsync("lost artwork", () => RefreshArtworkAsync(lost, force: false)),
            StepAsync("icons of games with lost artwork", () => BackfillIconsAsync(game => lost.Contains(game.Id))),
            StepAsync("icons", () => BackfillIconsAsync(game => !lost.Contains(game.Id))));
        await StepAsync("install states", RefreshInstallStatesAsync);
        if (scan)
            await StepAsync("startup scan", () => ScanAsync(background: true));
        else
            await StepAsync("details", () => CompleteAsync(Unfinished()));
        await StepAsync("prices and reviews", RefreshStoreFactsAsync);
        await StepAsync("artwork", RefreshStaleArtworkAsync);
        await StepAsync("update", () => UpdateAsync(asked: false));
    }

    private async Task RefreshInstallStatesAsync()
    {
        await RefreshLauncherInstallStatesAsync();
        await RefreshInstallStatesAsync(_installStates, game => !_launchers.Values.Any(launcher => launcher.Owns(game)));
    }

    /// <summary>Apart from the others, because it only reads what the launchers write and the player may be waiting for it.</summary>
    private Task RefreshLauncherInstallStatesAsync() => Task.WhenAll(_launchers.Values.Select(RefreshInstallStatesAsync));

    private async Task RefreshInstallStatesAsync(FollowedLauncher launcher)
    {
        Task sync = StepAsync("games of a launcher", () => launcher.Sync(this, _settings.OnboardingCompleted));
        if (!launcher.ListsInstallsApart)
            await sync;
        await RefreshInstallStatesAsync(launcher.Turn, launcher.Owns);
        await sync;
    }

    private async Task SyncLaunchersAsync(bool adds)
    {
        foreach (FollowedLauncher launcher in _launchers.Values)
            await StepAsync("games of a launcher", () => launcher.Sync(this, adds));
    }

    private async Task RefreshInstallStatesAsync(SemaphoreSlim turn, Func<Game, bool> isMeant)
    {
        await turn.WaitAsync();
        try
        {
            List<Game> copies = Copies().Where(isMeant).ToList();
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
            turn.Release();
        }
    }
}

/// <summary>
/// A launcher whose games are checked by themselves, one check at a time.
/// </summary>
/// <param name="Sync">Takes over the launcher's own list of games, and adds the new ones when it is told to.</param>
internal sealed record FollowedLauncher(Func<Game, bool> Owns, Func<Session, bool, Task> Sync)
{
    /// <summary>What is installed stands in other files than the list of games, so nobody waits for one because of the other.</summary>
    public bool ListsInstallsApart { get; init; }

    public SemaphoreSlim Turn { get; } = new(1, 1);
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
