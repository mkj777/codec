using Codec.Services;
using Velopack;
using Velopack.Sources;

namespace Codec.Host;

internal sealed partial class Session
{
    private static readonly Lazy<bool> Installer = new(() =>
    {
        VelopackApp.Build().SetAutoApplyOnStartup(false).Run();
        return true;
    });

    private Task UpdateAsync(bool asked)
    {
        _ = Installer.Value;
        UpdateService updates = new();
        updates.StatusChanged += () => _wire.Send("update", writer =>
        {
            writer.WriteString("status", updates.Status.ToString());
            writer.WriteNumber("percent", updates.DownloadProgress);
            writer.WriteBoolean("asked", asked);
        });
        return updates.CheckAndDownloadAsync();
    }

    /// <summary>Installs the downloaded version as soon as Sundown has closed, and opens it again.</summary>
    private Task RestartAsync()
    {
        _ = Installer.Value;
        UpdateManager manager = new(new GithubSource("https://github.com/mkj777/sundown", null, false));
        if (manager.UpdatePendingRestart is { } ready)
        {
            manager.WaitExitThenApplyUpdates(ready, silent: false, restart: true);
            _wire.Send("quit", _ => { });
        }
        return Task.CompletedTask;
    }
}
