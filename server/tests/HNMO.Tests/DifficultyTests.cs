// <copyright file="DifficultyTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns.Difficulty;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.GameLogic.Views.NPC;

/// <summary>Tests what the difficulty of the server changes in the game.</summary>
[TestFixture]
public class DifficultyTests
{
    /// <summary>Without the plug-in, with a new one, and with broken stored values, the game stays as it is or within the limits.</summary>
    [Test]
    public void ANewInstallationChangesNothing()
    {
        var context = GameContextTestHelper.CreateGameContext();
        var before = (context.ExperienceRate, context.MasterExperienceRate);
        Use(context, (DifficultyConfiguration)new DifficultyPlugIn().CreateDefaultConfig());

        Assert.That((context.ExperienceRate, context.MasterExperienceRate), Is.EqualTo(before));
        Assert.That(DifficultyPlugIn.GetItemDropFactor(context), Is.EqualTo(1));
        Assert.That(DifficultyPlugIn.GetJewelDropFactor(context), Is.EqualTo(1));
        Assert.That(DifficultyPlugIn.GetZenDropFactor(context), Is.EqualTo(1));
        Assert.That(DifficultyPlugIn.GetEventZen(context, 1234), Is.EqualTo(1234));
        Assert.That(DifficultyPlugIn.GetBossZen(context, 1234), Is.EqualTo(1234));
        Assert.That(DifficultyPlugIn.GetUpgradeRate(context, 3, 60), Is.EqualTo(60));

        Use(context, new DifficultyConfiguration { ItemDropPercent = 0, EventZenPercent = int.MaxValue, UpgradePercents = [-5] });
        Assert.That(DifficultyPlugIn.GetItemDropFactor(context), Is.EqualTo(0.1));
        Assert.That(DifficultyPlugIn.GetEventZen(context, 2_000_000_000), Is.EqualTo(int.MaxValue), "never above what a player can hold");
        Assert.That(DifficultyPlugIn.GetUpgradeRate(context, 3, 60), Is.EqualTo(6));
    }

    /// <summary>The experience of the difficulty multiplies the rate of the host.</summary>
    [Test]
    public void ExperienceIsOnTopOfTheRateOfTheHost()
    {
        var context = GameContextTestHelper.CreateGameContext();
        context.Configuration.ExperienceRate = 3;
        context.Configuration.MasterExperienceRate = 2;
        Use(context, new DifficultyConfiguration { ExperiencePercent = 500 });

        Assert.That(context.ExperienceRate, Is.EqualTo(15));
        Assert.That(context.MasterExperienceRate, Is.EqualTo(10));
    }

    /// <summary>Only the recipes for +10 to +15 change, each with its own percentage, and never above 100 %.</summary>
    /// <param name="recipe">The recipe.</param>
    /// <param name="rate">The rate before.</param>
    /// <param name="expected">The rate.</param>
    [TestCase(3, 60, 72)]
    [TestCase(4, 60, 75)]
    [TestCase(22, 55, 72)]
    [TestCase(23, 55, 74)]
    [TestCase(49, 50, 70)]
    [TestCase(50, 50, 75)]
    [TestCase(50, 75, 100)]
    [TestCase(3, 0, 0)]
    [TestCase(1, 60, 60)]
    [TestCase(24, 60, 60)]
    [TestCase(null, 60, 60)]
    public void UpgradesOfTheChaosMachine(short? recipe, byte rate, byte expected)
    {
        var context = GameContextTestHelper.CreateGameContext();
        Use(context, new DifficultyConfiguration { UpgradePercents = [.. DifficultyPreset.Easy.Upgrades] });
        Assert.That(DifficultyPlugIn.GetUpgradeRate(context, recipe, rate), Is.EqualTo(expected));
    }

    /// <summary>The mix itself uses the rate; a rate which the host has set for the recipe stays exactly that.</summary>
    [Test]
    public async ValueTask TheMixUsesItAndTheRateOfTheHostWinsAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        Use(player.GameContext, new DifficultyConfiguration { UpgradePercents = [50] });
        var mix = new UpgradeMix { CraftingNumber = 3 };
        Assert.That(mix.GetRequiredItemsAndPrice(player).SuccessRate, Is.EqualTo(30));

