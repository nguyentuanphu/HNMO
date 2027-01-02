// <copyright file="AgilityBreakpointCallTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic.Classic;
using NUnit.Framework;

/// <summary>
/// Verifies Classic agility breakpoint cadence on foot and mounted, with the toggle off by default.
/// </summary>
[TestFixture]
public sealed class AgilityBreakpointCallTests
{
    [Test]
    public void ClassicAgilityBreakpoint_OnFootStallBand_SlowsDownWhenActive()
    {
        var onFoot = ClassicQuirksEvaluator.EvaluateAgilityBreakpointCadence(
            agility: 6000,
            skillNumber: 9,
            standardCadenceTicks: 100,
            isAgilityBugActive: true,
            isMountedOnDinorantOrUniria: false);

        Assert.That(onFoot, Is.EqualTo(103));
    }

    [Test]
    public void ClassicAgilityBreakpoint_MountedStallBand_BypassesStall()
    {
        var mounted = ClassicQuirksEvaluator.EvaluateAgilityBreakpointCadence(
            agility: 6000,
            skillNumber: 9,
            standardCadenceTicks: 100,
            isAgilityBugActive: true,
            isMountedOnDinorantOrUniria: true);

        Assert.That(mounted, Is.EqualTo(100));
    }

    [Test]
    public void ClassicAgilityBreakpoint_ToggleOff_LeavesCadenceUnchanged()
    {
        var onFoot = ClassicQuirksEvaluator.EvaluateAgilityBreakpointCadence(
            agility: 6000,
            skillNumber: 9,
            standardCadenceTicks: 100,
            isAgilityBugActive: false,
            isMountedOnDinorantOrUniria: false);

        var mounted = ClassicQuirksEvaluator.EvaluateAgilityBreakpointCadence(
            agility: 6000,
            skillNumber: 9,
            standardCadenceTicks: 100,
            isAgilityBugActive: false,
            isMountedOnDinorantOrUniria: true);

        Assert.Multiple(() =>
        {
            Assert.That(onFoot, Is.EqualTo(100));
            Assert.That(mounted, Is.EqualTo(100));
        });
    }
}
