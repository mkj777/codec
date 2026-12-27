using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Codec.Services.Resolving;
using Codec.Services.Scanning;
using Codec.Services.Storage;

namespace Codec;

/// <summary>How Sundown's own files map to types. A natively compiled host sets generated mappings before it uses a service.</summary>
public static class CodecJson
{
    public static IJsonTypeInfoResolver Resolver { get; set; } =
        JsonSerializer.IsReflectionEnabledByDefault ? new DefaultJsonTypeInfoResolver() : CoreJson.Default;

    public static IJsonTypeInfoResolver Generated => CoreJson.Default;
}

[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(MetadataCache.DiskEntry))]
[JsonSerializable(typeof(ScanCache.CachedScanResult[]))]
[JsonSerializable(typeof(List<ScanCache.CachedScanResult>))]
[JsonSerializable(typeof(List<GameNameService.SteamSearchResult>))]
internal partial class CoreJson : JsonSerializerContext;
