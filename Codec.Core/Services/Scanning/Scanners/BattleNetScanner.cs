using Codec.Helpers;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Codec.Services.Scanning.Scanners
{
    /// <summary>
    /// A game as Battle.net knows it. Editions of one game share the <paramref name="Root"/>, and each has its own
    /// <paramref name="Folder"/> in it. <paramref name="SharesStart"/> says that another installed edition starts under the same name.
    /// </summary>
    public sealed record BattleNetGame(string Uid, string Name, string StartName, bool SharesStart, string Root, string Folder, bool IsInstalled, string? LookupName = null);

    /// <summary>
    /// Finds the games of Battle.net. They come into the library through its own list, so a scan only learns which folders
    /// are spoken for.
    /// </summary>
    public sealed class BattleNetScanner : PlatformScanner
    {
        /// <summary>The app itself and the service that installs for it stand in the same list as the games.</summary>
        private static readonly string[] OwnProducts = ["agent", "battle.net", "bna"];

        /// <summary>What was looked up, also without success, since reading the catalog means going through thousands of files.</summary>
        private static readonly ConcurrentDictionary<(string Catalog, string Uid), BattleNetTitle?> Titles = new();

        public override string PlatformName => PlatformSourceNames.BattleNet;

        public override async Task<List<GameCandidate>> ScanAsync(IProgress<string>? progress = null, CancellationToken cancellationToken = default)
        {
            foreach (BattleNetGame game in await ReadGamesAsync(_ => null, cancellationToken).ConfigureAwait(false))
            {
                if (game.IsInstalled && Directory.Exists(game.Root))
                    _knownLibraryPaths.Add(game.Root);
            }
            return [];
        }

        /// <summary>The games Battle.net has installed or is installing. Throws while its list cannot be read.</summary>
        /// <param name="known">The name and the start name of a game the library has already.</param>
        public static Task<IReadOnlyList<BattleNetGame>> ReadGamesAsync(Func<string, (string Name, string StartName)?> known, CancellationToken cancellationToken = default) =>
            ReadGamesAsync(BattleNetFiles.ProductList, BattleNetFiles.Catalog, known, cancellationToken);

        internal static async Task<IReadOnlyList<BattleNetGame>> ReadGamesAsync(
            string productList, string catalog, Func<string, (string Name, string StartName)?> known, CancellationToken cancellationToken)
        {
            IReadOnlyList<BattleNetProduct> all = await BattleNetFiles.ReadProductsAsync(productList, cancellationToken).ConfigureAwait(false) ?? [];
            List<BattleNetProduct> products = [.. all.Where(product => product.Root != null && !OwnProducts.Contains(product.Uid, StringComparer.OrdinalIgnoreCase))];
            foreach (BattleNetProduct product in products)
            {
                if (known(product.Uid) is { } title)
                    Titles[(catalog, product.Uid)] = new BattleNetTitle(title.Name, title.StartName);
            }
            if (products.Any(product => !Titles.ContainsKey((catalog, product.Uid))))
            {
                IReadOnlyDictionary<string, BattleNetTitle> titles = await BattleNetFiles.ReadCatalogAsync(catalog, cancellationToken).ConfigureAwait(false);
                foreach (BattleNetProduct product in products)
                    Titles.TryAdd((catalog, product.Uid), titles.GetValueOrDefault(product.Uid));
            }

            var games = products
                .Select(product => (Product: product, Title: Titles[(catalog, product.Uid)]))
                .Where(game => game.Title != null)
                .ToList();
            return [.. games.Select(game => new BattleNetGame(
                game.Product.Uid, game.Title!.Name, game.Title.StartName,
                games.Any(other => other != game && other.Product.IsInstalled && other.Title!.StartName == game.Title.StartName),
                game.Product.Root!, game.Product.Folder!, game.Product.IsInstalled, game.Title.LookupName))];
        }

        /// <summary>Where each product is and whether it is installed, by uid. Null while the list is missing or cannot be read.</summary>
        internal static async Task<IReadOnlyDictionary<string, (string Folder, bool IsInstalled)>?> ReadInstallsAsync(string productList, CancellationToken cancellationToken)
        {
            try
            {
                return (await BattleNetFiles.ReadProductsAsync(productList, cancellationToken).ConfigureAwait(false))?
                    .ToDictionary(product => product.Uid, product => (product.Folder ?? string.Empty, product.IsInstalled), StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return null;
            }
        }
    }
}
