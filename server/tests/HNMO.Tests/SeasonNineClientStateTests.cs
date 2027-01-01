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

    /// <summary>Minimal pre-character realm identity omits account/character/feature fields and preserves season=s6 for Arena.</summary>
    [Test]
    public void BuildRealmIdentityJson_ContainsOnlyMinimalRealmFieldsForAllSeasons()
    {
        var gameContext = (HNMO.GameLogic.GameContext)GameContextTestHelper.CreateGameContext();
        var s6Json = SeasonNineSystemsPlugIn.BuildRealmIdentityJson(gameContext);
        Assert.That(s6Json, Does.Contain("\"season\":\"s6\""));
        Assert.That(s6Json, Does.Contain("\"realm\":\"s6\""));
        Assert.That(s6Json, Does.Contain("\"isClassic\":false"));
        Assert.That(s6Json, Does.Contain("\"isArena\":false"));
        Assert.That(s6Json, Does.Not.Contain("muHelperPolicy"));
        Assert.That(s6Json, Does.Not.Contain("windowsOff"));
        Assert.That(s6Json, Does.Not.Contain("vipLevel"));
        Assert.That(s6Json, Does.Not.Contain("cashShop"));
        Assert.That(s6Json, Does.Not.Contain("payments"));

        var s9GameContext = (HNMO.GameLogic.GameContext)GameContextTestHelper.CreateGameContext(
            new[]
            {
                new HNMO.PlugIns.PlugInConfiguration
                {
                    TypeId = typeof(SeasonNineSystemsPlugIn).GUID,
                    IsActive = true,
                    CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(new SeasonNineSystemsConfiguration { Enabled = true, SeasonNineMinimapEnabled = true }),
                },
            });
        SeasonNineSystemsPlugIn.Get(s9GameContext)!.IsSeasonNineRealm = () => true;
        var s9Json = SeasonNineSystemsPlugIn.BuildRealmIdentityJson(s9GameContext);
        Assert.That(s9Json, Does.Contain("\"season\":\"s9\""));
        Assert.That(s9Json, Does.Contain("\"realm\":\"s9\""));
        Assert.That(s9Json, Does.Contain("\"isClassic\":false"));
        Assert.That(s9Json, Does.Contain("\"isArena\":false"));
        Assert.That(s9Json, Does.Not.Contain("vipLevel"));
    }

    /// <summary>Pre-character F5 58 answers once per logged-in connection with minimal realm identity and ignores unauthenticated or repeated requests.</summary>
    [Test]
    public async ValueTask PreCharacterRequestHandler_AnswersOnceAfterLoginOnlyAsync()
    {
        var gameContext = (HNMO.GameLogic.GameContext)GameContextTestHelper.CreateGameContext();
        var player = new PreCharacterTestPlayer(gameContext)
        {
            Account = new HNMO.DataModel.Entities.Account(),
        };
        var view = Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoSeasonNineClientViewPlugIn>()!);
        var handler = new HNMO.GameServer.MessageHandler.HnmoSeasonNineClientRequestHandlerPlugIn();

        // First call with logged-in account answers once with minimal identity.
        await handler.HandlePacketAsync(player, Memory<byte>.Empty).ConfigureAwait(false);
        view.Verify(
            v => v.ShowSeasonNineClientStateAsync(It.Is<string>(j =>
                j.Contains("\"realm\":\"s6\"", StringComparison.Ordinal) &&
                !j.Contains("vipLevel", StringComparison.Ordinal))),
            Times.Once);

        // Second call before character select is suppressed (one answer per connection).
        await handler.HandlePacketAsync(player, Memory<byte>.Empty).ConfigureAwait(false);
        view.Verify(v => v.ShowSeasonNineClientStateAsync(It.IsAny<string>()), Times.Once);

        // Unauthenticated player (no Account) receives nothing.
        var unauthPlayer = new PreCharacterTestPlayer(gameContext);
        var unauthView = Mock.Get(unauthPlayer.ViewPlugIns.GetPlugIn<IHnmoSeasonNineClientViewPlugIn>()!);
        await handler.HandlePacketAsync(unauthPlayer, Memory<byte>.Empty).ConfigureAwait(false);
        unauthView.Verify(v => v.ShowSeasonNineClientStateAsync(It.IsAny<string>()), Times.Never);
    }

    private sealed class PreCharacterTestPlayer : HNMO.GameLogic.Player
    {
        public PreCharacterTestPlayer(HNMO.GameLogic.IGameContext gameContext)
            : base(gameContext)
        {
        }

        protected override HNMO.PlugIns.ICustomPlugInContainer<IViewPlugIn> CreateViewPlugInContainer()
            => new MockViewPlugInContainer();
    }
}
