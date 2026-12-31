// <copyright file="JewelUseTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Consumption;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the jewels and stones which change other items.</summary>
[TestFixture]
internal class JewelUseTests : ConsumptionTestBase
{
    private const short Bless = 13;
    private const short Soul = 14;
    private const short Life = 16;
    private const short Harmony = 42;
    private const short LowerStone = 43;
    private const short HigherStone = 44;

    /// <summary>The levels which jewels give (UPG-BLESS-001, UPG-SOUL-001 to 003). The client is told of a failure too.</summary>
    /// <param name="jewel">The jewel.</param>
    /// <param name="amount">The number of jewels.</param>
    /// <param name="level">The level of the item.</param>
    /// <param name="hasLuck">Whether it has luck.</param>
    /// <param name="roll">The draw.</param>
    /// <param name="expected">The expected level.</param>
    [TestCase(Bless, 1, 5, false, 0.999, 6)]
    [TestCase(Bless, 3, 0, false, 0.999, 1)]
    [TestCase(Soul, 2, 6, true, 0.749, 7)]
    [TestCase(Soul, 2, 6, true, 0.75, 5)]
    [TestCase(Soul, 1, 6, true, 0.76, 5)]
    [TestCase(Soul, 1, 6, false, 0.51, 5)]
    [TestCase(Soul, 1, 8, true, 0.76, 0)]
    [TestCase(Soul, 1, 8, false, 0.499, 9)]
    [TestCase(Soul, 1, 8, false, 0.5, 0)]
    public async Task LevelAsync(short jewel, int amount, byte level, bool hasLuck, double roll, int expected)
    {
        await this.EnterAsync([roll]).ConfigureAwait(false);
        var target = await this.AddTargetAsync(level).ConfigureAwait(false);
        if (hasLuck)
        {
            target.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = ModelBuilder.Option(ItemOptionTypes.Luck) });
        }

        await this.AddAsync(Bag, this.Usable(14, jewel), amount).ConfigureAwait(false);
        Assert.That(await this.UseAsync().ConfigureAwait(false), Is.EqualTo(new[] { $"upgraded 20 +{expected}", amount == 1 ? "removed 12" : $"durability {amount - 1} by use" }));
        Assert.That((target.Level, this.At(Bag)?.Durability ?? 0), Is.EqualTo((expected, amount - 1)));
        Assert.That(this.Random.Draws, Is.EqualTo(new[] { "double" }));
    }

    /// <summary>The jewel is kept, and nothing is drawn (UPG-BLESS-002, UPG-BLESS-003).</summary>
    /// <param name="reason">Why it can't be used.</param>
    [Test]
    public async Task RejectedAsync([Values("level", "worn", "no target", "locked", "highest level", "not wearable", "dead", "dialog", "disallowed", "not allowed", "low level")] string reason)
    {
        await this.EnterAsync([2]).ConfigureAwait(false);
        var kind = this.Kind(reason == "not wearable" ? [] : [0]);
        kind.MaximumItemLevel = reason == "highest level" ? (byte)3 : (byte)15;
        if (reason == "ancient")
        {
            kind = this.Ancient();
        }

        var slot = reason == "worn" ? (byte)0 : Target;
        var target = await this.AddAsync(slot, kind).ConfigureAwait(false);
        target.Level = (byte)(reason == "level" ? 6 : 3);
        if (reason == "ancient")
        {
            target.ItemSetGroups.Add(kind.PossibleItemSetGroups.Single().Items.Single());
        }

        await this.AddAsync(Bag, this.Usable(14, Bless), 5).ConfigureAwait(false);
        var settings = (BlessJewelConsumeHandlerPlugInConfiguration)new BlessJewelConsumeHandlerPlugIn().CreateDefaultConfig();
        var expected = "not used";
        switch (reason)
        {
            case "locked":
                this.Restrictions.Locked.Add(RestrictedAction.Upgrade);
                expected = "BlueNormal: locked";
                break;
            case "dead":
                await this.KillAsync().ConfigureAwait(false);
                this.Random.Draws.Clear();
                break;
            case "dialog":
                await this.TalkAsync(NpcWindow.VaultStorage).ConfigureAwait(false);
                break;
            case "disallowed":
                settings.DisallowedItems.Add(kind);
                break;
            case "not allowed":
                settings.AllowedItems.Add(this.Kind(0));
                break;
            case "low level":
                settings.MinimumLevel = 4;
                break;
        }

        this.Handler<BlessJewelConsumeHandlerPlugIn>(Bless).Configuration = settings;
        var log = await this.UseAsync(target: reason == "no target" ? (byte)40 : slot).ConfigureAwait(false);
        Assert.That(log, Is.EqualTo(expected == "not used" ? [expected] : new[] { expected, "not used" }));
        Assert.That((target.Level, this.At(Bag)!.Durability), Is.EqualTo((reason == "level" ? 6 : 3, 5.0)));
        Assert.That(this.Random.Draws, Is.Empty);
    }

    /// <summary>The settings of the host count.</summary>
    [Test]
    public async Task SettingsAsync()
    {
        await this.EnterAsync([0.899, 0.899]).ConfigureAwait(false);
        var target = await this.AddTargetAsync(1).ConfigureAwait(false);
        await this.AddAsync(Bag, this.Usable(14, Bless), 5).ConfigureAwait(false);
        var settings = new BlessJewelConsumeHandlerPlugInConfiguration { SuccessRatePercentage = 90, MinimumLevel = 1, MaximumLevel = 15, LevelAmount = 2, AllowedItems = { target.Definition! } };
        this.Handler<BlessJewelConsumeHandlerPlugIn>(Bless).Configuration = settings;
        await this.UseAsync().ConfigureAwait(false);
        Assert.That(target.Level, Is.EqualTo(3));
        target.Level = 14;
        await this.UseAsync().ConfigureAwait(false);
        Assert.That(target.Level, Is.EqualTo(15));
    }

    /// <summary>The Jewel of Bless repairs the spirit of a pet, but only a broken one (UPG-BLESS-004).</summary>
    [Test]
    public async Task RepairAsync()
    {
        await this.EnterAsync([]).ConfigureAwait(false);
        var kind = this.Kind(1);
        (kind.Group, kind.Number, kind.Durability, kind.MaximumItemLevel) = (13, 5, 255, 0);
        this.Handler<BlessJewelConsumeHandlerPlugIn>(Bless).Configuration = new() { MaximumLevel = 5, RepairTargetItems = { kind } };
        var target = await this.AddAsync(25, kind, 110).ConfigureAwait(false);
        await this.AddAsync(Bag, this.Usable(14, Bless), 2).ConfigureAwait(false);
        this.Restrictions.Locked.Add(RestrictedAction.Upgrade);
        await this.UseAsync(target: 25).ConfigureAwait(false);
        Assert.That(target.Durability, Is.EqualTo(110));
        this.Restrictions.Locked.Clear();
        Assert.That(await this.UseAsync(target: 25).ConfigureAwait(false), Is.EqualTo(new[] { "durability 255", "durability 1 by use" }));
        Assert.That((target.Durability, target.Level), Is.EqualTo((255.0, 0)));
        Assert.That(await this.UseAsync(target: 25).ConfigureAwait(false), Is.EqualTo(new[] { "not used" }));
        Assert.That(this.Random.Draws, Is.Empty);
    }

    /// <summary>The host can change the chances of the Jewel of Soul.</summary>
    [Test]
    public async Task SoulRatesAsync()
    {
        this.World.RateTuning = new Tuning((60, 5), (0, null));
        await this.EnterAsync([0.649]).ConfigureAwait(false);
        var target = await this.AddTargetAsync(3).ConfigureAwait(false);
        target.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = ModelBuilder.Option(ItemOptionTypes.Luck) });
        await this.AddAsync(Bag, this.Usable(14, Soul)).ConfigureAwait(false);
        await this.UseAsync().ConfigureAwait(false);
        Assert.That(target.Level, Is.EqualTo(4));
        Assert.That(((Tuning)this.World.RateTuning).Defaults, Is.EqualTo(new[] { "50 25" }));
    }

    /// <summary>The Jewel of Life adds the option or raises it, or it's lost (UPG-LIFE-001 to 003).</summary>
    /// <param name="level">The level of the option; 0 without one.</param>
    /// <param name="limit">The limit of the host; 0 without one.</param>
    /// <param name="roll">The first draw.</param>
    /// <param name="expected">The expected level.</param>
    /// <param name="draws">The number of draws.</param>
    [TestCase(0, 4, 0.499, 1, 2)]
    [TestCase(0, 4, 0.5, 0, 1)]
    [TestCase(0, 4, 0.51, 0, 1)]
    [TestCase(3, 7, 0.51, 0, 1)]
    [TestCase(3, 7, 0.5, 0, 1)]
    [TestCase(3, 7, 0.499, 4, 1)]
    [TestCase(4, 4, 0, 4, 0)]
    [TestCase(4, 0, 0.499, 5, 1)]
    [TestCase(4, 0, 0.5, 0, 1)]
    [TestCase(7, 0, 0, 7, 0)]
    public async Task LifeAsync(int level, int limit, double roll, int expected, int draws)
    {
        this.World.RateTuning = new Tuning((0, 0), (0.5, limit == 0 ? null : limit));
        await this.EnterAsync([roll, 0]).ConfigureAwait(false);
        var option = ModelBuilder.Option(ItemOptionTypes.Option, Stats.DefenseBase, 0, [.. Enumerable.Range(1, 7).Select(x => (x, (float?)(4 * x)))]);
        var target = await this.AddTargetAsync(9, ModelBuilder.Option(ItemOptionTypes.Luck), option).ConfigureAwait(false);
        if (level > 0)
        {
            target.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = option, Level = level });
        }

        await this.AddAsync(Bag, this.Usable(14, Life)).ConfigureAwait(false);
        Assert.That(await this.UseAsync().ConfigureAwait(false), Is.EqualTo(draws == 0 ? ["not used"] : new[] { "upgraded 20 +9", "removed 12" }));
        Assert.That(target.ItemOptions.Select(x => (x.ItemOption, x.Level)), Is.EqualTo(expected == 0 ? [] : new[] { ((IncreasableItemOption?)option, expected) }));
        Assert.That(this.Random.Draws, Is.EqualTo(new[] { "double", "int 0..1" }.Take(draws)));
        Assert.That(((Tuning)this.World.RateTuning).Defaults, Is.EqualTo(new[] { "0.5" }));
    }

    /// <summary>A lost option is also deleted from the stored data (BUG-ACTIONS-11).</summary>
    [Test]
    public async Task LostOptionIsDeletedAsync()
    {
        var provider = await this.ReplacePlayerAsync().ConfigureAwait(false);
        this.Player.GameContext.PlugInManager.GetStrategy<ItemIdentifier, IItemConsumeHandlerPlugIn>(new(Life, 14));
        this.Handler<LifeJewelConsumeHandlerPlugIn>(Life);
        this.World.RateTuning = new Tuning((0, 0), (0, null));
        var option = ModelBuilder.Option(ItemOptionTypes.Option, Stats.DefenseBase, 0, (1, 4), (2, 8));
        var target = await this.AddTargetAsync(0, option).ConfigureAwait(false);
        target.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = option, Level = 1 });
        await this.AddAsync(Bag, this.Usable(14, Life)).ConfigureAwait(false);
        provider.Log.Clear();
        await this.UseAsync().ConfigureAwait(false);
        Assert.That(target.ItemOptions, Is.Empty);
        Assert.That(provider.Log.Count(x => x.StartsWith("Delete", StringComparison.Ordinal)), Is.EqualTo(2), string.Join('|', provider.Log));
    }

    /// <summary>Nothing happens to an item which can't have the option.</summary>
    /// <param name="jewel">The jewel.</param>
    [TestCase(Life)]
    [TestCase(Harmony)]
    [TestCase(LowerStone)]
    [TestCase(HigherStone)]
    public async Task NoOptionAsync(short jewel)
    {
        await this.EnterAsync([]).ConfigureAwait(false);
        var target = await this.AddTargetAsync(9, ModelBuilder.Option(ItemOptionTypes.Excellent)).ConfigureAwait(false);
        await this.AddAsync(Bag, this.Usable(14, jewel)).ConfigureAwait(false);
        Assert.That(await this.UseAsync().ConfigureAwait(false), Is.EqualTo(new[] { "not used" }));
        Assert.That((target.ItemOptions.Count, this.Random.Draws.Count), Is.EqualTo((0, 0)));
    }

    /// <summary>The Jewel of Harmony selects by weight among the options which fit (UPG-HARMONY-001, UPG-HARMONY-002).</summary>
    /// <param name="roll">The first draw.</param>
    /// <param name="isAncient">Whether the item is ancient.</param>
    /// <param name="level">The expected level of the added option; 0 without one.</param>
    [TestCase(0.5, false, 9)]
    [TestCase(0.599, false, 9)]
    [TestCase(0.6, false, 0)]
    [TestCase(0.61, false, 0)]
    [TestCase(0.5, true, 0)]
    public async Task HarmonyAsync(double roll, bool isAncient, int level)
    {
        await this.EnterAsync([roll, 62]).ConfigureAwait(false);
        var options = new[]
        {
            HarmonyOption(1, 30, Stats.DefenseBase, 1, 2),
            HarmonyOption(2, 30, Stats.DefenseBase, 1, 2),
            HarmonyOption(4, 20, Stats.RequiredAgilityReduction, 6, 7),
            HarmonyOption(6, 15, Stats.DefenseBase, 12, 9, 11),
            HarmonyOption(7, 99, Stats.DefenseBase, 10, 11),
        };
        var target = await this.AddTargetAsync(9, options).ConfigureAwait(false);
        target.Definition!.Requirements.Add(ModelBuilder.Requirement(Stats.TotalStrengthRequirementValue, 120));
        if (isAncient)
        {
            target.ItemSetGroups.Add(ModelBuilder.Set([target.Definition], ModelBuilder.Option(ItemOptionTypes.AncientOption)).Items.Single());
        }

        await this.AddAsync(Bag, this.Usable(14, Harmony), 2).ConfigureAwait(false);
        await this.UseAsync().ConfigureAwait(false);
        Assert.That(target.ItemOptions.Select(x => (x.ItemOption!.Number, x.Level)), Is.EqualTo(level == 0 ? [] : new[] { (6, level) }));
        Assert.That(this.Random.Draws, Is.EqualTo(new[] { "double", "int 0..75" }.Take(isAncient ? 0 : level == 0 ? 1 : 2)));
        Assert.That(this.At(Bag)!.Durability, Is.EqualTo(isAncient ? 2 : 1));
        if (level > 0)
        {
            // An item has only one of them, and the jewel doesn't raise it.
            Assert.That(await this.UseAsync().ConfigureAwait(false), Is.EqualTo(new[] { "not used" }));
        }
    }

    /// <summary>A refine stone raises the harmony option to its next level, or it falls to its lowest one (UPG-REFINE-001).</summary>
    /// <param name="stone">The stone.</param>
    /// <param name="level">The level of the option.</param>
    /// <param name="roll">The draw.</param>
    /// <param name="expected">The expected level.</param>
    [TestCase(HigherStone, 12, 0.81, 9)]
    [TestCase(HigherStone, 12, 0.8, 9)]
    [TestCase(HigherStone, 12, 0.799, 13)]
    [TestCase(LowerStone, 9, 0.2, 9)]
    [TestCase(LowerStone, 9, 0.199, 11)]
    [TestCase(LowerStone, 11, 0.21, 9)]
    [TestCase(HigherStone, 13, 0, 13)]
    public async Task RefineAsync(short stone, int level, double roll, int expected)
    {
        await this.EnterAsync([roll]).ConfigureAwait(false);
        var option = HarmonyOption(6, 15, Stats.DefenseBase, 12, 9, 13, 11);
        var target = await this.AddTargetAsync(13, option).ConfigureAwait(false);
        target.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = option, Level = level });
        await this.AddAsync(Bag, this.Usable(14, stone)).ConfigureAwait(false);
        Assert.That(await this.UseAsync().ConfigureAwait(false), Is.EqualTo(level == 13 ? ["not used"] : new[] { "upgraded 20 +13", "removed 12" }));
        Assert.That(target.ItemOptions.Select(x => (x.ItemOption!.Number, x.Level)), Is.EqualTo(new[] { (6, expected) }));
    }

    /// <summary>The host can let another option raise the chance, and let a failure do nothing.</summary>
    /// <param name="hasLuck">Whether the item has the other option.</param>
    /// <param name="expected">The expected level.</param>
    [TestCase(true, 2)]
    [TestCase(false, 1)]
    public async Task BoostAsync(bool hasLuck, int expected)
    {
        await this.EnterAsync([0.7]).ConfigureAwait(false);
        var option = ModelBuilder.Option(ItemOptionTypes.Option, Stats.DefenseBase, 0, (1, 4), (2, 8));
        var target = await this.AddTargetAsync(0, option).ConfigureAwait(false);
        target.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = option, Level = 1 });
        if (hasLuck)
        {
            target.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = ModelBuilder.Option(ItemOptionTypes.Luck) });
        }

        await this.AddAsync(Bag, this.Usable(14, Life)).ConfigureAwait(false);
        this.Handler<LifeJewelConsumeHandlerPlugIn>(Life).Configuration = new(ItemOptionTypes.Option, true, true, 0.5, ItemUpgradeConsumeHandlerPlugIn.ItemFailResult.None)
        {
            BoostOptionType = ItemOptionTypes.Luck,
            SuccessChanceBoost = 0.25,
        };
        Assert.That(await this.UseAsync().ConfigureAwait(false), Has.Length.EqualTo(2));
        Assert.That(target.ItemOptions.First().Level, Is.EqualTo(expected));
    }

    /// <summary>Without permission in the settings, nothing is added or raised, and a changed copy doesn't change the default settings.</summary>
    [Test]
    public async Task ForbiddenBySettingsAsync()
    {
        await this.EnterAsync([]).ConfigureAwait(false);
        var option = ModelBuilder.Option(ItemOptionTypes.Option, Stats.DefenseBase, 0, (1, 4), (2, 8));
        var target = await this.AddTargetAsync(0, option).ConfigureAwait(false);
        await this.AddAsync(Bag, this.Usable(14, Life)).ConfigureAwait(false);
        var handler = this.Handler<LifeJewelConsumeHandlerPlugIn>(Life);
        var settings = (ItemUpgradeConfiguration)handler.CreateDefaultConfig();
        (settings.AddsOption, settings.IncreasesOption) = (false, false);
        handler.Configuration = settings;
        Assert.That(await this.UseAsync().ConfigureAwait(false), Is.EqualTo(new[] { "not used" }));
        target.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = option, Level = 1 });
        Assert.That(await this.UseAsync().ConfigureAwait(false), Is.EqualTo(new[] { "not used" }));
        Assert.That(((ItemUpgradeConfiguration)handler.CreateDefaultConfig()).AddsOption, Is.True);
        handler.Configuration = new();
        Assert.That(await this.UseAsync().ConfigureAwait(false), Is.EqualTo(new[] { "not used" }));
    }

    private static Model.IncreasableItemOption HarmonyOption(int number, byte weight, AttributeSystem.AttributeDefinition target, params int[] levels)
    {
        var result = ModelBuilder.Option(ItemOptionTypes.HarmonyOption, target, 0, [.. levels.Select(x => (x, (float?)x))]);
        (result.Number, result.Weight, result.PowerUpDefinition) = (number, weight, null);
        foreach (var level in result.LevelDependentOptions)
        {
            level.RequiredItemLevel = level.Level;
        }

        return result;
    }

    private Model.ItemDefinition Ancient()
    {
        var result = this.Kind(0);
        ModelBuilder.Set([result], ModelBuilder.Option(ItemOptionTypes.AncientOption));
        return result;
    }

    private T Handler<T>(short number)
        where T : class, IItemConsumeHandlerPlugIn
        => (T)this.World.PlugInManager.GetStrategy<ItemIdentifier, IItemConsumeHandlerPlugIn>(new(number, 14))!;

    private async Task<Item> AddTargetAsync(byte level, params Model.IncreasableItemOption[] options)
    {
        var kind = this.Kind(0);
        kind.PossibleItemOptions.Add(ModelBuilder.Options(options));
        var result = await this.AddAsync(Target, kind, 80).ConfigureAwait(false);
        result.Level = level;
        return result;
    }

    private sealed class Tuning((int Success, int LuckBonus) soul, (double Chance, int? MaximumLevel) life) : IRateTuning
    {
        public List<string> Defaults { get; } = [];

        public (int Success, int LuckBonus) GetEffectiveSoulRates(Player player, int defaultSuccess, int defaultLuckBonus)
        {
            this.Defaults.Add($"{defaultSuccess} {defaultLuckBonus}");
            return soul;
        }

        public (double Chance, int? MaximumLevel) GetEffectiveLifeOptionSettings(Player player, double defaultChance)
        {
            this.Defaults.Add($"{defaultChance}");
            return life;
        }

        public int GetEffectiveCraftingRate(Player player, byte craftingNumber, int successRate) => successRate;

        public int GetEventTicketBonus(Player player) => 0;

        public ValueTask AnnounceCraftingAsync(Player player, DataModel.Entities.Item item) => default;
    }
}
