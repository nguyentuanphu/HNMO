// <copyright file="Chunk4GameplaySiegeTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using System.Collections.Concurrent;
using System.Reflection;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.CashShop;
using HNMO.GameLogic.Tests.Players;
using HNMO.GameLogic.Views.World;
using Microsoft.Extensions.Logging;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Unit tests for Chunk 4B gameplay, Castle Siege damage/rewards, master-skill cache, quest clamp, position resync throttle, and mining Zen-full skip.</summary>
[TestFixture]
internal sealed class Chunk4GameplaySiegeTests : CashShopTestBase
{
    /// <summary>Verifies Castle Siege opposing-side damage reduction defaults to 40%, disables at 0, and respects positive minimum damage.</summary>
    [Test]
    public void CastleSiegeOpposingSideDamageReductionRules()
    {
        Assert.Multiple(() =>
        {
            Assert.That(CastleSiegeRules.DefaultOpposingSideDamageReductionPercent, Is.EqualTo(40));
            Assert.That(CastleSiegeRules.ApplyOpposingSideDamageReduction(1000, 40), Is.EqualTo(600));
            Assert.That(CastleSiegeRules.ApplyOpposingSideDamageReduction(1000, 0), Is.EqualTo(1000));
            Assert.That(CastleSiegeRules.ApplyOpposingSideDamageReduction(1000, -10), Is.EqualTo(1000));
            Assert.That(CastleSiegeRules.ApplyOpposingSideDamageReduction(1, 95), Is.EqualTo(1));
            Assert.That(CastleSiegeRules.ApplyOpposingSideDamageReduction(0, 40), Is.EqualTo(0));
            Assert.That(CastleSiegeRules.ApplyOpposingSideDamageReduction(-5, 40), Is.EqualTo(-5));
        });
    }