        player.GameContext.FeaturePlugIns.AddPlugIn(
            new ChaosRatesPlugIn
            {
                Configuration = new ChaosRatesConfiguration { Enabled = true, RecipeOverrides = [new ChaosRecipeOverride { RecipeNumber = 3, SuccessRateOverridePercent = 88 }] },
            },
            true);
        Assert.That(mix.GetRequiredItemsAndPrice(player).SuccessRate, Is.EqualTo(88));
    }

    /// <summary>A world boss owes what the website shows; the coins don't change.</summary>
    [Test]
    public void ZenOfWorldBosses()
    {
        var boss = new WorldBossDefinition { Id = "b", NameEn = "Boss", Enabled = true, Top1 = new MissionReward { Zen = 1000, Coins = 7 } };
        var engine = new WorldBossEngine(new WorldBossesConfiguration { Bosses = [boss], FileName = string.Empty }, new WorldBossStore());
        var now = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var alive = engine.RegisterSpawn(boss, 0, 1, 1, 1000, now);
        engine.RecordDamage(alive.InstanceId, "c1", "p1", "login1", null, 900);
        var difficulty = new DifficultyConfiguration { BossZenPercent = 200 };

        var outcome = engine.Kill(alive.InstanceId, null, now, zen => DifficultyPlugIn.GetBossZen(difficulty, zen))!;

        var reward = outcome.Rewards["c1"].Single(r => r.Tier == "top1").Reward;
        Assert.That((reward.Zen, reward.Coins), Is.EqualTo((2000, 7)));
        Assert.That(boss.Top1.Zen, Is.EqualTo(1000), "the settings stay");
        Assert.That(WorldBossBoardWriter.WritePublic(engine, now, zenOf: zen => DifficultyPlugIn.GetBossZen(difficulty, zen)), Does.Contain("\"zen\":2000"));
    }

    /// <summary>The presets are what their names say, and none of them needs a level which Season 6 doesn't have.</summary>
    [Test]
    public void PresetsGetHarder()
    {
        for (var i = 1; i < DifficultyPreset.All.Count; i++)
        {
            var (easier, harder) = (DifficultyPreset.All[i - 1], DifficultyPreset.All[i]);
            Assert.That(harder.Experience, Is.LessThan(easier.Experience));
            Assert.That(harder.Items, Is.LessThan(easier.Items));
            Assert.That(harder.Items * harder.Jewels, Is.LessThan(easier.Items * easier.Jewels));
            Assert.That(harder.Upgrades.Zip(easier.Upgrades), Has.All.Matches<(int Hard, int Easy)>(pair => pair.Hard < pair.Easy));
            Assert.That(harder.Resets.Zip(easier.Resets), Has.All.Matches<((int From, int Level, int Zen) Hard, (int From, int Level, int Zen) Easy)>(pair => pair.Hard.From == pair.Easy.From && pair.Hard.Level >= pair.Easy.Level && pair.Hard.Zen > pair.Easy.Zen));
        }

        Assert.That(DifficultyPreset.All.Select(preset => preset.Upgrades.Count), Has.All.EqualTo(DifficultyPlugIn.UpgradeLevels));
        Assert.That(DifficultyPreset.All.SelectMany(preset => preset.Resets).Select(reset => reset.Level), Has.All.LessThanOrEqualTo(400));
        Assert.That(new[] { 0, 49, 50, 99, 100, 5000 }.Select(resets => DifficultyPreset.Easy.ResetAt(resets).Level), Is.EqualTo(new[] { 280, 280, 320, 320, 350, 350 }));
    }

    private static void Use(IGameContext context, DifficultyConfiguration settings)
    {
        if (context.FeaturePlugIns.GetPlugIn<DifficultyPlugIn>() is { } existing)
        {
            // Found by the plug-in manager, like on a real server.
            existing.Configuration = settings;
            return;
        }

        context.FeaturePlugIns.AddPlugIn(new DifficultyPlugIn { Configuration = settings }, true);
    }

    private sealed class UpgradeMix : BaseItemCraftingHandler
    {
        public override CraftingResult? TryGetRequiredItems(Player player, out IList<CraftingRequiredItemLink> items, out byte successRateByItems)
        {
            (items, successRateByItems) = ([], 60);
            return null;
        }

        protected override int GetPrice(byte successRate, IList<CraftingRequiredItemLink> requiredItems) => 0;

        protected override ValueTask<List<Item>> CreateOrModifyResultItemsAsync(IList<CraftingRequiredItemLink> requiredItems, Player player, byte socketSlot, byte successRate) => throw new NotSupportedException();
    }
}
