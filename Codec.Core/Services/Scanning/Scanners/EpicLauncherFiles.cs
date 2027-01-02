using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Codec.Services.Scanning.Scanners
{
    /// <summary>What the launcher's log says last about one installation.</summary>
    internal sealed record EpicInstallation(
        string ArtifactId, string? Namespace, string? ItemId, string? Folder, string? Executable, bool IsInstalled, bool IsPartOfAnother);

    /// <summary>What the launcher's log holds. With an unreadable line, a game missing here may still be installed.</summary>
    internal sealed record EpicInstallations(IReadOnlyList<EpicInstallation> All, bool HasUnreadable);

    /// <summary>An item in the launcher's catalog, which also lists add-ons, engines and mod kits.</summary>
    internal sealed record EpicItem(string Id, string? Namespace, string? Title, bool IsGame, IReadOnlyList<string> AppIds);

    /// <summary>The addresses of the pictures Epic shows for a game.</summary>
    internal sealed record EpicArt(string? Cover, string? Hero, string? Logo);

    /// <summary>A game in the launcher's list of what the account owns.</summary>
    internal sealed record EpicOwned(string ArtifactId, string? Namespace, string? ItemId, string? Title);

    /// <summary>
    /// Reads what the new Epic Games Launcher keeps on the disk: the log of its installations, its catalog and the list
    /// of owned games.
    /// </summary>
    internal static class EpicLauncherFiles
    {
        private const string LauncherRegistryKey = @"Software\Epic Games\EpicGamesLauncher";
        private const string UninstallRegistryKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall";

        /// <summary>A made-up launcher, named by the variable CODEC_EPIC.</summary>
        public static string? MadeUpRoot => Environment.GetEnvironmentVariable("CODEC_EPIC") is { Length: > 0 } root ? root : null;

        /// <summary>The launcher's data folder, or null without the new launcher.</summary>
        public static string? FindRoot()
        {
            if (MadeUpRoot is { } madeUp)
                return madeUp;
            string? root = ReadUserValue(LauncherRegistryKey, "AppDataPath");
            return !string.IsNullOrWhiteSpace(root) && Directory.Exists(root) ? root : null;
        }

        /// <summary>
        /// The last line of an installation counts. The launcher also writes the file anew and shorter, so it is always read whole.
        /// </summary>
        public static async Task<EpicInstallations> ReadInstallationsAsync(string root, CancellationToken cancellationToken)
        {
            string content;
            try
            {
                content = await ReadAsync(Path.Combine(root, "installations.jsonl"), cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine($"[EpicLauncherFiles] Installations unreadable: {ex.Message}");
                return new EpicInstallations([], true);
            }

            bool hasUnreadable = false;
            var last = new Dictionary<string, EpicInstallation>(StringComparer.Ordinal);
            foreach (string line in content.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                try
                {
                    using JsonDocument document = JsonDocument.Parse(line);
                    JsonElement entry = document.RootElement;
                    if (Text(entry, "installationId") is not { } id)
                        continue;
                    if (Flag(entry, "deleted"))
                        last.Remove(id);
                    else if (ReadInstallation(entry) is { } installation)
                        last[id] = installation;
                    else
                        hasUnreadable = true;
                }
                catch (JsonException)
                {
                    hasUnreadable = true;
                }
            }
            return new EpicInstallations([.. last.Values], hasUnreadable);
        }

        /// <summary>
        /// A first install has no version yet, only the one it waits for. With both, an update waits or runs on an installed
        /// game, and with an old version alone the game is being removed.
        /// </summary>
        private static EpicInstallation? ReadInstallation(JsonElement entry)
        {
            bool hasVersion = Text(entry, "version") != null;
            bool hasPending = Text(entry, "pendingVersion") != null;
            bool isComplete = Flag(entry, "complete");
            if (Text(entry, "artifactId") is not { } artifactId || (!isComplete && !hasVersion && !hasPending))
                return null;
            return new EpicInstallation(
                artifactId,
                Text(entry, "namespace"),
                Text(entry, "itemId"),
                Text(entry, "dir"),
                Text(entry, "launchExecutable"),
                isComplete || (hasVersion && hasPending),
                Text(entry, "parentInstallationId") != null);
        }

        /// <summary>The catalog by item id, empty while it cannot be read.</summary>
        public static async Task<IReadOnlyDictionary<string, EpicItem>> ReadCatalogAsync(string root, CancellationToken cancellationToken)
        {
            var items = new Dictionary<string, EpicItem>(StringComparer.OrdinalIgnoreCase);
            using JsonDocument? document = await TryParseAsync(Path.Combine(root, "cache", "prod", "catalog-cache.json"), cancellationToken).ConfigureAwait(false);
            if (document == null || Member(document.RootElement, "items") is not { ValueKind: JsonValueKind.Object } all)
                return items;
            foreach (JsonProperty property in all.EnumerateObject())
            {
                if (Member(property.Value, "item") is not { ValueKind: JsonValueKind.Object } item ||
                    Member(item, "categories") is not { ValueKind: JsonValueKind.Array } categories)
                {
                    continue;
                }
                var paths = categories.EnumerateArray()
                    .Select(category => category.ValueKind == JsonValueKind.String ? category.GetString() : Text(category, "path"))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                bool isMain = Member(item, "mainGameItem") is not { ValueKind: not JsonValueKind.Null };
                IEnumerable<JsonElement> releases = Member(item, "releaseInfo") is { ValueKind: JsonValueKind.Array } list ? list.EnumerateArray() : [];
                items[property.Name] = new EpicItem(
                    property.Name,
                    Text(item, "namespace"),
                    Text(item, "title"),
                    isMain && paths.Contains("games") && !paths.Contains("addons") && !paths.Contains("engines"),
                    [.. releases.Select(release => Text(release, "appId")).OfType<string>()]);
            }
            return items;
        }

        /// <summary>The catalogs of the new launcher and of the old one, as far as they are there.</summary>
        public static IReadOnlyList<string> Catalogs()
        {
            var files = new List<string>();
            if (FindRoot() is { } root)
                files.Add(Path.Combine(root, "cache", "prod", "catalog-cache.json"));
            if (MadeUpRoot == null)
                files.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Epic", "EpicGamesLauncher", "Data", "Catalog", "catcache.bin"));
            return [.. files.Where(File.Exists)];
        }

        /// <summary>The pictures by item id and by app id. The first catalog that names a game counts.</summary>
        public static async Task<IReadOnlyDictionary<string, EpicArt>> ReadArtAsync(IReadOnlyList<string> catalogs, CancellationToken cancellationToken)
        {
            var art = new Dictionary<string, EpicArt>(StringComparer.OrdinalIgnoreCase);
            foreach (string file in catalogs)
            {
                // The old launcher's is a list in Base64, the new one's holds the same items under "items".
                bool isOld = file.EndsWith(".bin", StringComparison.OrdinalIgnoreCase);
                using JsonDocument? document = await TryParseAsync(file, cancellationToken, isOld).ConfigureAwait(false);
                if (document == null)
                    continue;
                IEnumerable<JsonElement> items =
                    isOld && document.RootElement.ValueKind == JsonValueKind.Array ? document.RootElement.EnumerateArray() :
                    Member(document.RootElement, "items") is { ValueKind: JsonValueKind.Object } all ? all.EnumerateObject().Select(entry => Member(entry.Value, "item") ?? default) :
                    [];
                foreach (JsonElement item in items)
                {
                    if (Member(item, "keyImages") is not { ValueKind: JsonValueKind.Array } images)
                        continue;
                    string? Picture(params string[] types) => types
                        .Select(type => images.EnumerateArray().Where(image => Text(image, "type") == type).Select(image => Text(image, "url")).FirstOrDefault())
                        .FirstOrDefault(url => url != null && url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));
                    var found = new EpicArt(Picture("DieselGameBoxTall"), Picture("DieselGameBox", "DieselGameBoxWide"), Picture("DieselGameBoxLogo"));
                    if (found is { Cover: null, Hero: null, Logo: null })
                        continue;
                    if (Text(item, "id") is { } id)
                        art.TryAdd(id, found);
                    if (Member(item, "releaseInfo") is not { ValueKind: JsonValueKind.Array } releases)
                        continue;
                    foreach (string app in releases.EnumerateArray().Select(release => Text(release, "appId")).OfType<string>())
                        art.TryAdd(app, found);
                }
            }
            return art;
        }

        /// <summary>The games of the account that was used last, empty while the list cannot be read.</summary>
        public static async Task<IReadOnlyList<EpicOwned>> ReadOwnedAsync(string root, CancellationToken cancellationToken)
        {
            var owned = new List<EpicOwned>();
            if (FindOwnedList(root) is not { } file)
                return owned;
            using JsonDocument? document = await TryParseAsync(file, cancellationToken).ConfigureAwait(false);
            if (document != null)
                Collect(document.RootElement, null, owned);
            return owned;
        }

        private static string? FindOwnedList(string root)
        {
            try
            {
                return new DirectoryInfo(Path.Combine(root, "cache", "prod", "account"))
                    .EnumerateDirectories()
                    .Select(account => new FileInfo(Path.Combine(account.FullName, "library-cache.json")))
                    .Where(file => file.Exists)
                    .MaxBy(file => file.LastWriteTimeUtc)?.FullName;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>
        /// Finds the entries wherever they are nested, because nothing documents the list. An entry names its game by an
        /// object or by "namespace:item:artifact"; a bare id is completed from the fields beside it, or from the key it stands under.
        /// </summary>
        private static void Collect(JsonElement element, string? key, List<EpicOwned> owned)
        {
            if (element.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement item in element.EnumerateArray())
                    Collect(item, null, owned);
                return;
            }
            if (element.ValueKind != JsonValueKind.Object)
                return;
            if (Member(element, "appId") is not { } id || Member(element, "owned") is null)
            {
                foreach (JsonProperty property in element.EnumerateObject())
                    Collect(property.Value, property.Name, owned);
                return;
            }
            if (!Flag(element, "owned"))
                return;

            JsonElement from = id.ValueKind == JsonValueKind.Object ? id : element;
            string? artifactId = Text(from, "artifactId") ?? Text(from, "appName") ?? Text(element, "appId");
            string? space = Text(from, "namespace") ?? Text(element, "namespace");
            string? itemId = Text(from, "itemId") ?? Text(from, "catalogItemId") ?? Text(element, "itemId") ?? Text(element, "catalogItemId");
            foreach (string? whole in new[] { artifactId, key })
            {
                if (whole?.Split(':') is [{ Length: > 0 } first, { Length: > 0 } second, { Length: > 0 } third])
                {
                    (space, itemId, artifactId) = (first, second, third);
                    break;
                }
            }
            if (artifactId != null)
                owned.Add(new EpicOwned(artifactId, space, itemId, Text(element, "title")));
        }

        /// <summary>The name Windows lists an installed game under.</summary>
        public static string? FindInstalledName(string artifactId) =>
            MadeUpRoot != null ? null : ReadUserValue($@"{UninstallRegistryKey}\EpicGames-{artifactId}", "DisplayName");

        private static async Task<JsonDocument?> TryParseAsync(string path, CancellationToken cancellationToken, bool isBase64 = false)
        {
            try
            {
                string content = await ReadAsync(path, cancellationToken).ConfigureAwait(false);
                return isBase64 ? JsonDocument.Parse(Convert.FromBase64String(content)) : JsonDocument.Parse(content);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or FormatException)
            {
                Debug.WriteLine($"[EpicLauncherFiles] {Path.GetFileName(path)} unreadable: {ex.Message}");
                return null;
            }
        }

        /// <summary>Never keeps the launcher from writing, renaming or deleting the file.</summary>
        private static async Task<string> ReadAsync(string path, CancellationToken cancellationToken)
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            return await reader.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        }

        private static string? ReadUserValue(string key, string name)
        {
            try
            {
                using RegistryKey? found = Registry.CurrentUser.OpenSubKey(key);
                return found?.GetValue(name) as string;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                return null;
            }
        }

        private static JsonElement? Member(JsonElement element, string name) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out JsonElement value) ? value : null;

        private static string? Text(JsonElement element, string name) =>
            Member(element, name) is { ValueKind: JsonValueKind.String } value && value.GetString()?.Trim() is { Length: > 0 } text ? text : null;

        private static bool Flag(JsonElement element, string name) => Member(element, name) is { ValueKind: JsonValueKind.True };
    }
}
