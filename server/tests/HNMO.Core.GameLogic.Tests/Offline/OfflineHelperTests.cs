// <copyright file="OfflineHelperTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Offline;

using System.Reflection;
using HNMO.AttributeSystem;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.Pet;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlayerActions.Party;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Skills;
using HNMO.Interfaces;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for what a character without a client does besides fighting.</summary>
[TestFixture]
internal sealed class OfflineHelperTests : OfflineTestBase
{
    /// <summary>OFF-MOV-001 of the vectors: the place from which a target is in reach.</summary>
    /// <param name="x">The column of the target.</param>
    /// <param name="y">The row of the target.</param>
    /// <param name="range">The reach.</param>
    /// <param name="expectedX">The expected column.</param>
    /// <param name="expectedY">The expected row.</param>
    [TestCase(110, 106, 4, 106, 104)]
    [TestCase(104, 104, 4, 100, 100)]
    [TestCase(105, 100, 4, 101, 100)]
    [TestCase(90, 100, 5, 95, 100)]
    [TestCase(102, 101, 1, 101, 100)]
    [TestCase(102, 103, 1, 101, 102)]
    [TestCase(0, 0, 0, 0, 0)]
    public void ApproachPoint(byte x, byte y, int range, byte expectedX, byte expectedY)
        => Assert.That(MovementHandler.GetApproachPoint(new(100, 100), new(x, y), range), Is.EqualTo(new Point(expectedX, expectedY)));

    /// <summary>It goes back after a time, or at once if it's outside of the place where it hunts.</summary>
    /// <param name="distance">How far it is away.</param>
    /// <param name="seconds">For how long.</param>
    /// <param name="isExpected">Whether it goes.</param>
    /// <param name="isWanted">Whether it's set.</param>
    [TestCase(2, 100, false)]
    [TestCase(3, 9.9, false)]
    [TestCase(3, 10, true)]
    [TestCase(3, 10, false, false)]
    [TestCase(6, 9.9, false)]
    [TestCase(7, 0, true)]
    public async Task RegroupAsync(int distance, double seconds, bool isExpected, bool isWanted = true)
    {
        this.Set((nameof(IMuHelperSettings.ReturnToOriginalPosition), isWanted), (nameof(IMuHelperSettings.HuntingRange), 6), (nameof(IMuHelperSettings.MaxSecondsAway), 10));
        this.Offline.Origin = new((byte)(102 + distance), 100);
        var handler = new MovementHandler(this.Offline, this.Settings);
        Assert.That(await handler.RegroupAsync().ConfigureAwait(false), Is.EqualTo(isExpected && seconds == 0));
        this.World.Clock.Shift = TimeSpan.FromSeconds(seconds);
        if (seconds > 0)
        {
            Assert.That(await handler.RegroupAsync().ConfigureAwait(false), Is.EqualTo(isExpected));
        }

        Assert.That(this.Offline.IsWalking, Is.EqualTo(isExpected));
    }

    /// <summary>The time begins anew after it was back.</summary>
    [Test]
    public async Task RegroupAgainAsync()
    {
        this.Set((nameof(IMuHelperSettings.ReturnToOriginalPosition), true), (nameof(IMuHelperSettings.HuntingRange), 6), (nameof(IMuHelperSettings.MaxSecondsAway), 10));
        var handler = new MovementHandler(this.Offline, this.Settings);
        this.Offline.Origin = new(105, 100);
        await handler.RegroupAsync().ConfigureAwait(false);
        this.World.Clock.Shift = TimeSpan.FromSeconds(9);
        this.Offline.Origin = new(102, 100);
        await handler.RegroupAsync().ConfigureAwait(false);
        this.World.Clock.Shift = TimeSpan.FromSeconds(18);
        this.Offline.Origin = new(105, 100);
        Assert.That(await handler.RegroupAsync().ConfigureAwait(false), Is.False);
        this.World.Clock.Shift = TimeSpan.FromSeconds(27);
        Assert.That(await handler.RegroupAsync().ConfigureAwait(false), Is.False);
        this.World.Clock.Shift = TimeSpan.FromSeconds(28);
        Assert.That(await handler.RegroupAsync().ConfigureAwait(false), Is.True);
    }

    /// <summary>It goes to targets which are in the place where it hunts.</summary>
    /// <param name="column">The column of the target.</param>
    /// <param name="isOutside">Whether it also goes to others.</param>
    /// <param name="isExpected">Whether it goes.</param>
    [TestCase(104, false, false)]
    [TestCase(105, false, true)]
    [TestCase(108, false, true)]
    [TestCase(109, false, false)]
    [TestCase(109, true, true)]
    public async Task ApproachAsync(byte column, bool isOutside, bool isExpected)
    {
        this.Set((nameof(IMuHelperSettings.HuntingRange), 6));
        var target = await this.SpawnAsync(column, 100).ConfigureAwait(false);
        Assert.That(await new MovementHandler(this.Offline, this.Settings).MoveCloserToTargetAsync(target, 2, isOutside).ConfigureAwait(false), Is.EqualTo(isExpected));
        Assert.That(this.Offline.IsWalking, Is.EqualTo(isExpected));
        if (isExpected)
        {
            Assert.That(this.Offline.WalkTarget, Is.EqualTo(new Point((byte)(column - 2), 100)));
        }
    }

