// <copyright file="RealmAdmissionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using System.Text.Json;
using HNMO.GameLogic;

/// <summary>Tests for <see cref="RealmAdmission"/>.</summary>
[TestFixture]
internal sealed class RealmAdmissionTests
{
    /// <summary>ADM-01, with the outcomes which Main has corrected (question 211 b).</summary>
    /// <param name="index">The number of the scenario.</param>
    [Test]
    public void Scenarios([Range(0, 4)] int index)
    {
        var scenarios = Cases.Input("ADM-01").GetProperty("scenarios");
        var outcomes = Cases.Expected("ADM-01").GetProperty("outcomes");
        Assert.That((scenarios.GetArrayLength(), outcomes.GetArrayLength()), Is.EqualTo((5, 5)));
        var (scenario, outcome) = (scenarios[index], outcomes[index]);
        var settings = scenario.GetProperty("settings");
        var admission = new RealmAdmission(
            new(Get(settings, "seasonSixEnabled"), Get(settings, "seasonNineEnabled"), Get(settings, "arenaEnabled"), Get(settings, "classicEnabled")),
            Get(scenario, "isHubLinked"),
            Get(scenario, "grandfathered"));
        Assert.That(!admission.IsAdmitted(RealmKind.SeasonSix), Is.EqualTo(Get(outcome, "s6ProcessExits")));
        Assert.That(admission.ShouldStartGameServers, Is.EqualTo(Get(outcome, "s6StartsGameAndChatServers")));
        Assert.That(admission.IsAdmitted(RealmKind.SeasonNine), Is.EqualTo(Get(outcome, "s9Admitted")));
        Assert.That(admission.IsAdmitted(RealmKind.Arena), Is.EqualTo(Get(outcome, "arenaAdmitted")));
        Assert.That(admission.IsAdmitted(RealmKind.Classic), Is.EqualTo(Get(outcome, "classicAdmitted")));
    }

    /// <summary>The other rules: which realms run, one letter for each.</summary>
    /// <param name="switches">The realms which are switched on.</param>
    /// <param name="isLinked">Whether the host is linked.</param>
    /// <param name="isGrandfathered">Whether the host has had several realms before.</param>
    /// <param name="expected">The realms whose servers run.</param>
    [TestCase("", false, false, "6")]
    [TestCase("9", false, false, "9")]
    [TestCase("9c", false, false, "")]
    [TestCase("9c", false, true, "9c")]
    [TestCase("9a", false, false, "9")]
    [TestCase("9a", true, false, "9a")]
    [TestCase("ca", true, false, "ac")]
    [TestCase("6a", false, true, "6a")]
    [TestCase("69ac", true, false, "69ac")]
    [TestCase("69ac", false, false, "6")]
    [TestCase("a", false, true, "")]
    public void Realms(string switches, bool isLinked, bool isGrandfathered, string expected)
    {
        var admission = new RealmAdmission(new(switches.Contains('6'), switches.Contains('9'), switches.Contains('a'), switches.Contains('c')), isLinked, isGrandfathered);
        var result = (admission.ShouldStartGameServers ? "6" : string.Empty)
            + (admission.IsAdmitted(RealmKind.SeasonNine) ? "9" : string.Empty)
            + (admission.IsAdmitted(RealmKind.Arena) ? "a" : string.Empty)
            + (admission.IsAdmitted(RealmKind.Classic) ? "c" : string.Empty);
        Assert.That(result, Is.EqualTo(expected));
    }

    private static bool Get(JsonElement element, string name) => element.GetProperty(name).GetBoolean();
}
