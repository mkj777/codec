using Codec.Helpers;
using Codec.Models;
using Codec.Services.Steam;
using Xunit;

namespace Codec.Tests;

[Trait("Story", "US-061")]
[Trait("Story", "US-062")]
public sealed class SteamIntegrationTests
{
    [Fact]
    public void OwnedOnlySteamApp_CanInstallButCannotLaunch()
    {
        var game = new Game
        {
            ImportedFrom = "Steam",
            SteamID = 620,
            IsSteamOwned = true,
            IsInstalled = false
        };

        Assert.True(game.IsOwnedOnly);
        Assert.True(game.CanInstall);
        Assert.False(game.CanLaunch);
        Assert.Equal(0.48d, game.SidebarOpacity);
    }

    [Fact]
    public void InstalledSteamApp_CanLaunchButDoesNotOfferInstall()
    {
        var game = new Game
        {
            ImportedFrom = "Steam",
            SteamID = 620,
            IsSteamOwned = true,
            IsInstalled = true
        };

        Assert.True(game.CanLaunch);
        Assert.False(game.CanInstall);
        Assert.Equal(1d, game.SidebarOpacity);
    }

    [Fact]
    public void NotInstalledGame_FromAnySource_ReadsQuieterInTheRail()
    {
        var local = new Game { ImportedFrom = "Epic Games", IsInstalled = false };

        Assert.False(local.IsOwnedOnly);
        Assert.Equal(0.48d, local.SidebarOpacity);
    }

    [Fact]
    public void InstallStateChange_RaisesTheRailDim()
    {
        var game = new Game { IsInstalled = true };
        var raised = new List<string?>();
        game.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        game.IsInstalled = false;

        Assert.Contains(nameof(Game.IsNotInstalled), raised);
        Assert.Contains(nameof(Game.SidebarOpacity), raised);
        Assert.Equal(0.48d, game.SidebarOpacity);
    }

    [Fact]
    public void OwnedOnly_MarksExactlyWhatDisconnectingSteamHides()
    {
        var ownedOnly = new Game { IsSteamOwned = true, IsInstalled = false, SteamID = 10 };
        var installed = new Game { IsSteamOwned = true, IsInstalled = true, SteamID = 20 };
        var local = new Game { IsSteamOwned = false, IsInstalled = false };

        Assert.True(ownedOnly.IsOwnedOnly);
        Assert.False(installed.IsOwnedOnly);
        Assert.False(local.IsOwnedOnly);
    }

    [Fact]
    public void BuildSteamInstallUri_UsesSteamProtocol()
        => Assert.Equal("steam://install/730", LauncherUris.SteamInstall(730));

    [Theory]
    [InlineData("game", true)]
    [InlineData("Game", true)]
    [InlineData("tool", false)]
    [InlineData("application", false)]
    [InlineData("software", false)]
    [InlineData("dlc", false)]
    public void SteamSync_OnlyAcceptsGameAppType(string appType, bool expected)
        => Assert.Equal(expected, SteamAuthService.IsGameAppType(appType));
}
