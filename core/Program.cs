using System.Text.Json.Serialization.Metadata;
using Codec;
using Codec.Host;
using Codec.Services.Storage;

CodecJson.Resolver = JsonTypeInfoResolver.Combine(CodecJson.Generated, GameJson.Default);

int data = Array.IndexOf(args, "--data-dir");
if (data >= 0 && data + 1 < args.Length)
    AppDataPaths.Redirect(args[data + 1]);

ThreadPool.SetMinThreads(64, 64);

var session = await Session.OpenAsync(new Wire(Console.OpenStandardOutput()));
await session.RunAsync(Console.OpenStandardInput());
return 0;
