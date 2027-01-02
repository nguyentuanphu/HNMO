// <copyright file="HnmoWindowSwitchesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Linq;
using System.Text.Json;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.PlayerRanking;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.GameLogic.PlugIns.TopUpMilestones;
using HNMO.Integrity;
using HNMO.Security.Core;

/// <summary>
/// Tests the list of HNMO windows which are off, which the desktop game's window menu leaves out.
/// </summary>
[TestFixture]
public sealed class HnmoWindowSwitchesTests
{
    /// <summary>A window goes from the list when its feature runs, and comes back when the host switches it off.</summary>
    [Test]
    public void AWindowFollowsItsFeature()
    {
        var game = GameContextTestHelper.CreateGameContext();
        if (MissionsPlugIn.Get(game) is null)
        {
            game.PlugInManager.RegisterPlugIn<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn, MissionsPlugIn>();
        }

        Assert.That(HnmoWindowSwitches.Off(game, false), Does.Not.Contain("missions"));
        game.PlugInManager.DeactivatePlugIn<MissionsPlugIn>();
        Assert.That(HnmoWindowSwitches.Off(game, false), Does.Contain("missions"));
    }

    /// <summary>The host can switch the rankings off and keep the plug-in for the stat points window.</summary>
    [Test]
    public void TheRankingsFollowTheirOwnSwitch()
    {
        var game = GameContextTestHelper.CreateGameContext();
        if (PlayerRankingPlugIn.Get(game) is null)
        {
            game.FeaturePlugIns.AddPlugIn(new PlayerRankingPlugIn(), true);
        }

        var plugIn = PlayerRankingPlugIn.Get(game)!;
        plugIn.Configuration = new PlayerRankingConfiguration();
        Assert.That(HnmoWindowSwitches.Off(game, false), Does.Not.Contain("rankings"));
        Assert.That(HnmoWindowSwitches.Off(game, true), Does.Not.Contain("rankings"));
        plugIn.Configuration.EnableRankings = false;
        Assert.That(HnmoWindowSwitches.Off(game, false), Does.Contain("rankings"));
        Assert.That(HnmoWindowSwitches.Off(game, false), Does.Not.Contain("addStats"));
        plugIn.Configuration.EnableBulkAddStats = false;
        Assert.That(HnmoWindowSwitches.Off(game, false), Does.Contain("addStats"));
    }

    /// <summary>The top-up milestones are off until the host switches them on.</summary>
    [Test]
    public void TheTopUpMilestonesFollowTheirPlugIn()
    {
        var game = GameContextTestHelper.CreateGameContext();
        if (TopUpMilestonesPlugIn.Get(game) is null)
        {
            game.PlugInManager.RegisterPlugIn<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn, TopUpMilestonesPlugIn>();
            game.PlugInManager.ActivatePlugIn<TopUpMilestonesPlugIn>();
        }

        Assert.That(HnmoWindowSwitches.Off(game, false), Does.Not.Contain("topUpMilestones"));
        game.PlugInManager.DeactivatePlugIn<TopUpMilestonesPlugIn>();
        Assert.That(HnmoWindowSwitches.Off(game, false), Does.Contain("topUpMilestones"));
    }

    /// <summary>Classic leaves these windows out by default (Market, Escrow, and VIP are opted in per plugin).</summary>
    [Test]
    public void ClassicLeavesItsMissingWindowsOut()
    {
        var off = HnmoWindowSwitches.Off(GameContextTestHelper.CreateGameContext(), true);
        Assert.That(new[] { "jewelBank", "marriage", "seasonPlan", "leftovers", "mountChain" }, Is.SubsetOf(off));
        Assert.That(off, Is.Unique);
    }

    /// <summary>The desktop game reads the list from the realm's settings.</summary>
    [Test]
    public void TheRealmSettingsNameTheWindows()
    {
        var json = SeasonNineSystemsPlugIn.BuildRealmClientStateJson(GameContextTestHelper.CreateGameContext());
        using var state = JsonDocument.Parse(json);
        var off = state.RootElement.GetProperty("windowsOff").EnumerateArray().Select(name => name.GetString()).ToList();
        Assert.That(off, Is.Not.Empty);
        Assert.That(state.RootElement.GetProperty("eventsTableReminders").GetBoolean(), Is.False);
        Assert.That(state.RootElement.GetProperty("inspectEquipment").GetBoolean(), Is.False);
        DesktopAnswerFiles.Check("client-settings", json);
    }

    /// <summary>Events Timetable and Equipment Inspect switches follow Hub policy across seasons.</summary>
    [Test]
    public void EventsAndInspectFollowHubFeaturePolicy()
    {
        var prev = SeasonNineSystemsPlugIn.EvaluateFeaturePolicyOverride;
        try
        {
            var policy = new EffectiveFeaturePolicyState(
                FeaturePolicyStatus.Valid,
                IsVerified: true,
                EnforceFeatureGates: false,
                GlobalDisable: [],
                EnabledFeatures: ["events_table_reminders", "inspect_equipment"],
                DisabledFeatures: [],
                Revision: 1,
                IssuedAt: null,
                ExpiresAt: null,
                Message: string.Empty);
            SeasonNineSystemsPlugIn.EvaluateFeaturePolicyOverride = () => policy;

            var json = SeasonNineSystemsPlugIn.BuildRealmClientStateJson(GameContextTestHelper.CreateGameContext());
            using var state = JsonDocument.Parse(json);
            Assert.That(state.RootElement.GetProperty("eventsTableReminders").GetBoolean(), Is.True);
            Assert.That(state.RootElement.GetProperty("inspectEquipment").GetBoolean(), Is.True);
        }
        finally
        {
            SeasonNineSystemsPlugIn.EvaluateFeaturePolicyOverride = prev;
        }
    }
}
