using System.Buffers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Codec.Models;

namespace Codec.Host;

[JsonSerializable(typeof(Game))]
[JsonSerializable(typeof(List<Game>))]
internal partial class GameJson : JsonSerializerContext;

/// <summary>Reports to the app, one JSON object per line.</summary>
internal sealed class Wire(Stream output)
{
    private readonly object _gate = new();

    public void Send(string on, Action<Utf8JsonWriter>? fill = null)
    {
        var buffer = new ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("on", on);
            fill?.Invoke(writer);
            writer.WriteEndObject();
        }
        buffer.Write("\n"u8);
        lock (_gate)
        {
            try
            {
                output.Write(buffer.WrittenSpan);
                output.Flush();
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>Writes the properties of <paramref name="now"/> that <paramref name="before"/> does not have in the same form.</summary>
    public static void WriteChanges(Utf8JsonWriter writer, byte[]? before, byte[] now)
    {
        using JsonDocument current = JsonDocument.Parse(now);
        using JsonDocument? previous = before == null ? null : JsonDocument.Parse(before);
        writer.WriteStartObject("set");
        foreach (JsonProperty property in current.RootElement.EnumerateObject())
        {
            if (previous == null ||
                !previous.RootElement.TryGetProperty(property.Name, out JsonElement old) ||
                !JsonElement.DeepEquals(old, property.Value))
            {
                property.WriteTo(writer);
            }
        }
        writer.WriteEndObject();
    }
}