    /// <summary>Verifies switched-off Castle Siege pending rewards are excluded from delivery and emit a warning log.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CastleSiegePendingRewardExcludesInactiveItemAndLogsWarningAsync()
    {
        var inactiveItem = new Model.ItemDefinition
        {
            Id = Guid.NewGuid(),
            Group = 14,
            Number = 222,
            Width = 1,
            Height = 1,
            Durability = 1,
            IsActive = false,
        };
        this.World.Configuration.Items.Add(inactiveItem);

        using (var context = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegePendingReward), false, this.World.Configuration))
        {
            var reward = context.CreateNew<CastleSiegePendingReward>();
            reward.CharacterId = this.Player.SelectedCharacter!.Id;
            reward.ItemDefinitionId = inactiveItem.Id;
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var plugIn = new CastleSiegePendingRewardPlugIn();
        await plugIn.PlayerStateChangedAsync(this.Player, PlayerState.CharacterSelection, PlayerState.EnteredWorld).ConfigureAwait(false);

        using var verifyContext = this.World.PersistenceContextProvider.CreateNewTypedContext(typeof(CastleSiegePendingReward), false, this.World.Configuration);
        var remaining = await verifyContext.GetAsync<CastleSiegePendingReward>().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.Inventory!.Items.Any(i => i.Definition == inactiveItem), Is.False);
            Assert.That(remaining.Any(r => r.CharacterId == this.Player.SelectedCharacter!.Id && r.ItemDefinitionId == inactiveItem.Id), Is.True);
            Assert.That(
                this.World.Logger.Levels.Zip(this.World.Logger.Messages)
                    .Any(pair => pair.First == LogLevel.Warning && pair.Second.Contains("switched off", StringComparison.OrdinalIgnoreCase)),
                Is.True);
        });
        this.World.Logger.Errors.Clear();
    }

    /// <summary>Verifies master skill calculated value cache isolates different <c>MaximumLevel</c> caps for the same formula.</summary>
    [Test]
    public void MasterSkillCacheSeparatesFormulaByMaxLevel()
    {
        const string formula = "level * 2.5 + 10";
        var cap10 = new SkillEntry
        {
            Skill = new Skill { MasterDefinition = new MasterSkillDefinition { ValueFormula = formula, MaximumLevel = 10 } },
            Level = 4,
        };
        var cap20 = new SkillEntry
        {
            Skill = new Skill { MasterDefinition = new MasterSkillDefinition { ValueFormula = formula, MaximumLevel = 20 } },
            Level = 6,
        };

        Assert.That(cap10.CalculateValue(), Is.EqualTo(20f));
        Assert.That(cap20.CalculateValue(), Is.EqualTo(25f));

        var field = typeof(MasterSkillExtensions).GetField("ValueCache", BindingFlags.NonPublic | BindingFlags.Static)!;
        var cache = (ConcurrentDictionary<(string Formula, int MaxLevel), ConcurrentDictionary<int, float?>>)field.GetValue(null)!;
        Assert.Multiple(() =>
        {
            Assert.That(cache.ContainsKey((formula, 10)), Is.True);
            Assert.That(cache.ContainsKey((formula, 20)), Is.True);
            Assert.That(cache[(formula, 10)].TryGetValue(4, out var v10), Is.True);
            Assert.That(v10, Is.EqualTo(20f));
            Assert.That(cache[(formula, 20)].TryGetValue(4, out _), Is.False);
            Assert.That(cache[(formula, 20)].TryGetValue(6, out var v20), Is.True);
            Assert.That(v20, Is.EqualTo(25f));
        });
    }

    /// <summary>Verifies level-compensation quest points are clamped to &gt;= 0 even for negative values or overflow.</summary>
    [Test]
    public void QuestLevelCompensationPointsAreClampedNonNegative()
    {
        Assert.Multiple(() =>
        {
            Assert.That(PointLimits.GetPointsOfQuest(300, 220, 3), Is.EqualTo(240));
            Assert.That(PointLimits.GetPointsOfQuest(200, 220, 3), Is.EqualTo(0));
            Assert.That(PointLimits.GetPointsOfQuest(300, 220, -5), Is.EqualTo(0));
            Assert.That(PointLimits.GetPointsOfQuest(int.MaxValue, 0, int.MaxValue), Is.EqualTo(int.MaxValue));
        });
    }

    /// <summary>Verifies <see cref="PositionResyncThrottle"/> limits resyncs to 1/s and resets immediately on move.</summary>
    [Test]
    public void PositionResyncThrottleEnforcesOnePerSecondAndResetsOnMove()
    {
        var clock = new ManualClock();
        var throttle = new PositionResyncThrottle(clock);

        Assert.Multiple(() =>
        {
            Assert.That(throttle.TryAcquire(), Is.True);
            Assert.That(throttle.TryAcquire(), Is.False);

            clock.Advance(500);
            Assert.That(throttle.TryAcquire(), Is.False);

            clock.Advance(500);
            Assert.That(throttle.TryAcquire(), Is.True);
            Assert.That(throttle.TryAcquire(), Is.False);

            throttle.Reset();
            Assert.That(throttle.TryAcquire(), Is.True);
        });
    }

    /// <summary>Verifies out-of-range area skill attempts throttle position resyncs to 1/s and reset on movement.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AreaSkillOutOfRangeResyncsOncePerSecondAndResetsOnMoveAsync()
    {
        this.Player.CurrentMap!.Terrain.SafezoneMap[this.Player.Position.X, this.Player.Position.Y] = false;
        this.Views.TakeLog();

        var skill = new Model.Skill { Id = Guid.NewGuid(), Number = 9, SkillType = SkillType.AreaSkillAutomaticHits, Range = 3 };
        this.Player.SkillList!.Learn(skill);

        var far = new HNMO.Pathfinding.Point((byte)Math.Min(250, this.Player.Position.X + 40), this.Player.Position.Y);
        var action = new AreaSkillAttackAction();

        await action.AttackAsync(this.Player, 0, (ushort)skill.Number, far, 0).ConfigureAwait(false);
        await action.AttackAsync(this.Player, 0, (ushort)skill.Number, far, 0).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog().Count(line => line.Contains(" Instant ", StringComparison.Ordinal)), Is.EqualTo(1));

        this.World.Clock.Advance(1000);
        await action.AttackAsync(this.Player, 0, (ushort)skill.Number, far, 0).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog().Count(line => line.Contains(" Instant ", StringComparison.Ordinal)), Is.EqualTo(1));

        // Reset via movement allows an immediate resync without waiting a full second.
        await this.Player.MoveAsync(new((byte)(this.Player.Position.X + 1), this.Player.Position.Y)).ConfigureAwait(false);
        this.Views.TakeLog();
        await action.AttackAsync(this.Player, 0, (ushort)skill.Number, far, 0).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog().Count(line => line.Contains(" Instant ", StringComparison.Ordinal)), Is.EqualTo(1));
    }

    /// <summary>Verifies <see cref="QolPlugIn.TryMineAsync"/> enforces cooldown and skips item generation when Zen is already full.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task QolMineSkipsItemGenerationWhenZenFullAndEnforcesCooldownAsync()
    {
        var rewardDef = new Model.ItemDefinition { Id = Guid.NewGuid(), Group = 14, Number = 13, Width = 1, Height = 1, Durability = 1 };
        this.World.Configuration.Items.Add(rewardDef);
        this.World.Configuration.MaximumInventoryMoney = 1000;

        var qol = new QolPlugIn
        {
            Configuration = new()
            {
                Enabled = true,
                MiningEnabled = true,
                MiningCooldownSeconds = 20,
                MiningRequiredItemGroup = -1,
                MiningAllowedMapNumbers = [this.Player.CurrentMap!.Definition.Number],
                MiningRewards = [new() { Weight = 100, NameEn = "Combo", NameVi = "Combo", ItemGroup = 14, ItemNumber = 13, Zen = 500 }],
            },
        };

        this.Player.TryAddMoney(300);
        var itemsBefore = this.Player.Inventory!.Items.Count;

        var (fullOk, fullMsg) = await qol.TryMineAsync(this.Player).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(fullOk, Is.False);
            Assert.That(fullMsg, Does.Contain("Zen"));
            Assert.That(this.Player.Inventory.Items.Count, Is.EqualTo(itemsBefore));
            Assert.That(this.Player.Money, Is.EqualTo(800));
        });

        // Spend Zen so mining succeeds, then verify cooldown blocks immediate retry.
        this.Player.TryRemoveMoney(500);
        var (ok, _) = await qol.TryMineAsync(this.Player).ConfigureAwait(false);
        var (cdOk, cdMsg) = await qol.TryMineAsync(this.Player).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(ok, Is.True);
            Assert.That(this.Player.Inventory.Items.Any(i => i.Definition == rewardDef), Is.True);
            Assert.That(cdOk, Is.False);
            Assert.That(cdMsg, Does.Contain("wait"));
        });
    }
}
