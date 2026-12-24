// <copyright file="CashShopWorldTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CashShop;

using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for what the shop does by itself in a running game.</summary>
[TestFixture]
internal class CashShopWorldTests : GameContextTestBase
{
    private const string PointMessage = "BlueNormal: You get {0} Goblin Points for your play time.";

    private readonly GoblinPointsForPlayTimePlugIn _plugIn = new() { Configuration = new() };

    /// <summary>Switches the shop on.</summary>
    [SetUp]
    public void SetUpShop()
    {
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, CashShopFeaturePlugIn>();
        this.World.Configuration.CashShopConfiguration = new Model.CashShopConfiguration { Id = Guid.NewGuid(), ScriptYear = 2026, BannerYear = 2025 };
        this._plugIn.Configuration = new();
    }

    /// <summary>The versions are shown to who comes into the world, except in the Arena and without a shop.</summary>
    /// <param name="realm">The realm.</param>
    /// <param name="isOn">Whether there is a shop.</param>
    /// <param name="isShown">Whether they are shown.</param>
    [TestCase(RealmKind.SeasonSix, true, true)]
    [TestCase(RealmKind.SeasonNine, true, true)]
    [TestCase(RealmKind.Classic, false, false)]
    [TestCase(RealmKind.Arena, true, false)]
    public async Task VersionsAsync(RealmKind realm, bool isOn, bool isShown)
    {
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this.Game = this.Create(realm: realm);
        this.World.PlugInManager.RegisterPlugIn<IPlayerStateChangedPlugIn, CashShopVersionPlugIn>();
        if (!isOn)
        {
            this.World.PlugInManager.DeactivatePlugIn<CashShopFeaturePlugIn>();
        }

        var player = await this.EnterAsync().ConfigureAwait(false);
        await Task.Delay(50).ConfigureAwait(false);
        Assert.That(LogOf(player).Count(x => x == "shop version 2026/2025"), Is.EqualTo(isShown ? 1 : 0));
    }

    /// <summary>There is a point for each quarter of an hour, up to the limit of the day.</summary>
    [Test]
    public async Task PlayTimeAsync()
    {
        this._plugIn.Configuration!.Points = 2;
        this._plugIn.Configuration.MaximumPointsPerDay = 5;
        this.World.Clock.Advance((new DateTime(2026, 3, 1, 1, 0, 0, DateTimeKind.Utc) - this.World.Clock.UtcNow).TotalMilliseconds);
        var player = await this.EnterAsync().ConfigureAwait(false);
        await this.RunAsync(TimeSpan.Zero).ConfigureAwait(false);
        LogOf(player);
        await this.RunAsync(TimeSpan.FromSeconds(899)).ConfigureAwait(false);
        Assert.That(player.Account!.GoblinPoints, Is.Zero);
        await this.RunAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        Assert.That(LogOf(player), Has.Member(string.Format(null, PointMessage, 2)));
        await this.RunAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        Assert.That(player.Account.GoblinPoints, Is.EqualTo(2));
        foreach (var expected in new[] { 4, 5, 5 })
        {
            await this.RunAsync(TimeSpan.FromMinutes(15)).ConfigureAwait(false);
            Assert.That(player.Account.GoblinPoints, Is.EqualTo(expected));
        }

        await this.RunAsync(TimeSpan.FromDays(1)).ConfigureAwait(false);
        Assert.That(player.Account.GoblinPoints, Is.EqualTo(7));
        var receipts = await player.PersistenceContext.GetRecentAssetOperationsAsync(((Model.Account)player.Account).Id, 10).ConfigureAwait(false);
        Assert.That(receipts.Select(x => x.Kind), Is.EqualTo(Enumerable.Repeat("cashshop-playtime", 4)));
    }

    /// <summary>Who gets no points.</summary>
    /// <param name="reason">The reason.</param>
    [TestCase("level")]
    [TestCase("bot")]
    [TestCase("arena")]
    [TestCase("off")]
    [TestCase("none")]
    public async Task NoPlayTimeAsync(string reason)
    {
        if (reason == "arena")
        {
            await this.Game.DisposeAsync().ConfigureAwait(false);
            this.Game = this.Create(realm: RealmKind.Arena);
        }

        var player = await this.EnterAsync().ConfigureAwait(false);
        player.Account!.IsBot = reason == "bot";
        this._plugIn.Configuration!.MinimumLevel = reason == "level" ? 400 : 0;
        this._plugIn.Configuration.Points = reason == "none" ? 0 : 1;
        if (reason == "off")
        {
            this.World.PlugInManager.DeactivatePlugIn<CashShopFeaturePlugIn>();
        }

        await this.RunAsync(TimeSpan.Zero).ConfigureAwait(false);
        await this.RunAsync(TimeSpan.FromHours(1)).ConfigureAwait(false);
        Assert.That(player.Account.GoblinPoints, Is.Zero);
    }

    private static string[] LogOf(Player player) => ((PlayerViews)player.ViewPlugIns).TakeLog();

    private async Task RunAsync(TimeSpan time)
    {
        this.World.Clock.Advance(time.TotalMilliseconds);
        await this._plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        await Task.Delay(30).ConfigureAwait(false);
    }
}
