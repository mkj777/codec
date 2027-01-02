using System.Text;
using Codec.Services.Steam;
using SteamKit2;
using SteamKit2.Internal;

namespace Codec.Tests;

/// <summary>
/// Steam's own files about accounts, licences, packages, apps and achievements, made up in a temp folder. As long as they are
/// there, Sundown takes them for Steam.
/// </summary>
internal sealed class MadeUpSteam : IDisposable
{
    public const uint Account = 1001;
    public const uint Relative = 1003;

    private readonly List<CMsgClientLicenseList.License> _licenses = [];
    private readonly Dictionary<uint, uint[]> _packages = [];
    private readonly Dictionary<uint, object> _apps = [];

    private readonly string? _before = Environment.GetEnvironmentVariable("CODEC_STEAM");

    public string Root { get; } = Path.Combine(Path.GetTempPath(), $"codec-steam-{Guid.NewGuid():N}");
    public string LicenseFile => Path.Combine(Root, "userdata", $"{Account}", "config", "licensecache");
    public string PackageFile => Path.Combine(Root, "appcache", "packageinfo.vdf");
    public string AppFile => Path.Combine(Root, "appcache", "appinfo.vdf");

    public MadeUpSteam()
    {
        foreach (string folder in new[] { Path.GetDirectoryName(LicenseFile)!, Path.Combine(Root, "appcache", "appinfo"), Path.Combine(Root, "appcache", "stats"), Path.Combine(Root, "config") })
            Directory.CreateDirectory(folder);
        Environment.SetEnvironmentVariable("CODEC_STEAM", Root);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("CODEC_STEAM", _before);
        Directory.Delete(Root, recursive: true);
    }

    public MadeUpSteam License(uint package, uint owner = Account, ELicenseFlags flags = ELicenseFlags.None, ELicenseType type = ELicenseType.SinglePurchase)
    {
        _licenses.Add(new() { package_id = package, owner_id = owner, flags = (uint)flags, license_type = (uint)type, time_created = 1, purchase_country_code = "AT", access_token = ulong.MaxValue });
        return this;
    }

    public MadeUpSteam Lent(uint package, ELicenseFlags flags = ELicenseFlags.None) => License(package, Relative, flags | ELicenseFlags.Borrowed);

    public MadeUpSteam Package(uint id, params uint[] apps)
    {
        _packages[id] = apps;
        return this;
    }

    public MadeUpSteam App(uint id, string name, string type = "Game", bool isClosedToFamilies = false)
    {
        _apps[id] = Values(("appid", (int)id), ("common", isClosedToFamilies
            ? Values(("name", name), ("type", type), ("exfgls", "1"))
            : Values(("name", name), ("type", type))));
        return this;
    }

    /// <summary>A game with the same id as its package.</summary>
    public MadeUpSteam Game(uint id, string name) => Package(id, id).App(id, name);

    public SteamAccountGames? Read(bool isSpread = true)
    {
        Write(isSpread);
        return SteamLocalLibrary.Read(Root, new SteamAccount(Account, "Player"));
    }

    public void Write(bool isSpread = true)
    {
        WriteLicenses(LicenseFile, Account);
        WritePackages();
        if (isSpread)
            WriteShards();
        else
            WriteSingle();
    }

    private void WriteLicenses(string path, uint account)
    {
        var list = new CMsgClientLicenseList { eresult = 1 };
        list.licenses.AddRange(_licenses);
        using var file = new MemoryStream();
        ProtoBuf.Serializer.Serialize(file, list);
        file.Write(BitConverter.GetBytes(SteamChecksum.Of(file.ToArray())));
        byte[] content = file.ToArray();
        SteamLicenses.Mask(content, account);
        File.WriteAllBytes(path, content);
    }

    private void WritePackages()
    {
        using var file = new BinaryWriter(File.Create(PackageFile));
        file.Write(0x06565528);
        file.Write(1);
        foreach ((uint id, uint[] apps) in _packages)
        {
            file.Write(id);
            file.Write(new byte[32]);
            file.Write(Binary(Values(($"{id}", Values(
                ("packageid", (int)id), ("token", 7L), ("price", 1.5f),
                ("appids", Values([.. apps.Select((app, i) => ($"{i}", (object)(int)app))])))))));
        }
        file.Write(uint.MaxValue);
    }

    private void WriteSingle()
    {
        var names = new List<string>();
        using var file = new BinaryWriter(File.Create(AppFile));
        file.Write(0x07564429);
        file.Write(1);
        file.Write(0L);
        foreach ((uint id, object app) in _apps)
        {
            byte[] content = Binary(Values(("appinfo", app)), names);
            file.Write(id);
            file.Write(60 + content.Length);
            file.Write(new byte[60]);
            file.Write(content);
        }
        file.Write(0);
        long end = file.BaseStream.Position;
        file.Write(names.Count);
        file.Write(Encoding.UTF8.GetBytes(string.Concat(names.Select(name => name + '\0'))));
        file.BaseStream.Position = 8;
        file.Write(end);
    }

