using Codec.Services.Scanning.Scanners;
using Gameloop.Vdf;
using Gameloop.Vdf.Linq;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

namespace Codec.Services.Steam;

/// <summary>The account Steam is signed in with, by its id and the name Steam shows for it.</summary>
public sealed record SteamAccount(uint Id, string Name)
{
    private const ulong Individual = 76561197960265728UL;

    public ulong SteamId64 => Individual + Id;
}

/// <summary>A game the account can install: its own, or one that only the Steam family has.</summary>
public sealed record SteamGame(int AppId, string Name, bool IsFamily);

/// <summary>
/// The games of an account. While a licence names a package that Steam has not looked up yet, nothing can be said about a
/// game that is missing here.
/// </summary>
public sealed record SteamAccountGames(SteamAccount Account, IReadOnlyList<SteamGame> Games, bool KnowsEveryPackage, IReadOnlySet<int> UnknownApps)
{
    /// <summary>Whether a game that is missing here certainly does not belong to the account.</summary>
    public bool IsSureAbout(int appId) => KnowsEveryPackage && !UnknownApps.Contains(appId);
}

/// <summary>Finds out from Steam's own files which games its account has. Needs no sign-in and no network.</summary>
public static class SteamLocalLibrary
{
    /// <summary>The games of the account that is signed in, or null when Steam's files do not tell.</summary>
    public static SteamAccountGames? Read() =>
        SteamScanner.FindSteamRoot() is { } root && FindAccount(root) is { } account ? Read(root, account) : null;

    /// <summary>How far the account is with the achievements of these games, as far as Steam has looked that up on this PC.</summary>
    public static IReadOnlyDictionary<int, SteamAchievements> ReadAchievements(SteamAccount account, IEnumerable<int> appIds)
    {
        var found = new Dictionary<int, SteamAchievements>();
        if (SteamScanner.FindSteamRoot() is not { } root)
            return found;
        foreach (int appId in appIds.Distinct())
        {
            if (SteamAchievements.Read(root, account.Id, appId) is { } reached)
                found.Add(appId, reached);
        }
        return found;
    }

    internal static SteamAccountGames? Read(string root, SteamAccount account)
    {
        IReadOnlyList<SteamLicense> licenses;
        try
        {
            licenses = SteamLicenses.Read(SteamCatalog.ReadShared(Path.Combine(UserFolder(root, account.Id), "config", "licensecache")), account.Id);
        }
        catch (Exception ex) when (SteamCatalog.IsUnreadable(ex))
        {
            Debug.WriteLine($"[SteamLocalLibrary] Licences unreadable: {ex.Message}");
            return null;
        }

        HashSet<uint> own = PackagesOf(licenses, license => license.IsOwnedBy(account.Id));
        HashSet<uint> lent = PackagesOf(licenses, license => license.IsLentTo(account.Id));
        IReadOnlyDictionary<uint, IReadOnlyList<uint>> packages = SteamCatalog.ReadPackages(root, own.Union(lent).ToHashSet());
        HashSet<uint> AppsOf(HashSet<uint> ids) => ids.SelectMany(id => packages.GetValueOrDefault(id) ?? []).ToHashSet();
        HashSet<uint> ownApps = AppsOf(own);
        HashSet<uint> wanted = AppsOf(lent);
        wanted.UnionWith(ownApps);
        IReadOnlyDictionary<uint, SteamApp> apps = SteamCatalog.ReadApps(root, wanted);

        return new SteamAccountGames(
            account,
            apps.Values
                .Where(app => app.IsGame && (ownApps.Contains(app.Id) || !app.IsClosedToFamilies))
                .Select(app => new SteamGame((int)app.Id, app.Name, IsFamily: !ownApps.Contains(app.Id)))
                .OrderBy(game => game.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList(),
            own.Concat(lent).All(packages.ContainsKey),
            wanted.Where(id => !apps.ContainsKey(id)).Select(id => (int)id).ToHashSet());
    }

    private static HashSet<uint> PackagesOf(IEnumerable<SteamLicense> licenses, Func<SteamLicense, bool> which) =>
        licenses.Where(which).Select(license => license.PackageId).ToHashSet();

    internal static string UserFolder(string root, uint account) => Path.Combine(root, "userdata", account.ToString());

    /// <summary>The account that is signed in now, else the one Steam signs in by itself. Null when neither is known.</summary>
    internal static SteamAccount? FindAccount(string root)
    {
        (uint active, string? automatic) = ReadSession(root);
        List<(uint Id, string SignIn, string Name)> known = ReadAccounts(root);
        if (active == 0)
            active = known.FirstOrDefault(account => account.SignIn.Equals(automatic, StringComparison.OrdinalIgnoreCase)).Id;
        return active == 0 ? null : new SteamAccount(active, known.FirstOrDefault(account => account.Id == active).Name ?? string.Empty);
    }

    /// <summary>Steam keeps both in the registry. A made-up Steam, named by the variable CODEC_STEAM, has them in registry.vdf.</summary>
    private static (uint Active, string? Automatic) ReadSession(string root)
    {
        try
        {
            if (SteamScanner.MadeUpRoot != null || !OperatingSystem.IsWindows())
            {
                VObject? session = ReadText(Path.Combine(root, "registry.vdf"));
                return (uint.TryParse(Value(session, "ActiveUser"), out uint id) ? id : 0, Value(session, "AutoLoginUser"));
            }
            using RegistryKey? steam = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            using RegistryKey? process = steam?.OpenSubKey("ActiveProcess");
            return (process?.GetValue("ActiveUser") is int active ? unchecked((uint)active) : 0, steam?.GetValue("AutoLoginUser") as string);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[SteamLocalLibrary] Steam's account lookup failed: {ex.Message}");
            return (0, null);
        }
    }

    private static List<(uint Id, string SignIn, string Name)> ReadAccounts(string root)
    {
        var accounts = new List<(uint, string, string)>();
        try
        {
            foreach (VProperty user in (ReadText(Path.Combine(root, "config", "loginusers.vdf")) ?? []).Children<VProperty>())
            {
                if (!ulong.TryParse(user.Key, out ulong id) || user.Value is not VObject about || Value(about, "AccountName") is not { Length: > 0 } signIn)
                    continue;
                accounts.Add((unchecked((uint)id), signIn, Value(about, "PersonaName") is { Length: > 0 } name ? name : signIn));
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"[SteamLocalLibrary] Steam's list of accounts is unreadable: {ex.Message}");
        }
        return accounts;
    }

    private static VObject? ReadText(string path) =>
        File.Exists(path) ? VdfConvert.Deserialize(System.Text.Encoding.UTF8.GetString(SteamCatalog.ReadShared(path))).Value as VObject : null;

    private static string? Value(VObject? values, string name) =>
        values?.Children<VProperty>().FirstOrDefault(value => value.Key.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value?.ToString();
}
