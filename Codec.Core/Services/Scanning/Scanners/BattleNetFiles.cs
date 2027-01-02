using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Codec.Services.Scanning.Scanners
{
    /// <summary>What Battle.net notes about one product. Editions of a game share its folder and have one of their own in it.</summary>
    internal sealed record BattleNetProduct(string Uid, string? Root, string? Edition, bool IsInstalled)
    {
        /// <summary>Whether another product lies in the same folder. Most of a game's data is beside the folder of its edition.</summary>
        public bool SharesRoot { get; init; }

        /// <summary>The folder that belongs to this product alone, as far as there is one.</summary>
        public string? Folder => SharesRoot && Root != null && Edition != null && Path.Combine(Root, Edition) is var own && Directory.Exists(own) ? own : Root;
    }

    /// <summary>What Battle.net's catalog calls a game, the name it starts under, and the full name other databases know an edition by.</summary>
    internal sealed record BattleNetTitle(string Name, string StartName, string? LookupName = null);

    internal sealed record BattleNetPicture(string Path, string Extension);

    /// <summary>The pictures Battle.net shows for a product, as far as the catalog names them.</summary>
    internal sealed record BattleNetArt(BattleNetPicture? Cover, BattleNetPicture? Logo, BattleNetPicture? Icon);

    /// <summary>
    /// Reads what Battle.net keeps on the disk: the list of its products and the catalog of its games. Neither is documented.
    /// Its settings, logs and CachedData.db hold account data and are not read.
    /// </summary>
    internal static class BattleNetFiles
    {
        private const long LargestCatalogFile = 32 * 1024 * 1024;

        /// <summary>A made-up Battle.net, named by the variable CODEC_BATTLENET.</summary>
        private static string? MadeUpRoot => Environment.GetEnvironmentVariable("CODEC_BATTLENET") is { Length: > 0 } root ? root : null;

        public static string ProductList => Path.Combine(
            MadeUpRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Battle.net"), "Agent", "product.db");

        public static string Catalog => Path.Combine(
            MadeUpRoot ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Battle.net"), "Cache");

        /// <summary>All products, or null without the list. Throws for a list that cannot be read or is not whole.</summary>
        public static async Task<IReadOnlyList<BattleNetProduct>?> ReadProductsAsync(string path, CancellationToken cancellationToken)
        {
            if (!File.Exists(path))
                return null;
            return ParseProducts(await ReadAsync(path, cancellationToken).ConfigureAwait(false));
        }

        internal static IReadOnlyList<BattleNetProduct> ParseProducts(ReadOnlySpan<byte> content)
        {
            var products = new Dictionary<string, BattleNetProduct>(StringComparer.OrdinalIgnoreCase);
            var fields = new ProtobufFields(content);
            while (fields.Next())
            {
                if (fields.Number == 1 && ParseProduct(fields.Bytes) is { } product && !(products.TryGetValue(product.Uid, out var other) && other.IsInstalled))
                    products[product.Uid] = product;
            }
            var shared = products.Values.Where(product => product.Root != null).GroupBy(product => product.Root!, StringComparer.OrdinalIgnoreCase)
                .Where(same => same.Count() > 1).Select(same => same.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return products.Count > 0 ? [.. products.Values.Select(product => product with { SharesRoot = product.Root != null && shared.Contains(product.Root) })] : throw new InvalidDataException("Battle.net's list names no product.");
        }

        private static BattleNetProduct? ParseProduct(ReadOnlySpan<byte> content)
        {
            string? uid = null, root = null, edition = null;
            bool isInstalled = false;
            var product = new ProtobufFields(content);
            while (product.Next())
            {
                if (product.Number == 1)
                    uid = product.Text;
                else if (product.Number == 3)
                {
                    var settings = new ProtobufFields(product.Bytes);
                    while (settings.Next())
                    {
                        if (settings.Number == 1)
                            root = Normalize(settings.Text);
                        else if (settings.Number == 13)
                            edition = settings.Text;
                    }
                }
                else if (product.Number == 4)
                {
                    var state = new ProtobufFields(product.Bytes);
                    while (state.Next())
                    {
                        if (state.Number != 1)
                            continue;
                        var basic = new ProtobufFields(state.Bytes);
                        while (basic.Next())
                            isInstalled = basic.Number == 1 ? basic.Value != 0 : isInstalled;
                    }
                }
            }
            return uid == null ? null : new BattleNetProduct(uid, root, edition, isInstalled);
        }

        private static string? Normalize(string? path)
        {
            try
            {
                return path == null ? null : Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return null;
            }
        }

        /// <summary>
        /// The games of the newest catalog by uid, empty while there is none. The folder also holds pictures and catalogs of
        /// earlier versions, so the files are tried from the newest on until one is the index.
        /// </summary>
        public static async Task<IReadOnlyDictionary<string, BattleNetTitle>> ReadCatalogAsync(string folder, CancellationToken cancellationToken)
        {
            var titles = new Dictionary<string, BattleNetTitle>(StringComparer.OrdinalIgnoreCase);
            await ReadIndexAsync(folder, (fragments, index) =>
            {
                foreach (JsonElement fragment in fragments)
                    Collect(fragment, index, titles);
            }, cancellationToken).ConfigureAwait(false);
            return titles;
        }

        /// <summary>
        /// The pictures of the newest catalog by uid. An edition takes what it names itself, such as its logo, and the rest
        /// from the product it starts under.
        /// </summary>
        public static async Task<IReadOnlyDictionary<string, BattleNetArt>> ReadArtAsync(string folder, CancellationToken cancellationToken)
        {
            var art = new Dictionary<string, BattleNetArt>(StringComparer.OrdinalIgnoreCase);
            await ReadIndexAsync(folder, (fragments, index) =>
            {
                var products = fragments
                    .SelectMany(fragment => Member(fragment, "products") is { ValueKind: JsonValueKind.Array } list
                        ? list.EnumerateArray().Select(product => (Product: product, Fragment: fragment))
                        : [])
                    .ToList();
                var byId = new Dictionary<string, (JsonElement Basis, JsonElement Fragment)>(StringComparer.OrdinalIgnoreCase);
                foreach (var (product, fragment) in products)
                {
                    if (Member(product, "base") is { } basis && (Text(product, "id") ?? Text(basis, "id")) is { } id)
                        byId.TryAdd(id, (basis, fragment));
                }

                foreach (var (product, fragment) in products)
                {
                    if (Member(product, "base") is not { } basis || Member(basis, "types") is not { ValueKind: JsonValueKind.Object } types)
                        continue;
                    foreach (JsonProperty type in types.EnumerateObject())
                    {
                        if ((Text(type.Value, "uid") ?? (type.Name == "retail" ? Text(basis, "uid") : null)) is not { } uid)
                            continue;
                        var sources = new List<(JsonElement Element, JsonElement Fragment)> { (type.Value, fragment) };
                        if ((Text(type.Value, "override_product_id") ?? Text(basis, "override_product_id")) is { } other && byId.TryGetValue(other, out var started))
                            sources.Add(started);
                        sources.Add((basis, fragment));

                        BattleNetPicture? Picture(string name) => sources
                            .Select(source => Text(source.Element, name) is { } key ? PictureOf(folder, English(source.Fragment, key) ?? key, source.Fragment, index) : null)
                            .FirstOrDefault(picture => picture != null);
                        var found = new BattleNetArt(Picture("key_art"), Picture("logo"), Picture("icon_medium"));
                        if (found is not { Cover: null, Logo: null, Icon: null })
                            art.TryAdd(uid, found);
                    }
                }
            }, cancellationToken).ConfigureAwait(false);
            return art;
        }

        private static BattleNetPicture? PictureOf(string folder, string key, JsonElement fragment, JsonElement index)
        {
            foreach (JsonElement source in new[] { fragment, index })
            {
                foreach (string locale in new[] { "enUS", "default" })
                {
                    if (Member(source, "files") is { } files && Member(files, locale) is { } localized && Member(localized, key) is { } entry &&
                        Text(entry, "hash") is { Length: >= 12 } hash && hash.All(char.IsAsciiLetterOrDigit) &&
                        Path.GetExtension(Text(entry, "name"))?.ToLowerInvariant() is ".png" or ".jpg" or ".jpeg" or ".webp")
                    {
                        return new BattleNetPicture(Path.Combine(folder, hash[..2], hash[2..4], hash), Path.GetExtension(Text(entry, "name"))!.ToLowerInvariant());
                    }
                }
            }
            return null;
        }

        /// <summary>Hands over the newest index and its fragments, the index first.</summary>
        private static async Task ReadIndexAsync(string folder, Action<IReadOnlyList<JsonElement>, JsonElement> read, CancellationToken cancellationToken)
        {
            List<FileInfo> files;
            try
            {
                files = [.. new DirectoryInfo(folder).EnumerateFiles("*", SearchOption.AllDirectories).OrderByDescending(file => file.LastWriteTimeUtc)];
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return;
            }

            foreach (FileInfo file in files)
            {
                using JsonDocument? index = await TryParseAsync(file.FullName, cancellationToken).ConfigureAwait(false);
                if (index == null || Text(index.RootElement, "fragment_id") != "default" ||
                    Member(index.RootElement, "fragments") is not { ValueKind: JsonValueKind.Array } fragments)
                {
                    continue;
                }

                List<JsonElement> all = [index.RootElement];
                foreach (JsonElement entry in fragments.EnumerateArray())
                {
                    if (Member(entry, "requires") is { ValueKind: not JsonValueKind.Null } || Text(entry, "hash") is not { Length: > 4 } hash || !hash.All(char.IsAsciiLetterOrDigit))
                        continue;
                    using JsonDocument? fragment = await TryParseAsync(Path.Combine(folder, hash[..2], hash[2..4], hash), cancellationToken).ConfigureAwait(false);
                    if (fragment != null)
                        all.Add(fragment.RootElement.Clone());
                }
                read(all, index.RootElement);
                break;
            }
        }

        private static void Collect(JsonElement fragment, JsonElement index, Dictionary<string, BattleNetTitle> titles)
        {
            if (Member(fragment, "products") is not { ValueKind: JsonValueKind.Array } products)
                return;
            string? Title(string? key) => key == null ? null : English(fragment, key) ?? English(index, key);
            foreach (JsonElement product in products.EnumerateArray())
            {
                if (Member(product, "base") is not { } basis || Member(basis, "types") is not { ValueKind: JsonValueKind.Object } types)
                    continue;
                string? id = Text(product, "id") ?? Text(basis, "id");
                string? name = Title(Text(product, "name")) ?? Title(Text(basis, "name"));
                foreach (JsonProperty type in types.EnumerateObject())
                {
                    bool isMain = type.Name == "retail";
                    string? own = Title(Text(type.Value, "name")) ?? (isMain ? null : Title(Text(type.Value, "selector_display_name")));
                    // The main type of a game with editions leaves its uid to the game.
                    if ((Text(type.Value, "uid") ?? (isMain ? Text(basis, "uid") : null)) is { } uid &&
                        (own ?? name) is { } title &&
                        (Text(type.Value, "override_product_id") ?? Text(basis, "override_product_id") ?? id) is { } start)
                    {
                        // A test version is often called just "PTR".
                        titles.TryAdd(uid, new BattleNetTitle(title == "PTR" && name != null ? $"{name} PTR" : title, start, FullName(title, name, id)));
                    }
                }
            }
        }

        /// <summary>
        /// Editions are named in short, such as "WoW: Forever" or "Burning Crusade Anniversary", and a search for that finds
        /// other games. Null for a title that says by itself which game it is.
        /// </summary>
        internal static string? FullName(string title, string? game, string? id)
        {
            if (game == null || title.Contains(game, StringComparison.OrdinalIgnoreCase))
                return null;
            if (title == "PTR" || game.Contains(title, StringComparison.OrdinalIgnoreCase))
                return game;
            bool isShort = id != null && title.StartsWith(id, StringComparison.OrdinalIgnoreCase) && title.Length > id.Length && !char.IsLetterOrDigit(title[id.Length]);
            return isShort ? game + title[id!.Length..] : $"{game}: {title}";
        }

        /// <summary>The English texts stand under "default", the other languages under their own name.</summary>
        private static string? English(JsonElement fragment, string key) =>
            Member(fragment, "strings") is not { } strings ? null :
            Member(strings, "enUS") is { } american && Text(american, key) is { } text ? text :
            Member(strings, "default") is { } standard ? Text(standard, key) : null;

        private static async Task<JsonDocument?> TryParseAsync(string path, CancellationToken cancellationToken)
        {
            try
            {
                await using FileStream stream = Open(path);
                if (stream.Length > LargestCatalogFile || stream.ReadByte() != '{')
                    return null;
                stream.Position = 0;
                return await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                return null;
            }
        }

        private static async Task<byte[]> ReadAsync(string path, CancellationToken cancellationToken)
        {
            await using FileStream stream = Open(path);
            using var content = new MemoryStream();
            await stream.CopyToAsync(content, cancellationToken).ConfigureAwait(false);
            return content.ToArray();
        }

        /// <summary>Never keeps Battle.net from writing, renaming or deleting the file.</summary>
        private static FileStream Open(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

        private static JsonElement? Member(JsonElement element, string name) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) ? value : null;

        private static string? Text(JsonElement element, string name) =>
            Member(element, name) is { ValueKind: JsonValueKind.String } value && value.GetString()?.Trim() is { Length: > 0 } text ? text : null;
    }

    /// <summary>Walks over the fields of a protobuf message. A message that is cut off or is none throws.</summary>
    internal ref struct ProtobufFields(ReadOnlySpan<byte> content)
    {
        private ReadOnlySpan<byte> _rest = content;

        public int Number { get; private set; }
        public ulong Value { get; private set; }
        public ReadOnlySpan<byte> Bytes { get; private set; }
        public readonly string? Text => Encoding.UTF8.GetString(Bytes) is { Length: > 0 } text ? text : null;

        public bool Next()
        {
            if (_rest.IsEmpty)
                return false;
            ulong key = ReadNumber();
            (Number, Value) = ((int)(key >> 3), 0);
            Bytes = default;
            switch (key & 7)
            {
                case 0: Value = ReadNumber(); break;
                case 1: Take(8); break;
                case 2: Bytes = Take(ReadNumber()); break;
                case 5: Take(4); break;
                default: throw new InvalidDataException("This is no protobuf message.");
            }
            return Number > 0 ? true : throw new InvalidDataException("This is no protobuf message.");
        }

        private ulong ReadNumber()
        {
            ulong value = 0;
            for (int shift = 0; shift < 64; shift += 7)
            {
                byte part = Take(1)[0];
                value |= (ulong)(part & 127) << shift;
                if (part < 128)
                    return value;
            }
            throw new InvalidDataException("This is no protobuf message.");
        }

        private ReadOnlySpan<byte> Take(ulong length)
        {
            if (length > (ulong)_rest.Length)
                throw new InvalidDataException("The message is cut off.");
            ReadOnlySpan<byte> taken = _rest[..(int)length];
            _rest = _rest[(int)length..];
            return taken;
        }
    }
}
