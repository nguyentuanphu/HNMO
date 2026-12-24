// <copyright file="PotionUseTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions.Consumption;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Tests.PlugIns;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests potions, antidotes and scrolls.</summary>
[TestFixture]
internal class PotionUseTests : ConsumptionTestBase
{
    /// <summary>A potion works in three steps, which don't hold up the player (POTION-HP-001).</summary>
    [Test]
    public async Task StepsAsync()
    {
        await this.PrepareAsync(3, level: 1, amount: 2).ConfigureAwait(false);
        var packet = this.Player.HandlePacketExclusiveAsync(async () => await new ItemConsumeAction().HandleConsumeRequestAsync(this.Player, Bag, 0, FruitUsage.Undefined).ConfigureAwait(false));
        await packet.AsTask().WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "durability 1 by use" }));
        await this.AssertHealthAsync(187.4, 200).ConfigureAwait(false);
        await this.AssertHealthAsync(0.1, 282).ConfigureAwait(false);
        await this.AssertHealthAsync(562.5, 528).ConfigureAwait(false);
        await this.AssertHealthAsync(187.5, 610).ConfigureAwait(false);
        await this.AssertHealthAsync(10_000, 610).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "Current Health 282", "Current Health 528", "Current Health 610" }));
    }

    /// <summary>A plug-in is asked before a use and told after it. What doesn't work isn't told.</summary>
    /// <param name="isPrevented">Whether it says no.</param>
    [Test]
    public async Task PlugInsAsync([Values] bool isPrevented)
    {
        var events = ItemEventRecorder.Register(this.World.PlugInManager);
        events.IsPreventing = isPrevented;
        await this.PrepareAsync(3, level: 1, amount: 2).ConfigureAwait(false);
        await this.AddAsync(Target).ConfigureAwait(false);
        await this.UseAsync(Bag + 1).ConfigureAwait(false);
        Assert.That(await this.UseAsync().ConfigureAwait(false), Is.EqualTo(new[] { isPrevented ? "not used" : "durability 1 by use" }));
        await this.UseAsync(target: Bag + 1).ConfigureAwait(false);
        var name = this.Player.Name;
        Assert.That(events.Log, Is.EqualTo(isPrevented
            ? new[] { $"{name} uses 12 x2 on 20", $"{name} uses 12 x2 on " }
            : [$"{name} uses 12 x2 on 20", $"{name} used 12 x1 on 20", $"{name} uses 12 x1 on "]));
    }

    /// <summary>The next potion has to wait for half a second. The one which is used too early is kept.</summary>
    [Test]
    public async Task CooldownAsync()
    {
        await this.PrepareAsync(3, amount: 5).ConfigureAwait(false);
        await this.AddAsync(13, this.Usable(14, 6), 5).ConfigureAwait(false);
        Assert.That(await this.UseAsync().ConfigureAwait(false), Is.EqualTo(new[] { "durability 4 by use" }));
        this.World.Clock.Shift = TimeSpan.FromMilliseconds(499);
        Assert.That(await this.UseAsync(13).ConfigureAwait(false), Is.EqualTo(new[] { "not used" }));
        this.World.Clock.Shift = TimeSpan.FromMilliseconds(500);
        Assert.That(await this.UseAsync(13).ConfigureAwait(false), Is.EqualTo(new[] { "durability 4 by use" }));
        Assert.That(this.At(Bag)!.Durability, Is.EqualTo(4));
    }

    /// <summary>All kinds of potions with what they give to a character with 1000 of everything at level 10.</summary>
    /// <param name="number">The number.</param>
    /// <param name="health">The health afterwards.</param>
    /// <param name="mana">The mana afterwards.</param>
    /// <param name="shield">The shield afterwards.</param>
    [TestCase(0, 240, 0, 0)]
    [TestCase(1, 390, 0, 0)]
    [TestCase(2, 540, 0, 0)]
    [TestCase(3, 690, 0, 0)]
    [TestCase(4, 200, 190, 0)]
    [TestCase(5, 200, 340, 0)]
    [TestCase(6, 200, 490, 0)]
    [TestCase(35, 200, 0, 200)]
    [TestCase(36, 200, 0, 400)]
    [TestCase(37, 200, 0, 1000)]
    [TestCase(38, 390, 0, 200)]
    [TestCase(39, 540, 0, 400)]
    [TestCase(40, 690, 0, 1000)]
    public async Task KindsAsync(short number, float health, float mana, float shield)
    {
        await this.PrepareAsync(number, characterLevel: 10).ConfigureAwait(false);
        Assert.That(await this.UseAsync().ConfigureAwait(false), Is.EqualTo(new[] { "removed 12" }));
        for (var i = 0; i < 3; i++)
        {
            await this.PassAsync(600).ConfigureAwait(false);
        }

        var attributes = this.Player.Attributes!;
        Assert.That((attributes[Stats.CurrentHealth], attributes[Stats.CurrentMana], attributes[Stats.CurrentShield]), Is.EqualTo((health, mana, shield)).Using<(float, float, float)>((x, y)
            => Math.Abs(x.Item1 - y.Item1) + Math.Abs(x.Item2 - y.Item2) + Math.Abs(x.Item3 - y.Item3) < 0.01 ? 0 : 1));
    }

    /// <summary>A potion of level 16 works at once, and not more than the maximum is reached.</summary>
    [Test]
    public async Task AtOnceAsync()
    {
        await this.PrepareAsync(3, level: 16, health: 900).ConfigureAwait(false);
        Assert.That(await this.UseAsync().ConfigureAwait(false), Is.EquivalentTo(new[] { "Current Health 1000", "removed 12" }));
    }

    /// <summary>A complex potion also needs the time after the last potion, and starts it.</summary>
    [Test]
    public async Task ComplexCooldownAsync()
    {
        await this.PrepareAsync(40, amount: 3).ConfigureAwait(false);
        Assert.That(await this.UseAsync().ConfigureAwait(false), Is.EqualTo(new[] { "durability 2 by use" }));
        Assert.That(await this.UseAsync().ConfigureAwait(false), Is.EqualTo(new[] { "not used" }));
    }

    /// <summary>The host can change a potion.</summary>
    [Test]
    public async Task SettingsAsync()
    {
        await this.PrepareAsync(0).ConfigureAwait(false);
        this.Handler<AppleConsumeHandlerPlugIn>(0).Configuration = new() { TotalRecoverPercentage = 5, CooldownTime = TimeSpan.FromSeconds(9) };
        await this.UseAsync().ConfigureAwait(false);
        Assert.That((this.Player.Attributes![Stats.CurrentHealth], this.Player.PotionCooldownUntil - this.World.Clock.UtcNow), Is.EqualTo((250f, TimeSpan.FromSeconds(9))));
    }

    /// <summary>The steps end with the death or when the character leaves.</summary>
    /// <param name="isKilled">Whether it dies.</param>
    [Test]
    public async Task EndAsync([Values] bool isKilled)
    {
        await this.PrepareAsync(3, script: [2]).ConfigureAwait(false);
        await this.UseAsync().ConfigureAwait(false);
        await this.PassAsync(200).ConfigureAwait(false);
        var attributes = this.Player.Attributes!;
        if (isKilled)
        {
            await this.Player.TakeHitAsync(new(new HitInfo(5000, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
        }
        else
        {
            await this.Player.RemoveFromGameAsync().ConfigureAwait(false);
        }

        var health = attributes[Stats.CurrentHealth];
        this.Views.TakeLog();
        await this.PassAsync(600).ConfigureAwait(false);
        await this.PassAsync(600).ConfigureAwait(false);
        Assert.That(attributes[Stats.CurrentHealth], Is.EqualTo(health));
        Assert.That(this.Views.TakeLog().Where(x => x.StartsWith("Current Health", StringComparison.Ordinal)), Is.Empty);
    }

    /// <summary>Nobody can use something which isn't usable, or while it's dead or busy.</summary>
    /// <param name="reason">The reason.</param>
    [Test]
    public async Task NotUsedAsync([Values("empty", "kind", "dead", "dialog")] string reason)
    {
        await this.PrepareAsync(reason == "kind" ? (short)99 : (short)3, script: [2]).ConfigureAwait(false);
        if (reason == "dead")
        {
            await this.Player.TakeHitAsync(new(new HitInfo(5000, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
            this.Views.TakeLog();
        }
        else if (reason == "dialog")
        {
            await this.TalkAsync(NpcWindow.VaultStorage).ConfigureAwait(false);
        }

        Assert.That(await this.UseAsync(reason == "empty" ? (byte)30 : Bag).ConfigureAwait(false), Is.EqualTo(new[] { "not used" }));
        Assert.That(this.At(Bag)!.Durability, Is.EqualTo(1));
    }

    /// <summary>An antidote ends the poisoning, or without one the ice (POTION-ANTIDOTE-001).</summary>
    [Test]
    public async Task AntidoteAsync()
    {
        await this.PrepareAsync(8, amount: 5).ConfigureAwait(false);
        await this.AddEffectAsync(55).ConfigureAwait(false);
        await this.AddEffectAsync(56).ConfigureAwait(false);
        await this.AddEffectAsync(1).ConfigureAwait(false);
        Assert.That(await this.UseAsync().ConfigureAwait(false), Is.EqualTo(new[] { "me effect 55 off", "durability 4 by use" }));
        Assert.That(await this.UseAsync().ConfigureAwait(false), Is.EqualTo(new[] { "me effect 56 off", "durability 3 by use" }));
        Assert.That(await this.UseAsync().ConfigureAwait(false), Is.EqualTo(new[] { "not used" }));
        Assert.That(this.Player.HasEffect(1), Is.True);
    }

    /// <summary>What has an effect gives it to the player. The client shows ale in its own way.</summary>
    /// <param name="number">The number of the item.</param>
    /// <param name="isSpecial">Whether it's shown in its own way.</param>
    [TestCase(9, true)]
    [TestCase(200, false)]
    public async Task EffectAsync(short number, bool isSpecial)
    {
        await this.PrepareAsync(number, amount: 2).ConfigureAwait(false);
        this.At(Bag)!.Definition!.ConsumeEffect = Effect(80);
        Assert.That(await this.UseAsync().ConfigureAwait(false), Is.EqualTo(isSpecial ? ["me effect 7", "special 12 80s", "durability 1 by use"] : new[] { "me effect 7", "durability 1 by use" }));
        var effect = this.Player.MagicEffectList.ActiveEffects.Single();
        Assert.That((effect.Duration.TotalSeconds, effect.KeepsAcrossLogout, effect.PowerUps.Single().Element.Value), Is.EqualTo((80.0, true, 20f)));
    }

    /// <summary>Without an effect, or with one which wouldn't last, nothing is used up.</summary>
    /// <param name="hasEffect">Whether there is one.</param>
    [Test]
    public async Task NoEffectAsync([Values] bool hasEffect)
    {
        await this.PrepareAsync(9).ConfigureAwait(false);
        this.At(Bag)!.Definition!.ConsumeEffect = hasEffect ? Effect(0) : null;
        Assert.That(await this.UseAsync().ConfigureAwait(false), Is.EqualTo(new[] { "not used" }));
    }

    /// <summary>A scroll brings the player to the safe zone of the map.</summary>
    /// <param name="isOther">Whether that's on another map.</param>
    [Test]
    public async Task ScrollAsync([Values] bool isOther)
    {
        var map = isOther ? this.World.SecondMap : this.World.FirstMap;
        this.AddSpawnGate(map);
        this.World.FirstMap.Definition.SafezoneMap = isOther ? map.Definition : null;
        await this.PrepareAsync(10, script: [0]).ConfigureAwait(false);
        await this.Player.HandlePacketExclusiveAsync(async () => Assert.That(await this.UseAsync().ConfigureAwait(false), Is.EqualTo(new[] { "map", "removed 12" }))).ConfigureAwait(false);
        await this.Player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);
        Assert.That((this.Player.CurrentMap, this.Player.Position.X, this.Player.Position.Y), Is.EqualTo((map, (byte)3, (byte)4)));
    }

    /// <summary>Without a safe zone the scroll is kept.</summary>
    [Test]
    public async Task ScrollWithoutSafezoneAsync()
    {
        await this.PrepareAsync(10).ConfigureAwait(false);
        Assert.That(await this.UseAsync().ConfigureAwait(false), Is.EqualTo(new[] { "not used" }));
        Assert.That(this.Player.CurrentMap, Is.SameAs(this.World.FirstMap));
    }

    private static Model.MagicEffectDefinition Effect(float seconds)
    {
        var result = new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = 7, Duration = ModelBuilder.PowerUp(Stats.DefenseBase, seconds).Boost };
        result.PowerUpDefinitions.Add(ModelBuilder.PowerUp(Stats.DefenseBase, 20));

        // They only count between two players.
        result.DurationPvp = ModelBuilder.PowerUp(Stats.DefenseBase, 5).Boost;
        result.PowerUpDefinitionsPvp.Add(ModelBuilder.PowerUp(Stats.DefenseBase, 1));
        return result;
    }

    private void AddSpawnGate(GameMap map)
    {
        map.Definition.ExitGates.Add(PlayerWorld.Gate(map, 200, 200, 200, 200));
        var gate = PlayerWorld.Gate(map, 3, 4, 3, 4);
        gate.IsSpawnGate = true;
        map.Definition.ExitGates.Add(gate);
    }

    private T Handler<T>(short number)
        where T : class, IItemConsumeHandlerPlugIn
        => (T)this.World.PlugInManager.GetStrategy<ItemIdentifier, IItemConsumeHandlerPlugIn>(new(number, 14))!;

    private async Task PrepareAsync(short number, byte level = 0, int amount = 1, float characterLevel = 100, float health = 200, double[]? script = null)
    {
        await this.EnterAsync(script ?? [], (Stats.Level, characterLevel), (Stats.CurrentHealth, health), (Stats.CurrentMana, 0), (Stats.CurrentShield, 0)).ConfigureAwait(false);
        foreach (var maximum in new[] { Stats.MaximumHealth, Stats.MaximumMana, Stats.MaximumShield })
        {
            this.Player.Attributes!.AddElement(new SimpleElement(1000, AggregateType.AddRaw), maximum);
        }

        (await this.AddAsync(Bag, this.Usable(14, number), amount).ConfigureAwait(false)).Level = level;
    }

    private async Task AddEffectAsync(short number)
    {
        await this.Player.MagicEffectList.AddEffectAsync(new(new Model.MagicEffectDefinition { Id = Guid.NewGuid(), Number = number }, TimeSpan.FromMinutes(1), [])).ConfigureAwait(false);
        this.Views.TakeLog();
    }

    private async Task PassAsync(double milliseconds)
    {
        this.World.Clock.Advance(milliseconds);

        // The steps go on in the background.
        await Task.Delay(20).ConfigureAwait(false);
    }

    private async Task AssertHealthAsync(double milliseconds, float expected)
    {
        await this.PassAsync(milliseconds).ConfigureAwait(false);
        Assert.That(() => this.Player.Attributes![Stats.CurrentHealth], Is.EqualTo(expected).Within(0.01).After(2000, 5));
    }
}
