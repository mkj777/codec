using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;

namespace Codec.Services.Steam;

/// <summary>What Steam knows about an app. One that is closed to families can only be played by who owns it.</summary>
internal sealed record SteamApp(uint Id, string Name, bool IsGame, bool IsClosedToFamilies);

/// <summary>
/// Reads what Steam keeps in <c>appcache</c> about packages and apps. The files say nothing about who owns them. Whatever
/// cannot be read or understood is missing from the answer.
/// </summary>
internal static class SteamCatalog
{
    private const uint PackagesMagic = 0x06565528;
    private const uint AppsMagic = 0x07564429;
    private const uint ShardMagic = 0x0756442A;
    private const int ShardHeader = 11 * sizeof(uint);

    /// <summary>The apps in each of the packages.</summary>
    public static IReadOnlyDictionary<uint, IReadOnlyList<uint>> ReadPackages(string root, IReadOnlySet<uint> wanted)
    {
        var found = new Dictionary<uint, IReadOnlyList<uint>>();
        Attempt("packages", () =>
        {
            var reader = new SteamBinaryReader(ReadShared(Path.Combine(root, "appcache", "packageinfo.vdf")));
            Expect(reader.UInt32(), PackagesMagic);
            reader.UInt32();
            while (reader.UInt32() is var id && id != uint.MaxValue)
            {
                reader.Bytes(20 + sizeof(uint) + sizeof(ulong));
                IReadOnlyList<SteamNode> package = reader.Block();
                if (wanted.Contains(id) && package.FirstOrDefault()?["appids"]?.Children is { } apps)
                    found[id] = apps.Select(app => (uint)app.ToNumber()).ToList();
            }
        });
        return found;
    }

    /// <summary>Since the end of 2026 Steam spreads the apps over 256 files. Before, one file held all of them.</summary>
    public static IReadOnlyDictionary<uint, SteamApp> ReadApps(string root, IReadOnlySet<uint> wanted)
    {
        var found = new Dictionary<uint, SteamApp>();
        string cache = Path.Combine(root, "appcache");
        foreach (IGrouping<uint, uint> shard in wanted.GroupBy(ShardOf))
        {
            string file = Path.Combine(cache, "appinfo", $"appinfo_{shard.Key:x2}.vdf");
            if (File.Exists(file))
                Attempt("apps", () => ReadShard(ReadShared(file), shard.ToHashSet(), found));
        }

        string single = Path.Combine(cache, "appinfo.vdf");
        if (found.Count < wanted.Count && File.Exists(single))
            Attempt("apps", () => ReadSingle(single, wanted.Where(id => !found.ContainsKey(id)).ToHashSet(), found));
        return found;
    }

    /// <summary>Steam spreads the ids with the last step of MurmurHash3, which is public domain.</summary>
    internal static uint ShardOf(uint app)
    {
        uint hash = app;
        hash = (hash ^ (hash >> 16)) * 0x85EBCA6B;
        hash = (hash ^ (hash >> 13)) * 0xC2B2AE35;
        return (hash ^ (hash >> 16)) & 0xFF;
    }

    private static void ReadShard(byte[] file, IReadOnlySet<uint> wanted, Dictionary<uint, SteamApp> found)
    {
        var header = new SteamBinaryReader(file);
        Expect(header.UInt32(), ShardMagic);
        header.Bytes(3 * sizeof(uint));
        int count = header.Int32();
        int indexSize = header.Int32();
        header.Bytes(sizeof(uint));
        int namesSize = header.Int32();
        header.Bytes(sizeof(uint));
        uint checksum = header.UInt32();
        header.Bytes(sizeof(uint));
        if (SteamChecksum.Of(header.Bytes(checked(indexSize + namesSize))) != checksum)
            throw new InvalidDataException("The index does not match its checksum.");

        string[] names = Encoding.UTF8.GetString(file, ShardHeader + indexSize, namesSize).Split('\0');
        int data = header.Position;
        var index = new SteamBinaryReader(file.AsSpan(ShardHeader, indexSize));
        for (int i = 0; i < count; i++)
        {
            uint id = index.UInt32();
            int offset = index.Int32();
            int size = index.Int32();
            index.Bytes(index.Int32());
            if (!wanted.Contains(id))
                continue;
            Attempt("app", () =>
            {
                var entry = new SteamBinaryReader(file.AsSpan(checked(data + offset), size));
                entry.Bytes(20);
                Take(id, entry.Block(names), found);
            });
        }
    }

    private static void ReadSingle(string path, IReadOnlySet<uint> wanted, Dictionary<uint, SteamApp> found)
    {
        using FileStream file = OpenShared(path);
        using var reader = new BinaryReader(file);
        Expect(reader.ReadUInt32(), AppsMagic);
        reader.ReadUInt32();
        long namesAt = reader.ReadInt64();
        long appsAt = file.Position;
        file.Position = namesAt;
        int count = reader.ReadInt32();
        string[] names = Encoding.UTF8.GetString(reader.ReadBytes(checked((int)(file.Length - file.Position)))).Split('\0');
        if (names.Length < count)
            throw new InvalidDataException("The names are cut off.");

        file.Position = appsAt;
        int left = wanted.Count;
        while (left > 0 && reader.ReadUInt32() is var id && id != 0)
        {
            int size = reader.ReadInt32();
            if (size < 0 || size > file.Length - file.Position)
                throw new InvalidDataException($"The size of app {id} is wrong.");
            if (!wanted.Contains(id))
            {
                file.Seek(size, SeekOrigin.Current);
                continue;
            }
            left--;
            byte[] content = reader.ReadBytes(size);
            Attempt("app", () =>
            {
                var entry = new SteamBinaryReader(content);
                entry.Bytes(2 * sizeof(uint) + sizeof(ulong) + 20 + sizeof(uint) + 20);
                Take(id, entry.Block(names), found);
            });
        }
    }

    private static void Take(uint id, IReadOnlyList<SteamNode> content, Dictionary<uint, SteamApp> found)
    {
        SteamNode? about = content.FirstOrDefault()?["common"];
        if (about?["type"]?.Text is not { Length: > 0 } type || about["name"]?.Text is not { } name || string.IsNullOrWhiteSpace(name))
            return;
        found[id] = new SteamApp(id, name, type.Equals("game", StringComparison.OrdinalIgnoreCase), about["exfgls"]?.ToNumber() is > 0);
    }

    private static void Expect(uint magic, uint known)
    {
        if (magic != known)
            throw new InvalidDataException($"The format {magic:x8} is not known.");
    }

    private static void Attempt(string what, Action read)
    {
        try
        {
            read();
        }
        catch (Exception ex) when (IsUnreadable(ex))
        {
            Debug.WriteLine($"[SteamCatalog] Steam's {what} could not be read: {ex.Message}");
        }
    }

    internal static bool IsUnreadable(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException or OverflowException or ArgumentException;

    internal static FileStream OpenShared(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    /// <summary>Steam may be writing the file right now, so it is never locked.</summary>
    internal static byte[] ReadShared(string path)
    {
        using FileStream file = OpenShared(path);
        var content = new byte[file.Length];
        file.ReadExactly(content);
        return content;
    }
}