    /// <summary>If the place on the line isn't free, it takes another one around the target. It never walks more than 16 steps at once.</summary>
    /// <param name="isSafe">Whether the place is safe, instead of closed.</param>
    [TestCase(true)]
    [TestCase(false)]
    public async Task OtherPlaceAsync(bool isSafe)
    {
        this.Set((nameof(IMuHelperSettings.HuntingRange), 6));
        var target = await this.SpawnAsync(108, 100).ConfigureAwait(false);
        var terrain = this.World.FirstMap.Terrain;
        if (isSafe)
        {
            terrain.SafezoneMap[106, 100] = true;
        }
        else
        {
            terrain.ApplyTerrainAttribute(106, 100, 4, true);
        }

        var handler = new MovementHandler(this.Offline, this.Settings);
        Assert.That(await handler.MoveCloserToTargetAsync(target, 2).ConfigureAwait(false), Is.True);
        var place = this.Offline.WalkTarget;
        Assert.That(MovementHandler.GetDistance(place, target.Position), Is.LessThanOrEqualTo(2));
        Assert.That(place, Is.Not.EqualTo(new Point(106, 100)));
    }

    /// <summary>The only free place around the target is taken, also at the edge of the map.</summary>
    /// <param name="x">The column of the free place.</param>
    /// <param name="y">Its row.</param>
    [TestCase(0, 1)]
    [TestCase(1, 0)]
    public async Task EdgeAsync(byte x, byte y)
    {
        this.Set((nameof(IMuHelperSettings.HuntingRange), 6));
        await this.Offline.MoveAsync(new(4, 4)).ConfigureAwait(false);
        this.Offline.Origin = this.Offline.Position;
        var target = await this.SpawnAsync(0, 0).ConfigureAwait(false);
        var handler = new MovementHandler(this.Offline, this.Settings);
        Assert.That(await handler.MoveCloserToTargetAsync(target, 1).ConfigureAwait(false), Is.False, "Everything is safe.");
        this.World.FirstMap.Terrain.SafezoneMap[x, y] = false;
        Assert.That(await handler.MoveCloserToTargetAsync(target, 1).ConfigureAwait(false), Is.True);
        Assert.That(this.Offline.WalkTarget, Is.EqualTo(new Point(x, y)));
    }

    /// <summary>Without a range, it only hunts next to the place where it began.</summary>
    [Test]
    public async Task NoRangeAsync()
    {
        this.Set((nameof(IMuHelperSettings.HuntingRange), 0));
        var target = await this.SpawnAsync(104, 100).ConfigureAwait(false);
        Assert.That(await new MovementHandler(this.Offline, this.Settings).MoveCloserToTargetAsync(target, 1).ConfigureAwait(false), Is.False);
    }

    /// <summary>A long way is walked in parts.</summary>
    [Test]
    public async Task LongWayAsync()
    {
        var handler = new MovementHandler(this.Offline, this.Settings);
        Assert.That(await handler.WalkToPositionAsync(new(130, 100)).ConfigureAwait(false), Is.True);
        Assert.That(this.Offline.WalkTarget.X, Is.EqualTo(118));
        Assert.That(await new MovementHandler(this.Offline, null).WalkToPositionAsync(this.Offline.Position).ConfigureAwait(false), Is.False);
    }

    /// <summary>OFF-REP-001 of the vectors: what is repaired.</summary>
    /// <param name="durability">The durability.</param>
    /// <param name="maximum">The highest durability.</param>
    /// <param name="slot">The slot.</param>
    /// <param name="isExpected">Whether it's repaired.</param>
    /// <param name="isWanted">Whether it's set.</param>
    [TestCase(50, 100, 2, true)]
    [TestCase(50.9, 100, 2, true)]
    [TestCase(51, 100, 2, false)]
    [TestCase(25, 51, 2, true)]
    [TestCase(26, 51, 2, false)]
    [TestCase(50, 100, 0, true)]
    [TestCase(1, 100, 11, true)]
    [TestCase(1, 100, 8, false)]
    [TestCase(1, 100, 12, false)]
    [TestCase(1, 100, 2, false, false)]
    public async Task RepairAsync(double durability, int maximum, int slot, bool isExpected, bool isWanted = true)
    {
        this.Set((nameof(IMuHelperSettings.RepairItem), isWanted));
        var kind = this.Kind(slot == 12 ? 2 : slot);
        (kind.Durability, kind.IsRepairable, kind.Value) = ((byte)maximum, true, 1000);
        var item = await this.AddAsync((byte)slot, kind, durability, this.Offline.Inventory).ConfigureAwait(false);
        Assert.That(this.World.ItemPrices.GetMaximumDurability(item), Is.EqualTo(maximum));
        await new RepairHandler(this.Offline, this.Settings).PerformRepairAsync().ConfigureAwait(false);
        Assert.That(item.Durability, Is.EqualTo(isExpected ? maximum : durability));
    }

