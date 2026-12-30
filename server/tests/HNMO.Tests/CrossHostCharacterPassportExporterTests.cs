// <copyright file="CrossHostCharacterPassportExporterTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Tests;

using System.Linq;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="CrossHostCharacterPassportExporter"/> (<c>cross-host-passport.v1.json</c>).
/// </summary>
[TestFixture]
public sealed class CrossHostCharacterPassportExporterTests
{
    /// <summary>Verifies default-OFF gate, read_only_one_way / writeBackToOriginDb invariants, Classic bracket rule, and &lt;= 5,120 B cap.</summary>
    [Test]
    public void Export_EnforcesDefaultOffAntiDupeInvariantsAnd5KbBudget()
    {
        var input = new CrossHostPassportExportInput(
            DisplayName: "DragonHero",
            HostTag: "VN-S6",
            ClassCode: "DK",
            ClassEvolutionTier: 2,
            RealmKind: "s6",
            RulesMode: "equalized",
            TargetVenueId: "hub-arena-sea-01",
            new PassportAppearanceSnapshot(1, 2, 3, 1, 2, 10, 13, null, null, new[] { 1, 2, 3, 4, 5 }),
            new PassportStatsSnapshot(400, 100, 500, 500, 300, 200, 0, 1500, 5000, 1000, 2000, 500),
            Enumerable.Range(0, 12).Select(slot => new PassportEquippedItemDescriptor(
                slot, 7, 1, 13, true, true, 7, 63, 0, new[] { 1, 2, 3 }, 0, 0)).ToArray());

        // 1. Default OFF refuses export
        var defaultGate = CrossHostVenueGateConfig.CreateDefaultOff();
        Assert.That(defaultGate.IsExportAllowed, Is.False);
        var blocked = CrossHostCharacterPassportExporter.Export(defaultGate, input);
        Assert.That(blocked.Exported, Is.False);
        Assert.That(blocked.PassportJson, Is.Null);

        // 2. Unverified Google account on Host refuses export (requireVerifiedGoogleLogin=true)
        var openGate = new CrossHostVenueGateConfig(true, "pilot", true, true, true);
        var noGoogle = CrossHostCharacterPassportExporter.Export(openGate, input, hostHasVerifiedGoogleLogin: false);
        Assert.That(CrossHostCharacterPassportExporter.RequireVerifiedGoogleLogin, Is.True);
        Assert.That(noGoogle.Exported, Is.False);
        Assert.That(noGoogle.ErrorEn, Does.Contain("Google"));

        // 3. Enabled 4-layer gate + verified Google account exports <= 5,120 B JSON with read_only_one_way=true & writeBackToOriginDb=false
        var ok = CrossHostCharacterPassportExporter.Export(openGate, input, hostHasVerifiedGoogleLogin: true);
        Assert.That(ok.Exported, Is.True);
        Assert.That(ok.PayloadByteCount, Is.LessThanOrEqualTo(CrossHostCharacterPassportExporter.MaxPayloadBytes));
        Assert.That(ok.PassportJson, Does.Contain("\"read_only_one_way\":true"));
        Assert.That(ok.PassportJson, Does.Contain("\"writeBackToOriginDb\":false"));
        Assert.That(ok.PassportJson, Does.Contain("DragonHero [VN-S6]"));

        // 3. Classic realm rejects DL/SUM/RF and sets bracketPool=classic_only for DK
        var classicBadClass = CrossHostCharacterPassportExporter.Export(openGate, input with { RealmKind = "classic", ClassCode = "SUM" });
        Assert.That(classicBadClass.Exported, Is.False);

        var classicOk = CrossHostCharacterPassportExporter.Export(openGate, input with { RealmKind = "classic", ClassCode = "DK" });
        Assert.That(classicOk.Exported, Is.True);
        Assert.That(classicOk.PassportJson, Does.Contain("\"bracketPool\":\"classic_only\""));
    }
}
