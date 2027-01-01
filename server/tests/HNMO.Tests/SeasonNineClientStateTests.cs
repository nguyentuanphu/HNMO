// <copyright file="SeasonNineClientStateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.GameLogic.Views;
using Moq;

/// <summary>
/// The Season 9 client settings the web game asks for (F5 58 / F5 59): the admin page's "Season 9 minimap" setting
/// reaches the web game, and only from an active Season 9 realm.
/// </summary>
[TestFixture]
public class SeasonNineClientStateTests
{
    /// <summary>The minimap setting is sent as it is set.</summary>
    /// <param name="minimap">The admin setting.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void TheMinimapSettingIsSent(bool minimap)
    {
        var plugIn = Create(enabled: true, seasonNine: true, minimap);
        Assert.That(plugIn.ClientStateJson(), Is.EqualTo($"{{\"v\":1,\"minimap\":{(minimap ? "true" : "false")}}}"));
    }

    /// <summary>Nothing is sent outside a Season 9 realm (Season 6.3, Arena), or with the systems off.</summary>
    /// <param name="enabled">Whether the Season 9 systems are on.</param>
    /// <param name="seasonNine">Whether the realm is a Season 9 realm.</param>
    [TestCase(true, false)]
    [TestCase(false, true)]
    public void NothingIsSentOutsideAnActiveSeasonNineRealm(bool enabled, bool seasonNine)
    {
        Assert.That(Create(enabled, seasonNine, minimap: false).ClientStateJson(), Is.Null);
    }

    private static SeasonNineSystemsPlugIn Create(bool enabled, bool seasonNine, bool minimap) => new()
    {
        Configuration = new SeasonNineSystemsConfiguration { Enabled = enabled, SeasonNineMinimapEnabled = minimap },
        IsSeasonNineRealm = () => seasonNine,
    };

    /// <summary>Switching Cash Shop off while a player is online pushes updated F5 59 state with cashShop=false.</summary>
    [Test]
    public async ValueTask ExecuteTaskAsync_BroadcastsClientStateWhenCashShopTogglesOffAsync()
    {
        var gameContext = (HNMO.GameLogic.GameContext)GameContextTestHelper.CreateGameContext();
        gameContext.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn { Configuration = new CashShopSettings() }, isActive: true);

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        await gameContext.AddPlayerAsync(player).ConfigureAwait(false);
        var view = Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoSeasonNineClientViewPlugIn>()!);

        var s9 = new SeasonNineSystemsPlugIn
        {
            Configuration = new SeasonNineSystemsConfiguration { Enabled = false },
            IsSeasonNineRealm = () => false,
        };

        await s9.ExecuteTaskAsync(gameContext).ConfigureAwait(false);
        view.Verify(v => v.ShowSeasonNineClientStateAsync(It.IsAny<string>()), Times.Never);

        gameContext.PlugInManager.DeactivatePlugIn<CashShopFeaturePlugIn>();
        await s9.ExecuteTaskAsync(gameContext).ConfigureAwait(false);

        view.Verify(
            v => v.ShowSeasonNineClientStateAsync(It.Is<string>(j => j.Contains("\"cashShop\":false", StringComparison.Ordinal))),
            Times.Once);
    }

    /// <summary>Per-context tracking ensures toggling Cash Shop on one game context does not suppress another context.</summary>
    [Test]
    public async ValueTask ExecuteTaskAsync_TracksCashShopStatePerGameContextAsync()
    {
        var gameContext1 = (HNMO.GameLogic.GameContext)GameContextTestHelper.CreateGameContext();
        var gameContext2 = (HNMO.GameLogic.GameContext)GameContextTestHelper.CreateGameContext();
        gameContext1.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn { Configuration = new CashShopSettings() }, isActive: true);
        gameContext2.FeaturePlugIns.AddPlugIn(new CashShopFeaturePlugIn { Configuration = new CashShopSettings() }, isActive: true);

        var player1 = await PlayerTestHelper.CreatePlayerAsync(gameContext1).ConfigureAwait(false);
        await gameContext1.AddPlayerAsync(player1).ConfigureAwait(false);
        var view1 = Mock.Get(player1.ViewPlugIns.GetPlugIn<IHnmoSeasonNineClientViewPlugIn>()!);

        var player2 = await PlayerTestHelper.CreatePlayerAsync(gameContext2).ConfigureAwait(false);
        await gameContext2.AddPlayerAsync(player2).ConfigureAwait(false);
        var view2 = Mock.Get(player2.ViewPlugIns.GetPlugIn<IHnmoSeasonNineClientViewPlugIn>()!);

        var s9 = new SeasonNineSystemsPlugIn
        {
            Configuration = new SeasonNineSystemsConfiguration { Enabled = false },
            IsSeasonNineRealm = () => false,
        };

        await s9.ExecuteTaskAsync(gameContext1).ConfigureAwait(false);
        await s9.ExecuteTaskAsync(gameContext2).ConfigureAwait(false);

        gameContext1.PlugInManager.DeactivatePlugIn<CashShopFeaturePlugIn>();
        await s9.ExecuteTaskAsync(gameContext1).ConfigureAwait(false);

        gameContext2.PlugInManager.DeactivatePlugIn<CashShopFeaturePlugIn>();
        await s9.ExecuteTaskAsync(gameContext2).ConfigureAwait(false);

        view1.Verify(
            v => v.ShowSeasonNineClientStateAsync(It.Is<string>(j => j.Contains("\"cashShop\":false", StringComparison.Ordinal))),
            Times.Once);
        view2.Verify(
            v => v.ShowSeasonNineClientStateAsync(It.Is<string>(j => j.Contains("\"cashShop\":false", StringComparison.Ordinal))),
            Times.Once);
    }
}