    /// <summary>The raven gets its order once, and rests when it's used up, also after a repair.</summary>
    /// <param name="mode">The chosen order.</param>
    /// <param name="expected">What the raven does.</param>
    [TestCase(0, PetBehaviour.Idle)]
    [TestCase(1, PetBehaviour.AttackRandom)]
    [TestCase(2, PetBehaviour.AttackWithOwner)]
    [TestCase(3, PetBehaviour.Idle)]
    public async Task RavenAsync(int mode, PetBehaviour expected)
    {
        this.Set((nameof(IMuHelperSettings.UseDarkRaven), true), (nameof(IMuHelperSettings.DarkRavenMode), mode));
        var manager = new Raven();
        this.Offline.PetCommandManager = manager;
        var kind = this.Kind(EquipmentSlots.RightHandSlot);
        kind.PetExperienceFormula = "level";
        var item = await this.AddAsync(EquipmentSlots.RightHandSlot, kind, 10, this.Offline.Inventory).ConfigureAwait(false);
        manager.Orders.Clear();

        // The last bit of durability is enough.
        item.Durability = 1;
        var handler = new PetHandler(this.Offline, this.Settings);
        await handler.UpdateAsync().ConfigureAwait(false);
        await handler.UpdateAsync().ConfigureAwait(false);
        PetBehaviour[] first = expected == PetBehaviour.Idle ? [] : [expected];
        Assert.That(manager.Orders, Is.EqualTo(first));
        item.Durability = 0;
        await handler.UpdateAsync().ConfigureAwait(false);
        PetBehaviour[] rest = expected == PetBehaviour.Idle ? [] : [PetBehaviour.Idle];
        Assert.That(manager.Orders, Is.EqualTo(first.Concat(rest)));
        item.Durability = 1;
        await handler.UpdateAsync().ConfigureAwait(false);
        await handler.StopAsync().ConfigureAwait(false);
        await handler.StopAsync().ConfigureAwait(false);
        Assert.That(manager.Orders, Is.EqualTo(first.Concat(rest)));
    }

    /// <summary>The best potion is drunk at the threshold, and the next one after one and a half seconds.</summary>
    /// <param name="isMana">Whether it's about mana.</param>
    /// <param name="percent">How much is left.</param>
    /// <param name="isExpected">Whether something is drunk.</param>
    /// <param name="isWanted">Whether it's set.</param>
    [TestCase(false, 50, true)]
    [TestCase(false, 50.1f, false)]
    [TestCase(false, 49, false, false)]
    [TestCase(true, 30, true)]
    [TestCase(true, 30.1f, false)]
    [TestCase(true, 29, false, false)]
    public async Task PotionAsync(bool isMana, float percent, bool isExpected, bool isWanted = true)
    {
        this.Set((isMana ? nameof(IMuHelperSettings.UseManaPotion) : nameof(IMuHelperSettings.UseHealPotion), isWanted), (nameof(IMuHelperSettings.PotionThresholdPercent), 50));
        this.Offline.Attributes![isMana ? Stats.CurrentMana : Stats.CurrentHealth] = isMana ? percent : percent * 10;
        var potions = new List<Item>();
        for (byte i = 0; i < 7; i++)
        {
            var kind = this.Kind();
            (kind.Group, kind.Number, kind.Durability) = (14, i, 9);
            potions.Add(await this.AddAsync((byte)(Bag + i), kind, 9, this.Offline.Inventory).ConfigureAwait(false));
        }

        var best = potions[isMana ? 6 : 3];
        var handler = new HealingHandler(this.Offline, this.Settings);
        await handler.PerformHealthRecoveryAsync().ConfigureAwait(false);
        Assert.That(potions.Where(x => x.Durability < 9), Is.EqualTo(isExpected ? [best] : Array.Empty<Item>()));
        this.World.Clock.Shift = TimeSpan.FromMilliseconds(1499);
        await handler.PerformHealthRecoveryAsync().ConfigureAwait(false);
        Assert.That(best.Durability, Is.EqualTo(isExpected ? 8 : 9));
        this.World.Clock.Shift = TimeSpan.FromMilliseconds(1500);
        await handler.PerformHealthRecoveryAsync().ConfigureAwait(false);
        Assert.That(best.Durability, Is.EqualTo(isExpected ? 7 : 9));
    }

    /// <summary>The last potion of a stack is drunk as well.</summary>
    [Test]
    public async Task LastPotionAsync()
    {
        this.Set((nameof(IMuHelperSettings.UseHealPotion), true), (nameof(IMuHelperSettings.PotionThresholdPercent), 50));
        this.Offline.Attributes![Stats.CurrentHealth] = 100;
        var kind = this.Kind();
        (kind.Group, kind.Number, kind.Durability) = (14, 3, 9);
        await this.AddAsync(Bag, kind, 1, this.Offline.Inventory).ConfigureAwait(false);
        await new HealingHandler(this.Offline, this.Settings).PerformHealthRecoveryAsync().ConfigureAwait(false);
        Assert.That(this.Offline.Inventory!.GetItem(Bag), Is.Null);
    }

