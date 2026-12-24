// <copyright file="MapRulesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.PlugIns;

using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Tests.NPC;
using HNMO.GameLogic.Tests.World;

/// <summary>Tests for the rules of single maps.</summary>
[TestFixture]
internal sealed class MapRulesTests : GameContextTestBase
{
    /// <summary>At first there are no rules, and a new rule changes nothing.</summary>
    [Test]
    public void Defaults()
    {
        var settings = (MapRulesConfiguration)new MapRulesPlugIn().CreateDefaultConfig();
        Assert.That((settings.Enabled, settings.Rules.Count), Is.EqualTo((false, 0)));
        var rule = new MapRule();
        Assert.That((rule.PvpEnabled, rule.PkPenaltyEnabled, rule.ExpBonusPercent, rule.ItemDropBonusPercent, rule.ZenDropBonusPercent), Is.EqualTo((true, true, 0, 0, 0)));
        var limits = (GuildLimitsConfiguration)new GuildLimitsPlugIn().CreateDefaultConfig();
        Assert.That((limits.MinimumCreateLevel, limits.MaximumMembers, limits.MinimumAllianceGuildMembers), Is.EqualTo((150, 80, 10)));
    }

    /// <summary>The bonuses change the drops and the experience, but there is always a tenth left.</summary>
    /// <param name="percent">The bonus.</param>
    /// <param name="factor">The factor.</param>
    /// <returns>The task.</returns>
    [TestCase(0, 1)]
    [TestCase(50, 1.5)]
    [TestCase(-50, 0.5)]
    [TestCase(-90, 0.1)]
    [TestCase(-91, 0.1)]
    [TestCase(-300, 0.1)]
    public async Task BonusesAsync(int percent, double factor)
    {
        var plugIn = this.Add(new() { ItemDropBonusPercent = percent });
        Assert.That(this.GetDrops(), Is.EqualTo((factor, 1d)).Within(1e-9));
        plugIn.Configuration!.Rules[0] = new() { ZenDropBonusPercent = percent };
        Assert.That(this.GetDrops(), Is.EqualTo((1d, factor)).Within(1e-9));

        var player = await this.EnterAsync().ConfigureAwait(false);
        plugIn.Configuration!.Rules[0] = new() { ExpBonusPercent = percent };
        var args = new ExperienceCalculationArgs(player, new TestTarget(100, 100) { CurrentMap = this.World.FirstMap }, 1000);
        await plugIn.CalculateExperienceAsync(args).ConfigureAwait(false);
        Assert.That(args.Experience, Is.EqualTo(1000 * factor).Within(1e-9));
    }

    /// <summary>The rules stand beside the happy hour.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task HappyHourAsync()
    {
        this.Add(new() { ItemDropBonusPercent = 100 });
        var plugIn = new HappyHourPlugIn();
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        plugIn.ForceStart();
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        await plugIn.ExecuteTaskAsync(this.Game).ConfigureAwait(false);
        var rates = this.Game.DropRates.GetRates(this.World.FirstMap);
        Assert.That((rates.MapItems, rates.HappyHourItems, rates.ExcellentBonus), Is.EqualTo((2d, 1.15, 0.0005)));
    }

    /// <summary>A rule can forbid fights between players, or let them kill each other without a penalty.</summary>
    /// <param name="problem">Why the rule doesn't count, or which one does.</param>
    /// <param name="isPrevented">Whether a player can't hit another one.</param>
    /// <param name="isExempted">Whether a kill has no penalty.</param>
    /// <returns>The task.</returns>
    [TestCase("pvp", true, false)]
    [TestCase("penalty", false, true)]
    [TestCase("new", false, false)]
    [TestCase("off", false, false)]
    [TestCase("other map", false, false)]
    [TestCase("no settings", false, false)]
    public async Task FightsAsync(string problem, bool isPrevented, bool isExempted)
    {
        var plugIn = this.Add(new() { PvpEnabled = problem is "penalty" or "new", PkPenaltyEnabled = problem is "pvp" or "new" });
        plugIn.Configuration!.Enabled = problem != "off";
        plugIn.Configuration.Rules[0].MapNumber += (short)(problem == "other map" ? 1 : 0);
        plugIn.Configuration = problem == "no settings" ? null : plugIn.Configuration;
        var (first, second) = (await this.EnterAsync("A").ConfigureAwait(false), await this.EnterAsync("B").ConfigureAwait(false));
        var attack = new PlayerAttackingArgs(first, second);
        plugIn.PlayerAttacking(attack);
        var kill = new PlayerKillPenaltyExemptionArgs(first, second);
        plugIn.CheckExemption(kill);
        Assert.That((attack.Cancel, kill.IsExempted), Is.EqualTo((isPrevented, isExempted)));

        // What another plug-in has decided stays.
        (attack.Cancel, kill.IsExempted) = (true, true);
        plugIn.PlayerAttacking(attack);
        plugIn.CheckExemption(kill);
        Assert.That((attack.Cancel, kill.IsExempted), Is.EqualTo((true, true)));
    }

    private MapRulesPlugIn Add(MapRule rule)
    {
        rule.MapNumber = this.World.FirstMap.Definition.Number;
        var plugIn = new MapRulesPlugIn { Configuration = new() { Enabled = true, Rules = { rule } } };
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IFeaturePlugIn>(plugIn);
        return plugIn;
    }

    private (double Items, double Zen) GetDrops()
    {
        var rates = this.Game.DropRates.GetRates(this.World.FirstMap);
        return (rates.MapItems, rates.MapZen);
    }
}
