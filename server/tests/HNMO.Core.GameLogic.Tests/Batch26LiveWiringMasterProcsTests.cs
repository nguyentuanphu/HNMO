// <copyright file="Batch26LiveWiringMasterProcsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.CashShop;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Players;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for Batch #26 Track 1: live drop/group/gift wiring, Master Skill fraction chances, ReplacedSkillChain procs, and Drain Life 5s HoT.</summary>
[TestFixture]
internal sealed class Batch26LiveWiringMasterProcsTests : ActionTestBase
{
    /// <summary>DefaultDropGenerator prioritizes monster guaranteed own groups ahead of other groups and uses CanDropFromGroup for ranged groups (e.g. Jewel of Life 10..69).</summary>
    [Test]
    public void LiveDropGeneratorUsesGuaranteedOwnAndGroupRange()
    {
        var ownDef = new DropItemDefinition { Number = 1, DropLevel = 1, MaximumItemLevel = 0, Durability = 1 };
        var lifeDef = new DropItemDefinition { Number = 16, DropLevel = 72, MaximumDropLevel = 150, MaximumItemLevel = 0, Durability = 1 };
        var lifeFit = new DropItemDefinition { Number = 16, DropLevel = 25, MaximumDropLevel = 75, MaximumItemLevel = 0, Durability = 1 };

        var boss = new DropMonster
        {
            Level = 100,
            MaximumItemDrops = 1,
            DropItemGroups =
            [
                new DropGroupRule { Chance = 1.0, ItemType = SpecialItemType.RandomItem, PossibleItems = [ownDef] },
            ],
        };
        var extraGuaranteed = new DropGroupRule
        {
            Chance = 1.0,
            ItemType = SpecialItemType.RandomItem,
            MinimumMonsterLevel = 10,
            MaximumMonsterLevel = 69,
            PossibleItems = [lifeDef, lifeFit],
        };

        var gen = new DefaultDropGenerator(new DropConfiguration(), new ScriptedRandomSource(0));
        var bossDrop = gen.GenerateItemDrops(new MonsterKill { Monster = boss, CharacterGroups = [extraGuaranteed] });
        Assert.That(bossDrop.Items.Select(i => i.Definition), Is.EqualTo(new[] { ownDef }));

        // Non-boss with ranged group (10..69) filters via CanDropFromGroup (picks lifeFit, excludes lifeDef).
        var mob = new DropMonster { Level = 50, MaximumItemDrops = 1, DropItemGroups = [] };
        var gen2 = new DefaultDropGenerator(new DropConfiguration(), new ScriptedRandomSource(0));
        var mobDrop = gen2.GenerateItemDrops(new MonsterKill { Monster = mob, CharacterGroups = [extraGuaranteed] });
        Assert.That(mobDrop.Items.Select(i => i.Definition), Is.EqualTo(new[] { lifeFit }));
    }

    /// <summary>CashShopActions.GetShownPrice tracks shop-open prices and refuses GiftAsync when live price rises above the shown price.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CashShopGiftRefusesWhenLivePriceRisesAboveShownPriceAsync()
    {
        var itemDef = this.Kind(14, 13);
        var product = new Model.CashShopProduct { Id = Guid.NewGuid(), PriceSequence = 1, Price = 100, ItemDefinition = itemDef };
        var pkg = new Model.CashShopPackage
        {
            Id = Guid.NewGuid(),
            PackageSequence = 10,
            IsForSale = true,
            IsGiftable = true,
            CoinType = CashShopCoinType.WCoinC,
            Products = { product },
        };
        this.World.Configuration.CashShopConfiguration = new Model.CashShopConfiguration { Id = Guid.NewGuid(), Packages = { pkg } };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<GameLogic.PlugIns.IFeaturePlugIn>(new GameLogic.CashShop.CashShopFeaturePlugIn { Configuration = new() });

        var actions = new CashShopActions();
        this.Player.Account!.WCoinC = 500;
        await this.Player.MoveAsync(new(2, 2)).ConfigureAwait(false);
        await actions.OpenAsync(this.Player).ConfigureAwait(false);
        Assert.That(CashShopActions.GetShownPrice(this.Player, 10, 1), Is.EqualTo(100));

        // Live catalog price rises after shop open -> gift must be refused without deducting coins.
        product.Price = 200;
        await actions.GiftAsync(this.Player, 10, 1, CashShopCoinType.WCoinC, "Friend", "hi").ConfigureAwait(false);
        Assert.That(this.Player.Account.WCoinC, Is.EqualTo(500));
    }

    /// <summary>MasterSkillProcs walks ReplacedSkillChain (e.g. 342 -> 339), uses fraction directly, and applies Drain Life (462) as a 5s 30% HoT.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReplacedSkillChainAndDrainLifeHoTWorkAsync()
    {
        this.World.HasStoredStates = false;
        var (target, _) = await this.EnterAsync("ChainTarget").ConfigureAwait(false);
        await using var dt = target.ConfigureAwait(false);
        var hit = new HitInfo(100, 0, default);
        var late = new LateDamage(this.World.Clock, new ScriptedRandomSource());

        // Chain 342 (Stun) -> 339 (Bleed): both proc when roll is below fraction 0.10.
        var skill = new AttackSkill(DamageType.Physical, 10)
        {
            SkillNumber = 342,
            ReplacedSkillChain = [342, 339],
        };
        var result = await MasterSkillProcs.TryApplyAsync(skill, this.Player, target, hit, late, new ScriptedRandomSource(0.05, 0.05)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(result, Is.EqualTo(MasterSkillProcKind.Stun));
            Assert.That(target.HasEffect(MasterSkillProcs.StunEffectNumber), Is.True);
            Assert.That(target.HasEffect(EffectRules.StrongBleeding), Is.True);
        });

        // Drain Life (462) default chance is 30% (0.30): roll 0.50 misses, roll 0.10 applies 5s HoT.
        Assert.That(MasterSkillProcs.Definitions[462].DefaultChancePercent, Is.EqualTo(30f));
        var drainMiss = await MasterSkillProcs.TryApplyAsync(new AttackSkill(DamageType.Wizardry, 10) { SkillNumber = 462 }, this.Player, target, hit, late, new ScriptedRandomSource(0.50)).ConfigureAwait(false);
        Assert.That(drainMiss, Is.EqualTo(MasterSkillProcKind.None));

        var drainHit = await MasterSkillProcs.TryApplyAsync(new AttackSkill(DamageType.Wizardry, 10) { SkillNumber = 462 }, this.Player, target, hit, late, new ScriptedRandomSource(0.10)).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(drainHit, Is.EqualTo(MasterSkillProcKind.Drain));
            Assert.That(this.Player.HasEffect(MasterSkillProcs.DrainLifeEffectNumber), Is.True);
        });
    }
}
