// <copyright file="LearntSkillsKeepAfterResetTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.ResetOptions;
using NUnit.Framework;

/// <summary>
/// Tests for N125 (<see cref="ResetOptionsConfiguration.LearntSkillsNeedNoLevelAfterReset"/>, OFF by default):
/// verifies off = unchanged, on + 0 resets = unchanged, on + 1 reset = Chaotic Diseier and master skill allowed at level 1,
/// energy requirement still enforced, and toggling acts live on a running server.
/// </summary>
[TestFixture]
public sealed class LearntSkillsKeepAfterResetTests
{
    private static Skill CreateSkill(short number, int levelReq, int energyReq)
    {
        var skill = new HNMO.Persistence.BasicModel.Skill { Number = number, Name = $"Skill#{number}" };
        if (levelReq > 0)
        {
            skill.Requirements.Add(new HNMO.Persistence.BasicModel.AttributeRequirement { Attribute = Stats.Level, MinimumValue = levelReq });
        }

        if (energyReq > 0)
        {
            skill.Requirements.Add(new HNMO.Persistence.BasicModel.AttributeRequirement { Attribute = Stats.TotalEnergy, MinimumValue = energyReq });
        }

        return skill;
    }

    [Test]
    public async Task LearntSkillsNeedNoLevelAfterReset_RespectsSwitchResetsEnergyAndLiveToggleAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var config = new ResetOptionsConfiguration();
        Assert.That(config.LearntSkillsNeedNoLevelAfterReset, Is.False, "Must default to OFF.");

        var plugin = new ResetOptionsPlugIn { Configuration = config };
        player.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn>(plugin);

        var chaoticDiseier = CreateSkill(238, levelReq: 100, energyReq: 84);
        var fireBurstStr = CreateSkill(508, levelReq: 74, energyReq: 20);
        await player.SkillList!.AddLearnedSkillAsync(chaoticDiseier).ConfigureAwait(false);
        await player.SkillList!.AddLearnedSkillAsync(fireBurstStr).ConfigureAwait(false);

        player.Attributes![Stats.Level] = 1;
        player.Attributes![Stats.BaseEnergy] = 100;
        player.Attributes![Stats.Resets] = 1;

        TestContext.Out.WriteLine(
            $"DIAG: active={player.GameContext.PlugInManager.GetActivePlugInsOf<HNMO.GameLogic.PlugIns.IPlayerStateChangedPlugIn>().OfType<ResetOptionsPlugIn>().Any()} "
            + $"lvl={player.Attributes[Stats.Level]} ene={player.Attributes[Stats.TotalEnergy]} rst={player.Attributes[Stats.Resets]} "
            + $"has238={player.SkillList.ContainsSkill(238)} has508={player.SkillList.ContainsSkill(508)}");

        // 1. OFF (default) -> behaves as today (blocked at level 1).
        Assert.Multiple(() =>
        {
            Assert.That(player.CompliesRequirements(chaoticDiseier), Is.False);
            Assert.That(player.CompliesRequirements(fireBurstStr), Is.False);
        });

        // 2. ON + 0 resets -> behaves as today (blocked at level 1).
        config.LearntSkillsNeedNoLevelAfterReset = true;
        player.Attributes![Stats.Resets] = 0;
        Assert.Multiple(() =>
        {
            Assert.That(player.CompliesRequirements(chaoticDiseier), Is.False);
            Assert.That(player.CompliesRequirements(fireBurstStr), Is.False);
        });

        // 3. ON + 1 reset -> both Chaotic Diseier (#238) and Master skill (#508) allowed at level 1 (acts live).
        player.Attributes![Stats.Resets] = 1;
        Assert.Multiple(() =>
        {
            Assert.That(player.CompliesRequirements(chaoticDiseier), Is.True);
            Assert.That(player.CompliesRequirements(fireBurstStr), Is.True);
        });

        // 4. Too little Energy is STILL refused even with ON + 1 reset.
        player.Attributes![Stats.BaseEnergy] = 50;
        Assert.That(player.CompliesRequirements(chaoticDiseier), Is.False);

        // 5. Unlearnt skill still requires level even with ON + 1 reset + enough energy.
        var unlearnt = CreateSkill(236, levelReq: 100, energyReq: 0);
        Assert.That(player.CompliesRequirements(unlearnt), Is.False);

        // 6. Toggling OFF live immediately blocks again.
        player.Attributes![Stats.BaseEnergy] = 100;
        config.LearntSkillsNeedNoLevelAfterReset = false;
        Assert.That(player.CompliesRequirements(chaoticDiseier), Is.False);
    }
}