    /// <summary>Others see the healing.</summary>
    [Test]
    public async Task HealIsShownAsync()
    {
        this.Set((nameof(IMuHelperSettings.AutoHeal), true), (nameof(IMuHelperSettings.HealThresholdPercent), 60));
        this.LearnHeal(10);
        this.Offline.Attributes![Stats.CurrentHealth] = 100;
        this.Views.TakeLog();
        await new HealingHandler(this.Offline, this.Settings).PerformHealthRecoveryAsync().ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Has.Some.Contains("uses 26"));
    }

    /// <summary>The first skill of all can be chosen too.</summary>
    [Test]
    public void FirstBuff()
    {
        this.Set((nameof(IMuHelperSettings.BuffSkill1Id), 1));
        Assert.That(new BuffHandler(this.Offline, this.Settings).ConfiguredBuffIds, Is.EqualTo(new[] { 1 }));
    }

    /// <summary>The helper gives the raven its order, and lets it rest at the end.</summary>
    [Test]
    public async Task RavenOfHelperAsync()
    {
        this.Set((nameof(IMuHelperSettings.UseDarkRaven), true), (nameof(IMuHelperSettings.DarkRavenMode), 1));
        this.Offline.Account!.IsBot = true;
        this.Offline.MuHelperSettings = this.Settings;
        var kind = this.Kind(EquipmentSlots.RightHandSlot);
        kind.PetExperienceFormula = "level";
        await this.AddAsync(EquipmentSlots.RightHandSlot, kind, 10, this.Offline.Inventory).ConfigureAwait(false);
        var raven = new Raven();
        this.Offline.PetCommandManager = raven;
        var helper = new OfflinePlayerMuHelper(this.Offline);
        helper.Start();
        this.World.Clock.Advance(500);
        Assert.That(() => raven.Orders, Is.EqualTo(new[] { PetBehaviour.AttackRandom }).After(5000, 5));
        await helper.DisposeAsync().ConfigureAwait(false);
        Assert.That(raven.Orders, Is.EqualTo(new[] { PetBehaviour.AttackRandom, PetBehaviour.Idle }));
    }

    /// <summary>The healing costs nothing and also works in the safe zone while the character is stunned, in each step.</summary>
    /// <param name="health">The health.</param>
    /// <param name="isExpected">Whether it's healed.</param>
    /// <param name="isWanted">Whether it's set.</param>
    [TestCase(600, true)]
    [TestCase(600.5f, false)]
    [TestCase(599, false, false)]
    public async Task HealAsync(float health, bool isExpected, bool isWanted = true)
    {
        this.Set((nameof(IMuHelperSettings.AutoHeal), isWanted), (nameof(IMuHelperSettings.HealThresholdPercent), 60));
        this.LearnHeal(10);
        this.Offline.Attributes![Stats.IsStunned] = 1;
        this.World.FirstMap.Terrain.SafezoneMap[102, 100] = true;
        this.Offline.Attributes[Stats.CurrentHealth] = health;
        var handler = new HealingHandler(this.Offline, this.Settings);
        await handler.PerformHealthRecoveryAsync().ConfigureAwait(false);
        Assert.That(this.Offline.Attributes[Stats.CurrentHealth], Is.EqualTo(isExpected ? health + 10 : health).Within(0.01));
        Assert.That(this.Offline.Attributes[Stats.CurrentMana], Is.EqualTo(100));
        this.Offline.Attributes[Stats.CurrentHealth] = health;
        await handler.PerformHealthRecoveryAsync().ConfigureAwait(false);
        Assert.That(this.Offline.Attributes[Stats.CurrentHealth], Is.EqualTo(isExpected ? health + 10 : health).Within(0.01));
    }

    /// <summary>For itself, the character only does one thing in each step: a healing, or a potion for its health, or one for its mana. The party is healed as well.</summary>
    /// <param name="hasSkill">Whether it can heal.</param>
    /// <param name="health">The health in percent.</param>
    /// <param name="expected">What it does.</param>
    [TestCase(true, 50, "heal party")]
    [TestCase(false, 50, "potion")]
    [TestCase(true, 90, "mana party")]
    [TestCase(false, 90, "mana")]
    public async Task OneThingAsync(bool hasSkill, int health, string expected)
    {
        this.Set(
            (nameof(IMuHelperSettings.AutoHeal), true), (nameof(IMuHelperSettings.HealThresholdPercent), 60),
            (nameof(IMuHelperSettings.UseHealPotion), true), (nameof(IMuHelperSettings.PotionThresholdPercent), 60), (nameof(IMuHelperSettings.UseManaPotion), true),
            (nameof(IMuHelperSettings.SupportParty), true), (nameof(IMuHelperSettings.AutoHealParty), true), (nameof(IMuHelperSettings.HealPartyThresholdPercent), 50), (nameof(IMuHelperSettings.HuntingRange), 5));
        this.LearnHeal(10, (short)(hasSkill ? 26 : 27));
        this.World.PartyManager.CreateParty(this.Offline, this.Player);
        this.Player.Attributes![Stats.CurrentHealth] = 500;
        this.Offline.Attributes![Stats.CurrentHealth] = health * 10;
        this.Offline.Attributes[Stats.CurrentMana] = 10;
        var potions = new List<Item>();
        foreach (var number in new short[] { 3, 6 })
        {
            var kind = this.Kind();
            (kind.Group, kind.Number, kind.Durability) = (14, number, 9);
            potions.Add(await this.AddAsync((byte)(Bag + number), kind, 9, this.Offline.Inventory).ConfigureAwait(false));
        }

        await new HealingHandler(this.Offline, this.Settings).PerformHealthRecoveryAsync().ConfigureAwait(false);
        (string Name, bool IsDone)[] done =
        [
            ("heal", this.Offline.Attributes[Stats.CurrentHealth] > health * 10), ("potion", potions[0].Durability < 9), ("mana", potions[1].Durability < 9), ("party", this.Player.Attributes[Stats.CurrentHealth] > 500),
        ];
        Assert.That(string.Join(' ', done.Where(x => x.IsDone).Select(x => x.Name)), Is.EqualTo(expected));
    }

    /// <summary>The member with the least health is healed, if it's near. The master skill does it as well.</summary>
    /// <param name="range">The place where it hunts.</param>
    /// <param name="obstacle">What is against it.</param>
    /// <param name="isExpected">Whether it's healed.</param>
    [TestCase(2, null, true)]
    [TestCase(2, "master", true)]
    [TestCase(1, null, false)]
    [TestCase(0, null, false)]
    [TestCase(2, "no support", false)]
    [TestCase(2, "no healing", false)]
    [TestCase(2, "other skill", false)]
    [TestCase(2, "threshold", false)]
    [TestCase(2, "dead", false)]
    public async Task HealPartyAsync(int range, string? obstacle, bool isExpected)
    {
        this.Set(
            (nameof(IMuHelperSettings.SupportParty), obstacle != "no support"),
            (nameof(IMuHelperSettings.AutoHealParty), obstacle != "no healing"),
            (nameof(IMuHelperSettings.HealPartyThresholdPercent), obstacle == "threshold" ? 29 : 50),
            (nameof(IMuHelperSettings.HuntingRange), range));
        var heal = this.LearnHeal(200, (short)(obstacle is "master" or "other skill" ? 400 : 26));
        if (obstacle == "master")
        {
            heal.MasterDefinition = new Model.MasterSkillDefinition { Id = Guid.NewGuid(), ValueFormula = "0", ReplacedSkill = new Model.Skill { Id = Guid.NewGuid(), Number = 26 } };
        }

        var (other, _) = await this.EnterAsync("B", 103, 100).ConfigureAwait(false);
        await using var otherGone = other.ConfigureAwait(false);
        var party = this.World.PartyManager.CreateParty(this.Offline, other)!;
        Assert.That(party.Add(this.Player), Is.True);
        other.Attributes![Stats.CurrentHealth] = 400;
        this.Player.Attributes![Stats.CurrentHealth] = 300;
        if (obstacle == "dead")
        {
            await this.KillAsync().ConfigureAwait(false);
            other.Attributes[Stats.CurrentHealth] = 510;
        }

        await new HealingHandler(this.Offline, this.Settings).PerformHealthRecoveryAsync().ConfigureAwait(false);
        if (obstacle == "dead")
        {
            Assert.That(this.Player.IsAlive, Is.False);
        }
        else
        {
            Assert.That(this.Player.Attributes[Stats.CurrentHealth], Is.EqualTo(isExpected ? 500 : 300).Within(0.01));
        }

        // The other one is nearer.
        Assert.That(other.Attributes[Stats.CurrentHealth], Is.EqualTo(obstacle == "dead" ? 510 : range == 1 ? 600 : 400).Within(0.01));
    }

    /// <summary>One missing effect is given at a time, first to the own character.</summary>
    /// <param name="isForParty">Whether the party gets them too.</param>
    /// <param name="range">The range of the skills. Two more tiles are near enough.</param>
    /// <param name="count">How many it gives.</param>
    [TestCase(false, 5, 2)]
    [TestCase(true, 2, 4)]
    [TestCase(true, 1, 2)]
    public async Task BuffAsync(bool isForParty, int range, int count)
    {
        this.Set((nameof(IMuHelperSettings.BuffSkill0Id), 27), (nameof(IMuHelperSettings.BuffSkill2Id), 28), (nameof(IMuHelperSettings.BuffOnDuration), true), (nameof(IMuHelperSettings.BuffDurationForParty), isForParty));
        this.LearnBuff(27, 4).Range = (short)range;
        this.LearnBuff(28, 8).Range = (short)range;
        await this.Player.MoveAsync(new(98, 100)).ConfigureAwait(false);
        this.World.PartyManager.CreateParty(this.Offline, this.Player);
        var handler = new BuffHandler(this.Offline, this.Settings);
        Assert.That(handler.ConfiguredBuffIds, Is.EqualTo(new[] { 27, 28 }));
        Assert.That(await handler.PerformBuffsAsync().ConfigureAwait(false), Is.True);
        Assert.That((this.Offline.MagicEffectList.HasEffect(4), this.Offline.MagicEffectList.HasEffect(8)), Is.EqualTo((true, false)));
        for (var i = 1; i < count; i++)
        {
            Assert.That(await handler.PerformBuffsAsync().ConfigureAwait(false), Is.True);
        }

        Assert.That(await handler.PerformBuffsAsync().ConfigureAwait(false), Is.False);
        Assert.That((this.Offline.MagicEffectList.HasEffect(8), this.Player.MagicEffectList.HasEffect(4), this.Player.MagicEffectList.HasEffect(8)), Is.EqualTo((true, count == 4, count == 4)));
        Assert.That(this.Offline.Attributes![Stats.CurrentMana], Is.EqualTo(100 - (count * 10)));
    }

    /// <summary>What prevents an effect.</summary>
    /// <param name="obstacle">The reason.</param>
    [TestCase("safe")]
    [TestCase("mana")]
    [TestCase("stunned")]
    [TestCase("no buff")]
    [TestCase("unknown")]
    [TestCase("other gave it")]
    public async Task NoBuffAsync(string obstacle)
    {
        this.Set((nameof(IMuHelperSettings.BuffSkill1Id), obstacle == "unknown" ? 29 : 27), (nameof(IMuHelperSettings.BuffOnDuration), true));
        var skill = this.LearnBuff(27, 4);
        switch (obstacle)
        {
            case "safe":
                this.World.FirstMap.Terrain.SafezoneMap[102, 100] = true;
                break;
            case "mana":
                this.Offline.Attributes![Stats.CurrentMana] = 9;
                break;
            case "stunned":
                this.Offline.Attributes![Stats.IsStunned] = 1;
                break;
            case "no buff":
                skill.SkillType = SkillType.DirectHit;
                break;
            case "other gave it":
                Assert.That(await new BuffHandler(this.Offline, this.Settings).PerformBuffsAsync().ConfigureAwait(false), Is.True);
                break;
        }

        var mana = this.Offline.Attributes![Stats.CurrentMana];
        Assert.That(await new BuffHandler(this.Offline, this.Settings).PerformBuffsAsync().ConfigureAwait(false), Is.False);
        Assert.That(this.Offline.Attributes[Stats.CurrentMana], Is.EqualTo(mana));
    }

    /// <summary>An interval gives the effects again before they end.</summary>
    [Test]
    public async Task BuffIntervalAsync()
    {
        this.Set((nameof(IMuHelperSettings.BuffSkill0Id), 27), (nameof(IMuHelperSettings.BuffCastIntervalSeconds), 30));
        this.LearnBuff(27, 4);
        var handler = new BuffHandler(this.Offline, this.Settings);
        Assert.That(await handler.PerformBuffsAsync().ConfigureAwait(false), Is.True);
        this.World.Clock.Shift = TimeSpan.FromSeconds(29.9);
        Assert.That(await handler.PerformBuffsAsync().ConfigureAwait(false), Is.False);
        this.World.Clock.Shift = TimeSpan.FromSeconds(30);
        Assert.That(await handler.PerformBuffsAsync().ConfigureAwait(false), Is.True);
        Assert.That(await handler.PerformBuffsAsync().ConfigureAwait(false), Is.False);
        Assert.That(this.Offline.Attributes![Stats.CurrentMana], Is.EqualTo(80));
    }

    /// <summary>What is taken from the ground.</summary>
    /// <param name="setting">What is chosen.</param>
    /// <param name="group">The group of the item.</param>
    /// <param name="number">The number of the item.</param>
    /// <param name="isTaken">Whether it's taken.</param>
    /// <param name="isSelecting">Whether only chosen things are taken.</param>
    [TestCase(nameof(IMuHelperSettings.PickAllItems), 1, 1, true, false)]
    [TestCase(nameof(IMuHelperSettings.PickJewel), 14, 13, true)]
    [TestCase(nameof(IMuHelperSettings.PickJewel), 14, 14, true)]
    [TestCase(nameof(IMuHelperSettings.PickJewel), 12, 15, true)]
    [TestCase(nameof(IMuHelperSettings.PickJewel), 14, 16, true)]
    [TestCase(nameof(IMuHelperSettings.PickJewel), 14, 22, true)]
    [TestCase(nameof(IMuHelperSettings.PickJewel), 14, 42, true)]
    [TestCase(nameof(IMuHelperSettings.PickJewel), 14, 31, true)]
    [TestCase(nameof(IMuHelperSettings.PickJewel), 14, 41, true)]
    [TestCase(nameof(IMuHelperSettings.PickJewel), 14, 15, false)]
    [TestCase(nameof(IMuHelperSettings.PickJewel), 14, 13, false, false)]
    [TestCase(nameof(IMuHelperSettings.PickZen), 14, 13, false)]
    [TestCase(nameof(IMuHelperSettings.PickExcellent), 1, 1, false)]
    [TestCase(nameof(IMuHelperSettings.PickExcellent), 1, 2, true)]
    [TestCase(nameof(IMuHelperSettings.PickAncient), 1, 1, false)]
    [TestCase(nameof(IMuHelperSettings.PickAncient), 1, 3, true)]
    [TestCase(nameof(IMuHelperSettings.PickExtraItems), 1, 1, true)]
    [TestCase(nameof(IMuHelperSettings.PickExtraItems), 1, 4, false)]
    public async Task PickUpAsync(string setting, int group, int number, bool isTaken, bool isSelecting = true)
    {
        this.Set((setting, true), (nameof(IMuHelperSettings.PickSelectItems), isSelecting), (nameof(IMuHelperSettings.ObtainRange), 5), (nameof(IMuHelperSettings.ExtraItemNames), new[] { "nothing", "HIN" }));
        var drop = await this.DropAsync((byte)group, (short)number, 103).ConfigureAwait(false);
        await new ItemPickupHandler(this.Offline, this.Settings).PickupItemsAsync().ConfigureAwait(false);
        Assert.That((this.Offline.Inventory!.Items.Count(), this.World.FirstMap.GetDrop(drop.Id)), Is.EqualTo((isTaken ? 1 : 0, isTaken ? null : drop)));
    }

    /// <summary>Money is taken if it's chosen.</summary>
    /// <param name="setting">What is chosen.</param>
    /// <param name="isTaken">Whether it's taken.</param>
    [TestCase(nameof(IMuHelperSettings.PickAllItems), true)]
    [TestCase(nameof(IMuHelperSettings.PickZen), true)]
    [TestCase(nameof(IMuHelperSettings.PickJewel), false)]
    public async Task PickUpMoneyAsync(string setting, bool isTaken)
    {
        this.Set((setting, true), (nameof(IMuHelperSettings.PickSelectItems), true), (nameof(IMuHelperSettings.ObtainRange), 5));
        var drop = await this.DropMoneyAsync(103).ConfigureAwait(false);
        await new ItemPickupHandler(this.Offline, this.Settings).PickupItemsAsync().ConfigureAwait(false);
        Assert.That(this.World.FirstMap.GetDrop(drop.Id), Is.EqualTo(isTaken ? null : drop));
    }

    /// <summary>It takes everything in reach at once, and then goes to what is farther away, up to the range.</summary>
    [Test]
    public async Task PickUpFarAsync()
    {
        this.Set((nameof(IMuHelperSettings.PickAllItems), true), (nameof(IMuHelperSettings.ObtainRange), 5));
        await this.DropAsync(1, 1, 108).ConfigureAwait(false);
        var handler = new ItemPickupHandler(this.Offline, this.Settings, new(this.Offline, this.Settings));
        await handler.PickupItemsAsync().ConfigureAwait(false);
        Assert.That(this.Offline.IsWalking, Is.False);
        var far = await this.DropAsync(1, 1, 107).ConfigureAwait(false);
        var near = await this.DropAsync(1, 1, 106).ConfigureAwait(false);
        MapDrop[] reachable = [await this.DropAsync(1, 1, 105).ConfigureAwait(false), await this.DropAsync(1, 1, 102).ConfigureAwait(false)];
        var map = this.World.FirstMap;
        await new ItemPickupHandler(this.Offline, this.Settings).PickupItemsAsync().ConfigureAwait(false);
        Assert.That(reachable.Select(x => map.GetDrop(x.Id)), Is.All.Null);
        Assert.That((map.GetDrop(near.Id), map.GetDrop(far.Id), this.Offline.IsWalking), Is.EqualTo(((MapDrop?)near, (MapDrop?)far, false)));
        await handler.PickupItemsAsync().ConfigureAwait(false);
        Assert.That((this.Offline.IsWalking, this.Offline.WalkTarget), Is.EqualTo((true, new Point(106, 100))));
    }

    /// <summary>After three attempts to go to a drop, it's left out for half a minute.</summary>
    [Test]
    public async Task PickUpUnreachableAsync()
    {
        this.Set((nameof(IMuHelperSettings.PickAllItems), true), (nameof(IMuHelperSettings.ObtainRange), 5));
        var terrain = this.World.FirstMap.Terrain;
        terrain.ApplyTerrainAttribute(106, 100, 4, true);
        await this.DropAsync(1, 1, 106).ConfigureAwait(false);
        await this.DropAsync(1, 1, 107).ConfigureAwait(false);
        var handler = new ItemPickupHandler(this.Offline, this.Settings, new(this.Offline, this.Settings));
        for (var i = 0; i < 4; i++)
        {
            await handler.PickupItemsAsync().ConfigureAwait(false);
            Assert.That(this.Offline.IsWalking, Is.False);
        }

        // Now there is a way, but it doesn't look before the time is over.
        terrain.ApplyTerrainAttribute(106, 100, 4, false);
        this.World.Clock.Shift = TimeSpan.FromSeconds(29.9);
        terrain.ApplyTerrainAttribute(107, 100, 4, true);
        await handler.PickupItemsAsync().ConfigureAwait(false);
        Assert.That(this.Offline.IsWalking, Is.False);
        this.World.Clock.Shift = TimeSpan.FromSeconds(30);
        await handler.PickupItemsAsync().ConfigureAwait(false);
        Assert.That((this.Offline.IsWalking, this.Offline.WalkTarget), Is.EqualTo((true, new Point(106, 100))));
    }

    /// <summary>What belongs to others or doesn't fit is tried again after half a minute. Everything else is still taken.</summary>
    /// <param name="reason">Why it can't be taken.</param>
    [TestCase("foreign")]
    [TestCase("full")]
    public async Task PickUpFailureAsync(string reason)
    {
        this.Set((nameof(IMuHelperSettings.PickAllItems), true), (nameof(IMuHelperSettings.ObtainRange), 5));
        List<object> owners = [this.Player];
        var other = await this.DropAsync(1, 1, 102, reason == "foreign" ? owners : null, width: (byte)(reason == "full" ? 9 : 1)).ConfigureAwait(false);
        var own = await this.DropAsync(1, 1, 104, [this.Offline]).ConfigureAwait(false);
        var money = await this.DropMoneyAsync(103).ConfigureAwait(false);
        var handler = new ItemPickupHandler(this.Offline, this.Settings);
        await handler.PickupItemsAsync().ConfigureAwait(false);
        var map = this.World.FirstMap;
        Assert.That((map.GetDrop(other.Id), map.GetDrop(own.Id), map.GetDrop(money.Id)), Is.EqualTo(((MapDrop?)other, (MapDrop?)null, (MapDrop?)null)));
        owners.Add(this.Offline);
        other.Item.Definition!.Width = 1;
        this.World.Clock.Shift = TimeSpan.FromSeconds(29.9);
        await handler.PickupItemsAsync().ConfigureAwait(false);
        Assert.That(map.GetDrop(other.Id), Is.EqualTo(other));
        this.World.Clock.Shift = TimeSpan.FromSeconds(30);
        await handler.PickupItemsAsync().ConfigureAwait(false);
        Assert.That(map.GetDrop(other.Id), Is.Null);
    }

    /// <summary>Without room for more money, it doesn't go there, unless it's in a party.</summary>
    /// <param name="missing">How much money is missing until the limit.</param>
    /// <param name="isInParty">Whether it's in a party.</param>
    /// <param name="isExpected">Whether it goes to the money.</param>
    [TestCase(0, false, false)]
    [TestCase(1, false, true)]
    [TestCase(0, true, true)]
    public async Task PickUpMoneyAtLimitAsync(int missing, bool isInParty, bool isExpected)
    {
        this.Set((nameof(IMuHelperSettings.PickAllItems), true), (nameof(IMuHelperSettings.ObtainRange), 5));
        this.World.Configuration.MaximumInventoryMoney = this.Offline.Money + missing;
        if (this.Offline.Money + missing == 0)
        {
            this.World.Configuration.MaximumInventoryMoney = 1000 + missing;
            Assert.That(this.Offline.TryAddMoney(1000), Is.True);
        }

        if (isInParty)
        {
            this.World.PartyManager.CreateParty(this.Offline, this.Player);
        }

        await this.DropMoneyAsync(107).ConfigureAwait(false);
        await new ItemPickupHandler(this.Offline, this.Settings, new(this.Offline, this.Settings)).PickupItemsAsync().ConfigureAwait(false);
        Assert.That(this.Offline.IsWalking, Is.EqualTo(isExpected));
    }

    /// <summary>It answers a question for its party by its settings.</summary>
    /// <param name="setting">What it accepts.</param>
    /// <param name="relation">What the other one is.</param>
    /// <param name="isExpected">Whether it agrees.</param>
    [TestCase(nameof(IMuHelperSettings.AutoAcceptFriend), "friend", true)]
    [TestCase(nameof(IMuHelperSettings.AutoAcceptFriend), "guild", false)]
    [TestCase(nameof(IMuHelperSettings.AutoAcceptGuild), "guild", true)]
    [TestCase(nameof(IMuHelperSettings.AutoAcceptGuild), "other guild", false)]
    [TestCase(nameof(IMuHelperSettings.AutoAcceptGuild), "friend", false)]
    [TestCase(nameof(IMuHelperSettings.AutoAcceptAnyone), null, true)]
    [TestCase(nameof(IMuHelperSettings.PickAllItems), "friend", false)]
    public async Task PartyAsync(string setting, string? relation, bool isExpected)
    {
        this.Set((setting, true));
        this.Offline.MuHelperSettings = this.Settings;
        this.World.Servers.Answers[nameof(IFriendServer.IsFriendAsync)] = x => relation == "friend" && x is ["Offline", "A"];
        if (relation?.EndsWith("guild", StringComparison.Ordinal) is true)
        {
            this.Offline.GuildStatus = new(5, GuildPosition.NormalMember);
            this.Player.GuildStatus = new(relation == "guild" ? 5u : 6u, GuildPosition.NormalMember);
        }

        await new PartyRequestAction().HandlePartyRequestAsync(this.Player, this.Offline).ConfigureAwait(false);
        Assert.That(this.Offline.Party?.PartyList, Is.EqualTo(isExpected ? new[] { this.Player, this.Offline } : null));
        Assert.That(this.Views.TakeLog(), isExpected ? Has.None.Contains("already in") : Has.Some.Contains("already in"));
        Assert.That((this.Offline.PlayerState.CurrentState, this.Offline.LastPartyRequester), Is.EqualTo((PlayerState.EnteredWorld, (Player?)null)));
        Assert.That(await PartyRequestHandler.TryAutoAcceptPartyRequestAsync(this.Player, this.Offline).ConfigureAwait(false), Is.False);
    }

    /// <summary>The numbers of the references are known outside of the server.</summary>
    [Test]
    public void ReferenceNumbers()
        => Assert.That(Enum.GetValues<ChatCommandValueReference>().Select(x => $"{(int)x} {x}"), Is.EqualTo(new[] { "0 None", "1 CharacterName", "2 AccountName", "3 GuildName", "4 Map", "5 MapCoordinateX", "6 MapCoordinateY", "7 ItemGroup", "8 ItemNumber", "9 MonsterNumber", "10 ObjectId", "11 SkillNumber", "12 LanguageIsoCode" }));

    private Model.Skill LearnHeal(float value, short number = 26)
    {
        var result = this.Learn(number, SkillType.Regeneration, player: this.Offline);
        GiveEffect(result, 0, Stats.CurrentHealth, value);
        return result;
    }

    private Model.Skill LearnBuff(short number, short effect)
    {
        var result = this.Learn(number, SkillType.Buff, player: this.Offline);
        GiveEffect(result, effect, Stats.DefenseBase, 5);
        result.TargetRestriction = SkillTargetRestriction.Party;
        return result;
    }

    /// <summary>Drops an item: number 2 is excellent, 3 is ancient, and 4 has another name.</summary>
    private async Task<DroppedItem> DropAsync(byte group, short number, byte x, IReadOnlyCollection<object>? owners = null, bool isQuestItem = false, byte width = 1)
    {
        var kind = this.Kind();
        (kind.Group, kind.Number, kind.IsQuestItem, kind.Width) = (group, number, isQuestItem, width);
        kind.Name = number == 4 ? "stone" : "thing";
        var item = new TemporaryItem { Definition = kind, Durability = 1 };
        if (number == 2)
        {
            item.ItemOptions.Add(new ItemOptionLink { ItemOption = ModelBuilder.Option(ItemOptionTypes.Excellent) });
        }
        else if (number == 3)
        {
            var options = new Model.ItemOptionDefinition { Id = Guid.NewGuid() };
            options.PossibleOptions.Add(ModelBuilder.Option(ItemOptionTypes.AncientOption));
            item.ItemSetGroups.Add(new Model.ItemOfItemSet { Id = Guid.NewGuid(), ItemSetGroup = new Model.ItemSetGroup { Id = Guid.NewGuid(), Options = options } });
        }

        var result = new DroppedItem(item, new Point(x, 100), this.World.FirstMap, TimeSpan.FromHours(1), owners, this.World.Clock);
        await this.World.FirstMap.AddAsync(result).ConfigureAwait(false);
        return result;
    }

    private async Task<DroppedMoney> DropMoneyAsync(byte x)
    {
        var result = new DroppedMoney(100, new Point(x, 100), this.World.FirstMap, TimeSpan.FromHours(1), null, this.World.Clock);
        await this.World.FirstMap.AddAsync(result).ConfigureAwait(false);
        return result;
    }

    private sealed class Raven : IPetCommandManager
    {
        public List<PetBehaviour> Orders { get; } = [];

        public PetBehaviour Behaviour { get; private set; }

        public IAttackable? Target => null;

        public ValueTask SetBehaviourAsync(PetBehaviour newBehaviour, IAttackable? target)
        {
            this.Behaviour = newBehaviour;
            this.Orders.Add(newBehaviour);
            return default;
        }

        public void Start()
        {
        }

        public void Stop()
        {
        }
    }
}
