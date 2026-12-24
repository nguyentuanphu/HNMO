// <copyright file="WarpTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions;

using System.Globalization;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the warp list and the gates between maps.</summary>
[TestFixture]
internal sealed class WarpTests : ActionTestBase
{
    /// <summary>Sets the language back.</summary>
    [TearDown]
    public void ResetCulture() => PlayerMessage.Culture = null;

    /// <summary>WARP-PK-COST-001 of the vectors, and other states.</summary>
    /// <param name="state">The state of the character.</param>
    /// <param name="isBattleZone">Whether the families fight on the map.</param>
    /// <param name="costs">The price of the list.</param>
    /// <param name="money">The money of the player.</param>
    /// <param name="left">What is left.</param>
    /// <param name="isPaid">Whether the player goes.</param>
    [TestCase(HeroState.PlayerKiller1stStage, true, 10000, 1500000, 1480000, true)]
    [TestCase(HeroState.PlayerKiller1stStage, false, 10000, 1500000, 1000000, true)]
    [TestCase(HeroState.PlayerKiller2ndStage, false, 10000, 500000, 0, true)]
    [TestCase(HeroState.PlayerKillWarning, false, 10000, 1500000, 1490000, true)]
    [TestCase(HeroState.Normal, true, 10000, 10000, 0, true)]
    [TestCase(HeroState.Normal, false, 10000, 9999, 9999, false)]
    [TestCase(HeroState.PlayerKiller1stStage, false, 50000000, 1500000, 1500000, false)]
    [TestCase(HeroState.Normal, false, -5, 100, 100, true)]
    public async Task PriceAsync(HeroState state, bool isBattleZone, int costs, int money, int left, bool isPaid)
    {
        this.World.WarpRules = new Rules();
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, GensFeaturePlugIn>();
        this.World.PlugInManager.GetActivePlugInsOf<IFeaturePlugIn>().OfType<GensFeaturePlugIn>().Single().Configuration = new() { BattleZoneMapNumbers = [isBattleZone ? this.World.SecondMap.Definition.Number : (short)77] };
        this.World.Configuration.MaximumInventoryMoney = 2000000;
        this.Player.SelectedCharacter!.State = state;
        this.Money = money;
        await this.WarpAsync(costs).ConfigureAwait(false);
        Assert.That((this.Player.Inventory!.ItemStorage.Money, this.Player.CurrentMap is null), Is.EqualTo((left, isPaid)));
        var log = this.Views.TakeLog();
        Assert.That(log.Contains("map"), Is.EqualTo(isPaid));
        Assert.That(log.Contains($"BlueNormal: {PlayerMessage.NotEnoughMoneyToProceed}"), Is.EqualTo(!isPaid));
    }

