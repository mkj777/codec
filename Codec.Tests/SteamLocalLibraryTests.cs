using Codec.Services.Steam;
using SteamKit2;
using Xunit;

namespace Codec.Tests;

[Trait("Story", "US-060")]
[Collection(nameof(Prd.AppDataCollection))]
public sealed class SteamLocalLibraryTests : IDisposable
{
    private readonly MadeUpSteam _steam = new();

    public void Dispose() => _steam.Dispose();

    private static string Show(SteamAccountGames? games) =>
        string.Join(", ", games!.Games.Select(game => $"{game.AppId}{(game.IsFamily ? " family" : "")}"));

    /// <summary>Written by scripts/steam.mjs, which has its own code for the format.</summary>
    [Fact]
    public void ALicenceFile_IsReadAsSteamHidesIt()
    {
        byte[] file = Convert.FromBase64String("LSJOYlA6TW8zZFGDW+1zBkI1NZlJYiwcPgGdLelPU3l6Nt4ufjVyZw6ZUM9jAU97KKx5dbGkTmczENNJ3FM2xWHDjA==");

        IReadOnlyList<SteamLicense> licenses = SteamLicenses.Read(file, 1001);

        Assert.Equal([0u, 620u, 400u, 500u], licenses.Select(license => license.PackageId));
        Assert.Equal([620u, 400u], licenses.Where(license => license.IsOwnedBy(1001)).Select(license => license.PackageId));
        Assert.Equal(500u, Assert.Single(licenses, license => license.IsLentTo(1001)).PackageId);
        Assert.Throws<InvalidDataException>(() => SteamLicenses.Read(file, 1002));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyGamesOfTheAccountAndItsFamily_AreFound(bool isSpread)
    {
        _steam.License(0).License(1).License(2).Lent(3).Lent(4).License(5, MadeUpSteam.Relative).License(6, type: ELicenseType.NoLicense)
            .Package(0, 90).Package(1, 10, 11, 12).Package(2, 20).Package(3, 20, 30, 31).Package(4, 40).Package(5, 50).Package(6, 60).Package(7, 70)
            .App(10, "Game Ü").App(11, "Tool", "Tool").App(12, "Demo", "demo").App(20, "Both", "game").App(30, "Lent").App(31, "Closed", isClosedToFamilies: true)
            .App(40, "Music", "Music").App(50, "Not lent").App(60, "No licence").App(70, "Not owned").App(90, "Everybody's");

        SteamAccountGames? games = _steam.Read(isSpread);

        Assert.Equal("20, 10, 30 family", Show(games));
        Assert.Equal("Game Ü", games!.Games[1].Name);
        Assert.True(games.KnowsEveryPackage);
        Assert.Empty(games.UnknownApps);
    }

    [Theory]
    [InlineData(ELicenseFlags.Expired)]
    [InlineData(ELicenseFlags.CancelledByUser)]
    [InlineData(ELicenseFlags.CancelledByAdmin)]
    [InlineData(ELicenseFlags.CancelledByFriendlyFraudLock)]
    [InlineData(ELicenseFlags.NotActivated)]
    [InlineData(ELicenseFlags.PendingRefund)]
    public void ALicenceThatIsNotValid_GivesNoGame(ELicenseFlags flags)
    {
        _steam.License(1, flags: flags).Lent(2, flags).License(3, flags: ELicenseFlags.Renew).Game(1, "One").Game(2, "Two").Game(3, "Three");

        Assert.Equal("3", Show(_steam.Read()));
    }

    [Fact]
    public void WhatSteamDoesNotKnowYet_IsReportedAsUnknown()
    {
        _steam.License(1).License(2).Package(1, 10, 11).App(10, "Game");

        SteamAccountGames games = _steam.Read()!;

        Assert.Equal("10", Show(games));
        Assert.False(games.KnowsEveryPackage);
        Assert.Equal([11], games.UnknownApps);
        Assert.False(games.IsSureAbout(99));

        _steam.Package(2, 20).App(20, "New");
        games = _steam.Read()!;
        Assert.Equal("10, 20", Show(games));
        Assert.True(games.IsSureAbout(99));
        Assert.False(games.IsSureAbout(11));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ADamagedFile_IsNeverTakenForAnAnswer(bool isSpread)
    {
        _steam.License(1).License(2).Game(1, "One").Game(2, "Two");
        Assert.Equal("1, 2", Show(_steam.Read(isSpread)));
        var account = new SteamAccount(MadeUpSteam.Account, "");
        string apps = isSpread ? _steam.ShardFile(1) : _steam.AppFile;

        foreach (string path in new[] { _steam.LicenseFile, _steam.PackageFile, apps })
        {
            byte[] whole = File.ReadAllBytes(path);
            byte[] other = [.. whole];
            other[0] ^= 1;
            foreach (byte[] broken in new[] { [], whole[..3], whole[..^9], whole[..(whole.Length / 2)], other })
            {
                File.WriteAllBytes(path, broken);
                SteamAccountGames? games = SteamLocalLibrary.Read(_steam.Root, account);
                if (path == _steam.LicenseFile)
                    Assert.Null(games);
                else
                    Assert.False(games!.IsSureAbout(1) && games.Games.All(game => game.AppId != 1), $"{Path.GetFileName(path)} with {broken.Length} bytes");
            }
            File.Delete(path);
            Assert.False(SteamLocalLibrary.Read(_steam.Root, account)?.IsSureAbout(1) ?? false);
            File.WriteAllBytes(path, whole);
        }
        Assert.Equal("1, 2", Show(SteamLocalLibrary.Read(_steam.Root, account)));
    }

    [Theory]
    [InlineData(1002u, "first", 1002u, "second")]
    [InlineData(1001u, null, 1001u, "Player Ü")]
    [InlineData(0u, "FIRST", 1001u, "Player Ü")]
    [InlineData(0u, "", 0u, null)]
    [InlineData(4000u, null, 4000u, "")]
    public void TheAccount_IsTheActiveOneOrTheOneSteamSignsInByItself(uint active, string? automatic, uint expected, string? name)
    {
        string? before = Environment.GetEnvironmentVariable("CODEC_STEAM");
        Environment.SetEnvironmentVariable("CODEC_STEAM", _steam.Root);
        try
        {
            _steam.SignIn(active, automatic);
            SteamAccount? account = SteamLocalLibrary.FindAccount(_steam.Root);
            Assert.Equal((expected, name), (account?.Id ?? 0, account?.Name));
            _steam.License(1).Game(1, "One").Write();
            Assert.Equal(expected == MadeUpSteam.Account, SteamLocalLibrary.Read() != null);
        }
        finally
        {
            Environment.SetEnvironmentVariable("CODEC_STEAM", before);
        }
    }

    [Fact]
    [Trait("Story", "US-062")]
    public void Achievements_AreCountedAcrossTheirGroups()
    {
        _steam.Achievements(10, (32, -1), (5, 0b10010), (3, 0b11000));
        _steam.Achievements(11);

        Assert.Equal(new SteamAchievements(34, 40), SteamAchievements.Read(_steam.Root, MadeUpSteam.Account, 10));
        Assert.Null(SteamAchievements.Read(_steam.Root, MadeUpSteam.Account, 11));
        Assert.Null(SteamAchievements.Read(_steam.Root, 1002, 10));
        Assert.Null(SteamAchievements.Read(_steam.Root, MadeUpSteam.Account, 12));
        string schema = Path.Combine(_steam.Root, "appcache", "stats", "UserGameStatsSchema_10.bin");
        File.WriteAllBytes(schema, File.ReadAllBytes(schema)[..40]);
        Assert.Null(SteamAchievements.Read(_steam.Root, MadeUpSteam.Account, 10));
    }
}
