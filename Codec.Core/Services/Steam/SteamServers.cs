using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using SteamKit2;
using SteamKit2.Discovery;

namespace Codec.Services.Steam;

/// <summary>
/// Finds the Steam server nearest to the player. Steam only names near ones to a client that knows
/// its region; to any other it names servers anywhere in the world. So the servers of all regions
/// are knocked at together, and the first to answer is the one.
/// </summary>
internal static class SteamServers
{
    // North America, Europe, South America, East Asia, India, Australia and Africa.
    private static readonly uint[] Regions = [1, 5, 25, 34, 36, 52, 97];
    private static readonly TimeSpan LongestLoad = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan LongestKnock = TimeSpan.FromSeconds(1);

    /// <summary>Null when none answered in time. SteamKit then picks one from its own list.</summary>
    public static Task<ServerRecord?> FindNearestAsync(CancellationToken cancellationToken = default) =>
        FindNearestAsync(
            Regions.Select(region => (Func<CancellationToken, Task<IReadOnlyCollection<ServerRecord>>>)(ct =>
                SteamDirectory.LoadAsync(SteamConfiguration.Create(options => options.WithCellID(region)), ct))),
            cancellationToken);

    internal static async Task<ServerRecord?> FindNearestAsync(
        IEnumerable<Func<CancellationToken, Task<IReadOnlyCollection<ServerRecord>>>> lists,
        CancellationToken cancellationToken,
        TimeSpan? longestKnock = null)
    {
        using var load = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        load.CancelAfter(LongestLoad);
        IReadOnlyCollection<ServerRecord>[] servers = await Task.WhenAll(lists.Select(list => LoadAsync(list, load.Token))).ConfigureAwait(false);

        using var search = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        search.CancelAfter(longestKnock ?? LongestKnock);
        try
        {
            List<Task<ServerRecord?>> knocks = servers.SelectMany(list => list)
                .DistinctBy(DataCentreOf)
                .Select(server => KnockAsync(server, search.Token))
                .ToList();
            while (knocks.Count > 0)
            {
                Task<ServerRecord?> knock = await Task.WhenAny(knocks).ConfigureAwait(false);
                if (await knock.ConfigureAwait(false) is { } nearest)
                    return nearest;
                knocks.Remove(knock);
            }

            return null;
        }
        finally
        {
            search.Cancel();
            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    private static async Task<IReadOnlyCollection<ServerRecord>> LoadAsync(Func<CancellationToken, Task<IReadOnlyCollection<ServerRecord>>> list, CancellationToken cancellationToken)
    {
        try
        {
            return await list(cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[SteamServers] No list: {ex.Message}");
            return [];
        }
    }

    private static async Task<ServerRecord?> KnockAsync(ServerRecord server, CancellationToken cancellationToken)
    {
        try
        {
            using var connection = new TcpClient();
            await connection.ConnectAsync(server.GetHost(), server.GetPort(), cancellationToken).ConfigureAwait(false);
            return server;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>"fra1" for cmp2-fra1.steamserver.net: the servers of a data centre are equally far away.</summary>
    private static string DataCentreOf(ServerRecord server)
    {
        string host = server.GetHost();
        int dash = host.IndexOf('-');
        int dot = host.IndexOf('.');
        return dash >= 0 && dot > dash ? host[(dash + 1)..dot] : host;
    }
}
