using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Codec.Services.Steam;

/// <summary>A value in Steam's binary files, or a block of named ones.</summary>
internal sealed record SteamNode(string Name, string? Text = null, long Number = 0, IReadOnlyList<SteamNode>? Children = null)
{
    public SteamNode? this[string name] => Children?.FirstOrDefault(child => child.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>A number, also one that is written as text.</summary>
    public long ToNumber() => Text == null ? Number : long.TryParse(Text, out long number) ? number : 0;
}

/// <summary>
/// Walks through the content of one of Steam's binary files. Whatever does not fit the format ends in an
/// <see cref="InvalidDataException"/>, never in a guess.
/// </summary>
internal ref struct SteamBinaryReader(ReadOnlySpan<byte> content)
{
    private const int Deepest = 64;
    private readonly ReadOnlySpan<byte> _content = content;

    public int Position { get; private set; }

    public readonly bool IsAtEnd => Position >= _content.Length;

    public ReadOnlySpan<byte> Bytes(int count)
    {
        if (count < 0 || count > _content.Length - Position)
            throw new InvalidDataException("The file ends too early.");
        ReadOnlySpan<byte> bytes = _content.Slice(Position, count);
        Position += count;
        return bytes;
    }

    public byte Byte() => Bytes(1)[0];
    public int Int32() => BinaryPrimitives.ReadInt32LittleEndian(Bytes(4));
    public uint UInt32() => BinaryPrimitives.ReadUInt32LittleEndian(Bytes(4));
    public long Int64() => BinaryPrimitives.ReadInt64LittleEndian(Bytes(8));

    public string Text()
    {
        int length = _content[Position..].IndexOf((byte)0);
        if (length < 0)
            throw new InvalidDataException("A text has no end.");
        string text = Encoding.UTF8.GetString(Bytes(length));
        Position++;
        return text;
    }

    /// <summary>The values up to the end of the block. With <paramref name="names"/> each one names itself by its place in that list.</summary>
    public IReadOnlyList<SteamNode> Block(IReadOnlyList<string>? names = null, int depth = 0)
    {
        if (depth > Deepest)
            throw new InvalidDataException("The blocks are nested too deep.");
        var values = new List<SteamNode>();
        while (Byte() is var kind && kind != 8)
        {
            string name = names == null ? Text() : Int32() is var at && at >= 0 && at < names.Count ? names[at] : throw new InvalidDataException("A name is missing.");
            values.Add(kind switch
            {
                0 => new SteamNode(name, Children: Block(names, depth + 1)),
                1 => new SteamNode(name, Text: Text()),
                2 or 4 or 6 => new SteamNode(name, Number: Int32()),
                3 => new SteamNode(name, Number: (long)BinaryPrimitives.ReadSingleLittleEndian(Bytes(4))),
                7 or 10 => new SteamNode(name, Number: Int64()),
                _ => throw new InvalidDataException($"Values of the kind {kind} are not known."),
            });
        }
        return values;
    }
}