    /// <summary>WARP-LEVEL-REDUCTION-001 of the vectors: some classes need a lower level, but not less than 400 for the highest maps.</summary>
    /// <param name="requirement">The level of the map.</param>
    /// <param name="reduction">The reduction of the class in percent.</param>
    /// <param name="needed">The level which is really needed.</param>
    [TestCase(150, 33, 100)]
    [TestCase(400, 33, 400)]
    [TestCase(150, 0, 150)]
    public async Task LevelAsync(int requirement, int reduction, int needed)
    {
        this.World.Class.LevelWarpRequirementReductionPercent = reduction;
        var gate = this.Gate(100, 100);
        gate.LevelRequirement = (short)requirement;
        this.SetLevel(needed - 1);
        var text = $"BlueNormal: {PlayerMessage.LevelTooLowToEnterMap}";
        await this.WarpAsync(0, requirement).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { text }));
        await this.EnterAsync(gate).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EquivalentTo(new[] { text, "map failed" }));
        this.SetLevel(1);
        await this.EnterAsync(gate).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Does.Contain("map"));
        Assert.That(this.Player.CurrentMap, Is.Null);
    }

    /// <summary>Other mounts can be ridden in Atlans, and these two on other maps.</summary>
    /// <param name="group">The group of the mount.</param>
    /// <param name="number">The number of the mount.</param>
    /// <param name="map">The number of the map.</param>
    /// <param name="slot">Where the mount is.</param>
    [TestCase(13, 4, 7, 8)]
    [TestCase(12, 2, 7, 8)]
    [TestCase(13, 2, 8, 8)]
    [TestCase(13, 3, 7, Bag)]
    public async Task RideAsync(int group, int number, int map, int slot)
    {
        var mount = this.Kind(EquipmentSlots.PetSlot);
        (mount.Group, mount.Number) = ((byte)group, (short)number);
        await this.AddAsync((byte)slot, mount).ConfigureAwait(false);
        this.World.SecondMap.Definition.Number = (short)map;
        Assert.That(WarpRules.Instance.GetRefusal(this.Player, this.World.SecondMap.Definition), Is.Null);
    }

    /// <summary>WARP-GUARD-TRADE-001 of the vectors, and the other states in which nobody can warp.</summary>
    /// <param name="obstacle">What is in the way.</param>
    /// <param name="culture">The language.</param>
    /// <param name="text">The text for the player.</param>
    [TestCase("trade", "en", "Close the trade before you warp.")]
    [TestCase("trade", "vi", "Hãy đóng giao dịch trước khi dịch chuyển.")]
    [TestCase("request", "en", "Close the trade before you warp.")]
    [TestCase("button", "en", "Close the trade before you warp.")]
    [TestCase("dead", "en", "You can't warp while you are dead.")]
    [TestCase("dead", "vi", "Bạn không thể dịch chuyển khi đã chết.")]
    [TestCase("realm", "en", "This map isn't available here.")]
    [TestCase("value", "en", "You are missing something to enter this map: Current Health")]
    [TestCase("Uniria", "en", "ATLANS")]
    [TestCase("Dinorant", "en", "ATLANS")]
    [TestCase("arena", "en", "realm")]
    public async Task ObstacleAsync(string obstacle, string culture, string text)
    {
        PlayerMessage.Culture = CultureInfo.GetCultureInfo(culture);
        var state = this.Player.PlayerState;
        switch (obstacle)
        {
            case "dead":
                await this.KillAsync().ConfigureAwait(false);
                break;
            case "realm":
                this.World.Realm = RealmKind.Classic;
                this.World.SecondMap.Definition.Number = 30;
                break;
            case "value":
                var requirement = ModelBuilder.Requirement(Stats.CurrentHealth, 1000);
                requirement.Attribute!.Designation = "Current Health";
                this.World.SecondMap.Definition.MapRequirements.Add(requirement);
                break;
            case "Uniria" or "Dinorant":
                var mount = this.Kind(EquipmentSlots.PetSlot);
                (mount.Group, mount.Number) = (13, (short)(obstacle == "Uniria" ? 2 : 3));
                await this.AddAsync(EquipmentSlots.PetSlot, mount).ConfigureAwait(false);
                this.World.SecondMap.Definition.Number = 7;
                text = PlayerMessage.AtlansNoRiding;
                break;
            case "arena":
                this.Restrictions.Refused.Add(RestrictedAction.Warp);
                break;
            default:
                await state.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false);
                if (obstacle != "request")
                {
                    await state.TryAdvanceToAsync(PlayerState.TradeOpened).ConfigureAwait(false);
                }

                if (obstacle == "button")
                {
                    await state.TryAdvanceToAsync(PlayerState.TradeButtonPressed).ConfigureAwait(false);
                }

                break;
        }

        this.Views.TakeLog();
        await this.WarpAsync(5).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { $"BlueNormal: {text}" }));
        await this.EnterAsync(this.Gate(100, 100)).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EquivalentTo(new[] { $"BlueNormal: {text}", "map failed" }));
        Assert.That((this.Player.CurrentMap, this.Player.Inventory!.ItemStorage.Money), Is.EqualTo((this.World.FirstMap, 500)));
    }

    /// <summary>WARP-GATE-TOLERANCE-001 of the vectors, moved to free tiles: 12 tiles around the gate are near enough.</summary>
    /// <param name="x">The distance of the player.</param>
    /// <param name="y">The other distance.</param>
    /// <param name="isNear">Whether that's near enough.</param>
    [TestCase(12, 12, true)]
    [TestCase(13, 12, false)]
    [TestCase(12, 13, false)]
    [TestCase(-12, -12, true)]
    [TestCase(-13, 0, false)]
    [TestCase(0, -13, false)]
    public async Task ToleranceAsync(int x, int y, bool isNear)
    {
        await this.EnterAsync(this.Gate(100 - x, 100 - y)).ConfigureAwait(false);
        Assert.That(this.Player.CurrentMap is null, Is.EqualTo(isNear));
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { isNear ? "map" : "map failed" }));
    }

    /// <summary>A gate of another map, one without a destination and one without a free tile lead nowhere.</summary>
    [Test]
    public async Task NowhereAsync()
    {
        var gate = this.Gate(100, 100);
        this.World.FirstMap.Definition.EnterGates.Clear();
        await this.EnterAsync(gate).ConfigureAwait(false);
        await this.EnterAsync(new Model.EnterGate { Id = Guid.NewGuid() }).ConfigureAwait(false);
        await new WarpAction().WarpToAsync(this.Player, new Model.WarpInfo { Id = Guid.NewGuid() }).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "map failed", "map failed" }));
        await new WarpAction().WarpToAsync(this.Player, new Model.WarpInfo { Id = Guid.NewGuid(), Costs = 5, Gate = PlayerWorld.Gate(this.World.SecondMap, 50, 5, 50, 5) }).ConfigureAwait(false);
        Assert.That(this.Player.Inventory!.ItemStorage.Money, Is.EqualTo(500));
        await this.Player.RemoveFromGameAsync().ConfigureAwait(false);
        this.Views.TakeLog();
        await this.WarpAsync(5).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.Empty);
    }

    /// <summary>A plug-in can keep the player where it is.</summary>
    /// <param name="isCancelled">Whether it does.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task PlugInAsync(bool isCancelled)
    {
        var plugIn = new Listener { IsCancelled = isCancelled };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IWarpGateEnteringPlugIn>(plugIn);
        await this.EnterAsync(this.Gate(100, 100)).ConfigureAwait(false);

        // The client loads the map again where the player stands, so that its loading screen ends.
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "map" }));
        await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((this.Player.CurrentMap, this.Player.Position == new Point(100, 100)), Is.EqualTo((isCancelled ? this.World.FirstMap : this.World.SecondMap, isCancelled)));
        await this.WarpAsync(5).ConfigureAwait(false);
        Assert.That(this.Player.Inventory!.ItemStorage.Money, Is.EqualTo(isCancelled ? 500 : 495));
        Assert.That(plugIn.Maps, Is.EqualTo(new[] { this.World.SecondMap.Definition, this.World.SecondMap.Definition }));
    }

    /// <summary>Who doesn't pay for the hunting ground of the castle stays where it is.</summary>
    /// <param name="number">The number of the map behind the gate.</param>
    /// <param name="isPaid">Whether the player pays.</param>
    /// <param name="calls">How often the player is asked.</param>
    [TestCase((short)31, true, 1)]
    [TestCase((short)31, false, 1)]
    [TestCase((short)30, false, 0)]
    public async Task HuntingGroundAsync(short number, bool isPaid, int calls)
    {
        var taxes = new Taxes(isPaid);
        this.World.CastleSiegeTaxes = taxes;
        this.World.SecondMap.Definition.Number = number;
        this.World.AddMap(this.World.SecondMap);
        await this.EnterAsync(this.Gate(100, 100)).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "map" }));
        await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        var stays = calls > 0 && !isPaid;
        Assert.That((this.Player.CurrentMap, taxes.Calls), Is.EqualTo((stays ? this.World.FirstMap : this.World.SecondMap, calls)));
        Assert.That(this.Player.Position == new Point(100, 100), Is.EqualTo(stays));
    }

    private Task WarpAsync(int costs, int level = 0)
        => new WarpAction().WarpToAsync(this.Player, new Model.WarpInfo { Id = Guid.NewGuid(), Costs = costs, LevelRequirement = level, Gate = PlayerWorld.Gate(this.World.SecondMap, 5, 5, 5, 5) }).AsTask();

    private Task EnterAsync(EnterGate gate) => new WarpGateAction().EnterGateAsync(this.Player, gate).AsTask();

    /// <summary>Makes a gate on one tile of the first map.</summary>
    private Model.EnterGate Gate(int x, int y)
    {
        var result = new Model.EnterGate { Id = Guid.NewGuid(), X1 = (byte)x, Y1 = (byte)y, X2 = (byte)x, Y2 = (byte)y, TargetGate = PlayerWorld.Gate(this.World.SecondMap, 5, 5, 5, 5) };
        this.World.FirstMap.Definition.EnterGates.Add(result);
        return result;
    }

    private void SetLevel(int added) => this.Player.Attributes!.AddElement(new SimpleElement(added, AggregateType.AddRaw), Stats.Level);

    private sealed class Rules : IWarpRules
    {
        public string? GetRefusal(Player player, GameMapDefinition map) => null;
    }

    private sealed class Taxes(bool isPaid) : ICastleSiegeTaxProvider
    {
        public int Calls { get; private set; }

        public ValueTask<bool> TryPayStoreCostAsync(Player player, long cost) => new(false);

        public ValueTask<bool> TryPayChaosCostAsync(Player player, long cost) => new(false);

        public ValueTask<bool> TryPayHuntEntryFeeAsync(Player player)
        {
            this.Calls++;
            return new(isPaid);
        }
    }

    [System.Runtime.InteropServices.Guid("5E8D4E0B-6A57-4B0F-8A8E-5B9C4E3F1D27")]
    private sealed class Listener : IWarpGateEnteringPlugIn
    {
        public bool IsCancelled { get; init; }

        public List<GameMapDefinition?> Maps { get; } = [];

        public ValueTask WarpGateEnteringAsync(WarpGateEnteringArgs args)
        {
            Assert.That(args.Player.IsAlive, Is.True);
            this.Maps.Add(args.Gate.Map);
            args.Cancel = this.IsCancelled;
            return default;
        }
    }
}