    public string ShardFile(uint app) => Path.Combine(Root, "appcache", "appinfo", $"appinfo_{SteamCatalog.ShardOf(app):x2}.vdf");

    private void WriteShards()
    {
        foreach (var shard in _apps.GroupBy(app => ShardFile(app.Key)))
        {
            var names = new List<string>();
            using var index = new MemoryStream();
            using var data = new MemoryStream();
            using var entries = new BinaryWriter(index);
            foreach ((uint id, object app) in shard)
            {
                byte[] content = [.. new byte[20], .. Binary(Values(("appinfo", app)), names)];
                entries.Write(id);
                entries.Write((int)data.Position);
                entries.Write(content.Length);
                entries.Write(41);
                entries.Write(new byte[41]);
                data.Write(content);
            }
            int indexSize = (int)index.Length;
            byte[] texts = Encoding.UTF8.GetBytes(string.Concat(names.Select(name => name + '\0')));
            index.Write(texts);
            using var file = new BinaryWriter(File.Create(shard.Key));
            foreach (uint field in new uint[] { 0x0756442A, 1, 0, 256, (uint)shard.Count(), (uint)indexSize, (uint)names.Count, (uint)texts.Length, (uint)data.Length, SteamChecksum.Of(index.ToArray()), 0 })
                file.Write(field);
            file.Write(index.ToArray());
            file.Write(data.ToArray());
        }
    }

    /// <summary>Each group of a game's achievements as how many there are, and which the account has as bits.</summary>
    public void Achievements(int app, params (int Count, int Reached)[] groups)
    {
        string stats = Path.Combine(Root, "appcache", "stats");
        object Group((int Count, int Reached) group) =>
            Values(("type", "4"), ("bits", Values([.. Enumerable.Range(0, group.Count).Select(bit => ($"{bit}", (object)Values(("name", $"ACH_{bit}"))))])));
        File.WriteAllBytes(Path.Combine(stats, $"UserGameStatsSchema_{app}.bin"), Binary(Values(($"{app}", Values(
            ("gamename", "Game"),
            ("stats", Values([("99", Values(("type", "1"), ("name", "kills"))), .. groups.Select((group, i) => ($"{i + 1}", Group(group)))])))))));
        File.WriteAllBytes(Path.Combine(stats, $"UserGameStats_{Account}_{app}.bin"), Binary(Values(("cache", Values(
            [("crc", 5), ("99", Values(("data", 7))), .. groups.Select((group, i) => ($"{i + 1}", (object)Values(("data", group.Reached), ("AchievementTimes", Values(("0", 1))))))])))));
    }

    public void SignIn(uint active, string? automatic = null)
    {
        File.WriteAllText(Path.Combine(Root, "registry.vdf"), $"\"Steam\"\n{{\n\t\"ActiveUser\"\t\t\"{active}\"\n\t\"AutoLoginUser\"\t\t\"{automatic}\"\n}}\n");
        string User(uint id, string signIn, string name) => $"\t\"{76561197960265728UL + id}\"\n\t{{\n\t\t\"AccountName\"\t\t\"{signIn}\"\n\t\t\"PersonaName\"\t\t\"{name}\"\n\t}}\n";
        File.WriteAllText(Path.Combine(Root, "config", "loginusers.vdf"), $"\"users\"\n{{\n{User(Account, "first", "Player Ü")}{User(1002, "second", "")}}}\n");
    }

    private static (string, object)[] Values(params (string, object)[] values) => values;

    private static byte[] Binary((string, object)[] values, List<string>? names = null)
    {
        using var content = new MemoryStream();
        using var writer = new BinaryWriter(content);
        void Head(byte kind, string name)
        {
            writer.Write(kind);
            if (names == null)
            {
                writer.Write(Encoding.UTF8.GetBytes(name + '\0'));
                return;
            }
            if (!names.Contains(name))
                names.Add(name);
            writer.Write(names.IndexOf(name));
        }
        foreach ((string name, object value) in values)
        {
            switch (value)
            {
                case (string, object)[] block: Head(0, name); writer.Write(Binary(block, names)); break;
                case string text: Head(1, name); writer.Write(Encoding.UTF8.GetBytes(text + '\0')); break;
                case int number: Head(2, name); writer.Write(number); break;
                case float number: Head(3, name); writer.Write(number); break;
                case long number: Head(7, name); writer.Write(number); break;
            }
        }
        writer.Write((byte)8);
        return content.ToArray();
    }
}
