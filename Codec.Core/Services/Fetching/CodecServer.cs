using System.Net;
using System.Net.Http;

namespace Codec.Services.Fetching;

/// <summary>Sundown's own server. It asks the databases that want a key, and it has the art they lack.</summary>
public static class CodecServer
{
    private static readonly Uri Address = new(
        Environment.GetEnvironmentVariable("CODEC_API") is { Length: > 0 } other ? other : "https://api.codeclibrary.dev");

    public static string Url(string path) => new Uri(Address, path).ToString();

    public static bool IsAskedBy(HttpRequestMessage request) => request.RequestUri?.Authority == Address.Authority;

    /// <inheritdoc cref="SilentServer.AskAgain"/>
    public static void AskAgain() => Connections.Shared.AskAgain();
}

/// <summary>All services share their connections, so that no server has to be greeted twice, and take packed answers.</summary>
internal static class Connections
{
    public static readonly StoreBudget Store = new(new SocketsHttpHandler
    {
        AutomaticDecompression = DecompressionMethods.GZip,
        ConnectTimeout = TimeSpan.FromSeconds(4),
        PooledConnectionLifetime = TimeSpan.FromMinutes(15)
    });

    public static readonly SilentServer Shared = new(Store);

    /// <param name="handler">Stands in for the network in tests.</param>
    public static HttpClient Open(HttpMessageHandler? handler = null) =>
        new(handler ?? Shared, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(30) };
}

/// <summary>
/// When Sundown's server cannot be reached, the questions of the next seconds fail at once.
/// A search asks step by step and would otherwise wait for the silent server at every one of them.
/// </summary>
internal sealed class SilentServer(HttpMessageHandler network, int pauseMs = 10_000) : DelegatingHandler(network)
{
    private long _lastAnswer = long.MinValue;
    private long _silentUntil = long.MinValue;
    private long _lastUnanswered = long.MinValue;

    /// <summary>True when Sundown's server left a question unanswered since that moment of <see cref="Environment.TickCount64"/>.</summary>
    public bool LeftOpenSince(long moment) => Volatile.Read(ref _lastUnanswered) >= moment;

    /// <summary>Ends the pause: the next question goes out even when the server was silent a moment ago.</summary>
    public void AskAgain() => Volatile.Write(ref _silentUntil, long.MinValue);

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (!CodecServer.IsAskedBy(request))
            return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);

        long asked = Environment.TickCount64;
        if (asked < Volatile.Read(ref _silentUntil))
        {
            Volatile.Write(ref _lastUnanswered, asked);
            throw new HttpRequestException(HttpRequestError.ConnectionError, "Codec's server could not be reached a moment ago.");
        }

        try
        {
            HttpResponseMessage answer = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref _lastAnswer, Environment.TickCount64);
            if (IsForLater(request, answer.StatusCode))
                Volatile.Write(ref _lastUnanswered, Environment.TickCount64);
            return answer;
        }
        catch (Exception ex)
        {
            long now = Environment.TickCount64;
            Volatile.Write(ref _lastUnanswered, now);
            if (FoundNobody(ex) && Volatile.Read(ref _lastAnswer) < asked)
                Volatile.Write(ref _silentUntil, now + pauseMs);
            throw;
        }
    }

    /// <summary>
    /// The server or a database behind it is too busy or away for the moment. HowLongToBeat has no official access and
    /// can stay broken for weeks, so only its "too busy" counts, or every start would load every game again.
    /// </summary>
    private static bool IsForLater(HttpRequestMessage request, HttpStatusCode status) =>
        status is HttpStatusCode.TooManyRequests or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout ||
        (status == HttpStatusCode.BadGateway && request.RequestUri?.AbsolutePath.StartsWith("/api/hltb", StringComparison.OrdinalIgnoreCase) != true);

    // SocketsHttpHandler reports its connect timeout as a cancellation caused by a TimeoutException.
    private static bool FoundNobody(Exception ex) =>
        ex is HttpRequestException { HttpRequestError: HttpRequestError.ConnectionError or HttpRequestError.NameResolutionError }
            or OperationCanceledException { InnerException: TimeoutException };
}
