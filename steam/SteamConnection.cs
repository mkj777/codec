using SteamKit2;

namespace Codec.Steam;

/// <summary>An anonymous Steam session that is opened by the first request that needs it.</summary>
internal sealed class SteamConnection : IAsyncDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);
    private readonly SteamClient _client = new();
    private readonly CallbackManager _callbacks;
    private readonly SteamUser _user;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private TaskCompletionSource<EResult> _logon = new();
    private Task? _pump;
    private bool _ready;

    public SteamConnection()
    {
        _callbacks = new CallbackManager(_client);
        _user = _client.GetHandler<SteamUser>()!;
        Apps = _client.GetHandler<SteamApps>()!;
        _callbacks.Subscribe<SteamClient.ConnectedCallback>(_ => _user.LogOnAnonymous());
        _callbacks.Subscribe<SteamUser.LoggedOnCallback>(reply => _logon.TrySetResult(reply.Result));
        _callbacks.Subscribe<SteamClient.DisconnectedCallback>(_ =>
        {
            _ready = false;
            _logon.TrySetResult(EResult.NoConnection);
        });
    }

    public SteamApps Apps { get; }

    public async Task Open()
    {
        await _gate.WaitAsync();
        try
        {
            if (_ready) return;
            _pump ??= Task.Run(() =>
            {
                while (!_stop.IsCancellationRequested) _callbacks.RunWaitCallbacks(TimeSpan.FromMilliseconds(50));
            });
            _logon = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _client.Connect();
            var result = await _logon.Task.WaitAsync(Patience);
            if (result != EResult.OK) throw new IOException($"Steam logon failed: {result}");
            _ready = true;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_pump is null) return;
        _user.LogOff();
        _client.Disconnect();
        await _stop.CancelAsync();
        await _pump;
    }
}
