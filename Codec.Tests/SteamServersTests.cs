using Codec.Services.Steam;
using SteamKit2;
using SteamKit2.Discovery;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using Xunit;

namespace Codec.Tests
{
    [Trait("Story", "US-060")]
    public sealed class SteamServersTests
    {
        // Reserved for documentation, so nothing ever answers there.
        private const string Nowhere = "192.0.2.1";

        // A busy machine may take longer than a player would wait.
        private static readonly TimeSpan Patient = TimeSpan.FromSeconds(30);

        [Fact]
        public async Task TheServerThatAnswersFirst_IsTheNearest_WhateverElseFails()
        {
            using var server = new TcpListener(IPAddress.Loopback, 0);
            server.Start();
            int port = ((IPEndPoint)server.LocalEndpoint).Port;

            ServerRecord? nearest = await SteamServers.FindNearestAsync(
                [
                    List(Server(Nowhere, 443)),
                    _ => throw new HttpRequestException("no list"),
                    async token =>
                    {
                        await Task.Delay(Timeout.Infinite, token);
                        return [];
                    },
                    List(Server("127.0.0.1", port))
                ],
                TestContext.Current.CancellationToken,
                Patient);

            Assert.Equal(port, nearest?.GetPort());
        }

        [Fact]
        public async Task WithoutAServerThatAnswers_SteamKitIsLeftToChoose()
        {
            var watch = Stopwatch.StartNew();

            Assert.Null(await SteamServers.FindNearestAsync([], TestContext.Current.CancellationToken));
            Assert.Null(await SteamServers.FindNearestAsync([List(Server(Nowhere, 443))], TestContext.Current.CancellationToken));

            Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
        }

        [Fact]
        public async Task ServersOfOneDataCentre_AreKnockedAtOnce()
        {
            using var server = new TcpListener(IPAddress.Loopback, 0);
            server.Start();
            int port = ((IPEndPoint)server.LocalEndpoint).Port;

            await SteamServers.FindNearestAsync(
                [List(Server("127.0.0.1", port), Server("127.0.0.1", port)), List(Server("127.0.0.1", port))],
                TestContext.Current.CancellationToken,
                Patient);

            using TcpClient first = await server.AcceptTcpClientAsync(TestContext.Current.CancellationToken);
            Assert.False(server.Pending());
        }

        [Fact]
        public async Task ASearchThatWasCancelled_EndsAsSuch()
        {
            using var cancelled = new CancellationTokenSource();
            await cancelled.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => SteamServers.FindNearestAsync([List(Server(Nowhere, 443))], cancelled.Token));
        }

        private static ServerRecord Server(string host, int port) => ServerRecord.CreateServer(host, port, ProtocolTypes.WebSocket);

        private static Func<CancellationToken, Task<IReadOnlyCollection<ServerRecord>>> List(params ServerRecord[] servers) =>
            _ => Task.FromResult<IReadOnlyCollection<ServerRecord>>(servers);
    }
}
