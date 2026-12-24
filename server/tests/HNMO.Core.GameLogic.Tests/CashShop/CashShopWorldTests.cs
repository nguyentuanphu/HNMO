// <copyright file="CashShopWorldTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.CashShop;

using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.Persistence;
using HNMO.GameLogic.Views.Login;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.World;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for what the shop does by itself in a running game.</summary>
[TestFixture]
internal class CashShopWorldTests : GameContextTestBase
{
    private const string PointMessage = "BlueNormal: You received {0} Goblin Points for your play time.";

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
        var player = await this.EnterAsync().ConfigureAwait(false);
        await this.RunAsync(TimeSpan.Zero).ConfigureAwait(false);
        LogOf(player);
        await this.RunAsync(TimeSpan.FromSeconds(3580)).ConfigureAwait(false);
        await this.RunAsync(TimeSpan.FromSeconds(20)).ConfigureAwait(false);
        Assert.That(player.Account!.GoblinPoints, Is.Zero, "It's checked once a minute.");
        await this.RunAsync(TimeSpan.FromSeconds(40)).ConfigureAwait(false);
        Assert.That(LogOf(player), Has.Member(string.Format(null, PointMessage, 10)));
        Assert.That(player.Account.GoblinPoints, Is.EqualTo(10));
        await this.RunAsync(TimeSpan.FromMinutes(59)).ConfigureAwait(false);
        Assert.That(player.Account.GoblinPoints, Is.EqualTo(10));
        player.Account.GoblinPoints = int.MaxValue - 3;
        await this.RunAsync(TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        Assert.That(LogOf(player), Has.Member(string.Format(null, PointMessage, 3)));
        await this.RunAsync(TimeSpan.FromHours(1)).ConfigureAwait(false);
        Assert.That(LogOf(player), Has.None.StartsWith("BlueNormal"));
        player.Account.GoblinPoints = 0;
        await this.RunAsync(TimeSpan.FromSeconds(59)).ConfigureAwait(false);
        Assert.That(player.Account.GoblinPoints, Is.Zero);
        await this.RunAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);
        Assert.That(player.Account.GoblinPoints, Is.EqualTo(10), "The time wasn't lost.");
        await this.RunAsync(TimeSpan.FromMinutes(59)).ConfigureAwait(false);
        Assert.That(player.Account.GoblinPoints, Is.EqualTo(10), "It began again.");
        var id = ((Model.Account)player.Account).Id;
        var receipts = await player.PersistenceContext.GetCashShopCoinHistoryAsync(id, 0, 10).ConfigureAwait(false);
        Assert.That(receipts.Select(x => x.Amount), Is.EquivalentTo(new[] { 10, 3, 10 }));
        Assert.That(receipts.Select(x => x.Reference), Is.All.Match($"^playtime:{id:N}:[0-9a-f]{{32}}$"));
        Assert.That(CashShopBalanceReceipt.Read(receipts[0].Reason), Is.EqualTo(new CashShopBalanceDetails("account-balance-v1", "PlayTime", null)));
    }

    /// <summary>If the points can't be saved, they are given a minute later, and only once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PlayTimeNotSavedAsync()
    {
        var proxy = System.Reflection.DispatchProxy.Create<IPersistenceContextProvider, FailingProvider>();
        var provider = (FailingProvider)(object)proxy;
        (provider.Root, provider.Inner) = (provider, this.World.PersistenceContextProvider);
        this.World.PersistenceContextProvider = proxy;
        await this.Game.DisposeAsync().ConfigureAwait(false);
        this.Game = this.Create();
        var player = await this.EnterAsync().ConfigureAwait(false);
        await this.RunAsync(TimeSpan.Zero).ConfigureAwait(false);
        LogOf(player);
        provider.IsFailing = true;
        await this.RunAsync(TimeSpan.FromHours(1)).ConfigureAwait(false);
        Assert.That(player.Account!.GoblinPoints, Is.Zero);
        Assert.That(LogOf(player), Has.None.StartsWith("BlueNormal"));
        provider.IsFailing = false;
        await this.RunAsync(TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        Assert.That(player.Account.GoblinPoints, Is.EqualTo(10));
        var receipts = await player.PersistenceContext.GetCashShopCoinHistoryAsync(((Model.Account)player.Account).Id, 0, 10).ConfigureAwait(false);
        Assert.That(receipts.Select(x => x.Amount), Is.EqualTo(new[] { 10 }));
        await this.RunAsync(TimeSpan.FromMinutes(59)).ConfigureAwait(false);
        Assert.That(player.Account.GoblinPoints, Is.EqualTo(10));
        this.World.Logger.Errors.Clear();
    }

    /// <summary>Talking to an NPC doesn't matter. Leaving the world and a level which is too low do.</summary>
    /// <param name="reason">What happens after half of the time.</param>
    /// <param name="points">The points after the whole time.</param>
    /// <returns>The task.</returns>
    [TestCase("npc", 10)]
    [TestCase("level", 0)]
    [TestCase("left", 0)]
    public async Task PlayTimeBeginsAnewAsync(string reason, int points)
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        await this.RunAsync(TimeSpan.Zero).ConfigureAwait(false);
        await this.RunAsync(TimeSpan.FromMinutes(29)).ConfigureAwait(false);
        switch (reason)
        {
            case "npc":
                Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false), Is.True);
                break;
            case "level":
                this._plugIn.Configuration!.MinimumLevel = 400;
                break;
            default:
                var character = player.SelectedCharacter!;
                await new PlayerActions.LogoutAction().LogoutAsync(player, LogoutType.BackToCharacterSelection).ConfigureAwait(false);
                Assert.That(await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false), Is.True);
                Assert.That(await player.EnterWorldAsync(character).ConfigureAwait(false), Is.True);
                break;
        }

        await this.RunAsync(TimeSpan.FromMinutes(1)).ConfigureAwait(false);
        this._plugIn.Configuration!.MinimumLevel = 0;
        await this.RunAsync(TimeSpan.FromMinutes(31)).ConfigureAwait(false);
        Assert.That(player.Account!.GoblinPoints, Is.EqualTo(points));
        await this.RunAsync(TimeSpan.FromMinutes(60)).ConfigureAwait(false);
        Assert.That(player.Account.GoblinPoints, Is.EqualTo(points + 10));
    }

    /// <summary>Who gets no points.</summary>
    /// <param name="reason">The reason.</param>
    [TestCase("level")]
    [TestCase("bot")]
    [TestCase("off")]
    [TestCase("none")]
    public async Task NoPlayTimeAsync(string reason)
    {
        var player = await this.EnterAsync().ConfigureAwait(false);
        player.Account!.IsBot = reason == "bot";
        this._plugIn.Configuration!.MinimumLevel = reason == "level" ? 400 : 0;
        this._plugIn.Configuration.Points = reason == "none" ? 0 : 1;
        if (reason == "off")
        {
            this.World.PlugInManager.DeactivatePlugIn<CashShopFeaturePlugIn>();
        }

        await this.RunAsync(TimeSpan.Zero).ConfigureAwait(false);
        await this.RunAsync(TimeSpan.FromHours(2)).ConfigureAwait(false);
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
