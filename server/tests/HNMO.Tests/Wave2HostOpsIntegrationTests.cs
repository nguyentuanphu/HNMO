// <copyright file="Wave2HostOpsIntegrationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System.Linq;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Cross-module Wave 2 host-ops integration tests (<c>feat/110-w2-hvr-host-ops-rollup</c>).
/// </summary>
[TestFixture]
public sealed class Wave2HostOpsIntegrationTests
{
    /// <summary>Verifies Classic 0.97d AutoPlay locked OFF, advisor ceiling enforcement, and Cross-Host Passport default-OFF + 5,120 B + one-way invariants.</summary>
    [Test]
    public void Wave2Invariants_EnforceClassicLockedOffAdvisorCeilingAndPassportDefaultOff()
    {
        // 1. Classic 0.97d AutoPlay + Off-Attack locked OFF even if operator passes Ultimate/Enabled=true
        var classicPolicy = (AutoPlayHostPolicy.CreateDefaultSafe() with
        {
            RealmKey = "classic",
            Mode = AutoPlayTierMode.Ultimate,
            Enabled = true,
            OffAttack = new OffAttackGuardrails(Enabled: true, MaxHoursPerDay: 8, AllowedMapIds: new[] { 0 }),
        }).Normalize();
        Assert.That(classicPolicy.ClassicAutoPlayLockedOff, Is.True);
        Assert.That(classicPolicy.Enabled, Is.False);
        Assert.That(classicPolicy.Mode, Is.EqualTo(AutoPlayTierMode.Classic));
        Assert.That(classicPolicy.CanUseAutoPlay(100, isVip: true), Is.False);
        Assert.That(classicPolicy.CanUseOffAttack(0, 0, 100, isVip: true), Is.False);

        // 2. forbidExceedingAdvisorCeiling: true refuses saves exceeding Bots Capacity Advisor ceiling
        var endgame = BotPresetsAndAntiKsPolicy.GetPreset(BotPopulationPresetId.EndgamePvpBoss);
        Assert.That(endgame.ForbidExceedingAdvisorCeiling, Is.True);
        Assert.That(BotPresetsAndAntiKsPolicy.CanSavePolicy(endgame, maxPlayers: 500, isHostLinked: true), Is.False);
        var (boundedCount, capResult) = BotPresetsAndAntiKsPolicy.EvaluatePresetForHour(endgame, hourUtc: 14, maxPlayers: 500, isHostLinked: true);
        Assert.That(boundedCount, Is.LessThanOrEqualTo(capResult.MaxAllowedByCapacityRule));

        // 3. Cross-Host Passport DEFAULT OFF fail-closed + <= 5,120 B + read_only_one_way=true + writeBackToOriginDb=false
        var gate = CrossHostVenueGateConfig.CreateDefaultOff();
        Assert.That(gate.Enabled, Is.False);
        var input = new CrossHostPassportExportInput(
            "Hero01",
            "S6MAIN",
            "DK",
            2,
            "s6",
            "equalized",
            "hub-arena-01",
            new PassportAppearanceSnapshot(1, 0, 0, 0, 1, 2, 13, null, null, new[] { 1, 2 }),
            new PassportStatsSnapshot(400, 50, 400, 400, 200, 100, 0, 1100, 4000, 800, 1500, 400),
            Enumerable.Range(0, 4).Select(s => new PassportEquippedItemDescriptor(s, 7, 1, 13, true, true, 4, 0, 0, System.Array.Empty<int>(), 0, 0)).ToArray());

        Assert.That(CrossHostCharacterPassportExporter.Export(gate, input).Exported, Is.False);

        var openGate = new CrossHostVenueGateConfig(true, "on", true, true, true);
        var exported = CrossHostCharacterPassportExporter.Export(openGate, input);
        Assert.That(exported.Exported, Is.True);
        Assert.That(exported.PayloadByteCount, Is.LessThanOrEqualTo(5120));
        Assert.That(exported.PassportJson, Does.Contain("\"read_only_one_way\":true"));
        Assert.That(exported.PassportJson, Does.Contain("\"writeBackToOriginDb\":false"));

        // 4. Community links allowlist rejects untrusted domains
        var links = new HubCommunityLinksClient();
        var state = links.UpdateFromHubJson("""{"communityLinks":{"discordEnabled":true,"discordUrl":"https://discord.gg/hnmo","zaloEnabled":true,"zaloUrl":"https://evil.example/z"}}""");
        Assert.That(state.Discord.IsVisible, Is.True);
        Assert.That(state.Zalo.IsVisible, Is.False);
    }
}
