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
    [TestCase("9c", false, false, "9")]
    [TestCase("9c", false, true, "9")]
    [TestCase("9a", false, false, "9")]
    [TestCase("9a", true, false, "9a")]
    [TestCase("ca", true, false, "ac")]
    [TestCase("6a", false, true, "6")]
    [TestCase("69ac", true, false, "69ac")]
    [TestCase("69ac", false, false, "6")]
    [TestCase("a", false, true, "")]
    public void Realms(string switches, bool isLinked, bool isGrandfathered, string expected)
    {
        var admission = new RealmAdmission(new(switches.Contains('6'), switches.Contains('9'), switches.Contains('a'), switches.Contains('c')), isLinked, isGrandfathered);
        var result = FormatAdmitted(admission);
        Assert.That(result, Is.EqualTo(expected));
    }

    /// <summary>Unlinked hosts with multiple seasons follow priority 1 (previous multi-realm set), then 2 (sole season with characters), then 3 (S6.3, S9, Classic).</summary>
    [Test]
    public void UnlinkedMultiSeasonPriorityAndReasons()
    {
        var all = new RealmSwitches(true, true, true, true);

        // Priority 1: keeps the subset of previous realms that are still enabled.
        var p1 = new RealmAdmission(all, false, true, previousRealms: [RealmKind.SeasonNine, RealmKind.Classic]);
        Assert.Multiple(() =>
        {
            Assert.That(FormatAdmitted(p1), Is.EqualTo("9c"));
            Assert.That(p1.ShouldStartGameServers, Is.False);
            Assert.That(p1.ExclusionReasons.Keys, Is.EquivalentTo(new[] { RealmKind.SeasonSix, RealmKind.Arena }));
            Assert.That(p1.GetExclusionReason(RealmKind.SeasonSix), Does.Contain("already ran together").And.Contain("Season 9, Classic"));
            Assert.That(p1.GetExclusionReason(RealmKind.Arena), Does.Contain("link to the hub"));
            Assert.That(p1.GetExclusionReason(RealmKind.SeasonNine), Is.Null);
        });

        // Priority 1 with Arena in previous set keeps Arena alongside playable season.
        var p1WithArena = new RealmAdmission(all, false, true, previousRealms: [RealmKind.SeasonNine, RealmKind.Arena]);
        Assert.That(FormatAdmitted(p1WithArena), Is.EqualTo("9a"));

        // Unknown previous list confers no old multi-realm right even when isGrandfathered is true.
        var unknownListToRule2 = new RealmAdmission(all, false, true, previousRealms: null, soleRealmWithCharacters: RealmKind.Classic);
        var unknownListToRule3 = new RealmAdmission(new(false, true, true, true), false, true, previousRealms: null);
        Assert.Multiple(() =>
        {
            Assert.That(FormatAdmitted(unknownListToRule2), Is.EqualTo("c"));
            Assert.That(unknownListToRule2.GetExclusionReason(RealmKind.SeasonSix), Does.Contain("already had characters"));
            Assert.That(unknownListToRule2.GetExclusionReason(RealmKind.Arena), Does.Contain("link to the hub"));

            Assert.That(FormatAdmitted(unknownListToRule3), Is.EqualTo("9"));
            Assert.That(unknownListToRule3.GetExclusionReason(RealmKind.Classic), Does.Contain("Season 6.3, Season 9, Classic"));
            Assert.That(unknownListToRule3.GetExclusionReason(RealmKind.Arena), Does.Contain("link to the hub"));
        });

        // A previous list with only 1 realm confers no old multi-realm right and falls through to rules 2 / 3.
        var singleOldRealmToRule2 = new RealmAdmission(all, false, true, previousRealms: [RealmKind.SeasonNine], soleRealmWithCharacters: RealmKind.Classic);
        var singleOldRealmToRule3 = new RealmAdmission(new(false, true, false, true), false, true, previousRealms: [RealmKind.Classic]);
        Assert.Multiple(() =>
        {
            Assert.That(FormatAdmitted(singleOldRealmToRule2), Is.EqualTo("c"));
            Assert.That(singleOldRealmToRule2.GetExclusionReason(RealmKind.SeasonSix), Does.Contain("already had characters"));
            Assert.That(FormatAdmitted(singleOldRealmToRule3), Is.EqualTo("9"));
            Assert.That(singleOldRealmToRule3.GetExclusionReason(RealmKind.Classic), Does.Contain("Season 6.3, Season 9, Classic"));
        });

        // Single playable season ON that is NOT in previousRealms keeps Arena OFF even if Arena is in previousRealms.
        var arenaWithoutOldPartner = new RealmAdmission(
            new(true, false, true, false),
            false,
            true,
            previousRealms: [RealmKind.SeasonNine, RealmKind.Arena]);
        Assert.Multiple(() =>
        {
            Assert.That(FormatAdmitted(arenaWithoutOldPartner), Is.EqualTo("6"));
            Assert.That(arenaWithoutOldPartner.GetExclusionReason(RealmKind.Arena), Does.Contain("link to the hub"));
        });

        // Single playable season IN previousRealms together with Arena keeps both ON.
        var arenaWithOldPartner = new RealmAdmission(
            new(true, false, true, false),
            false,
            true,
            previousRealms: [RealmKind.SeasonSix, RealmKind.Arena]);
        Assert.Multiple(() =>
        {
            Assert.That(FormatAdmitted(arenaWithOldPartner), Is.EqualTo("6a"));
            Assert.That(arenaWithOldPartner.GetExclusionReason(RealmKind.Arena), Is.Null);
        });

        // Priority 1 falls through to Priority 2 if none of previous realms are still enabled.
        var p1Fallthrough = new RealmAdmission(
            new(true, false, false, true),
            false,
            true,
            previousRealms: [RealmKind.SeasonNine, RealmKind.Arena],
            soleRealmWithCharacters: RealmKind.Classic);
        Assert.Multiple(() =>
        {
            Assert.That(FormatAdmitted(p1Fallthrough), Is.EqualTo("c"));
            Assert.That(p1Fallthrough.GetExclusionReason(RealmKind.SeasonSix), Does.Contain("already had characters").And.Contain("Classic"));
        });

        // Priority 2: sole season with characters wins when enabled.
        var p2 = new RealmAdmission(all, false, false, soleRealmWithCharacters: RealmKind.Classic);
        Assert.Multiple(() =>
        {
            Assert.That(FormatAdmitted(p2), Is.EqualTo("c"));
            Assert.That(p2.ShouldStartGameServers, Is.False);
            Assert.That(p2.ExclusionReasons.Keys, Is.EquivalentTo(new[] { RealmKind.SeasonSix, RealmKind.SeasonNine, RealmKind.Arena }));
            Assert.That(p2.GetExclusionReason(RealmKind.SeasonSix), Does.Contain("already had characters").And.Contain("Classic"));
            Assert.That(p2.GetExclusionReason(RealmKind.SeasonNine), Does.Contain("đã có nhân vật"));
        });

        // Priority 2 ignored when that season is switched off -> Priority 3 picks S6.3, then S9, then Classic.
        var p3FromOff = new RealmAdmission(new(false, true, false, true), false, false, soleRealmWithCharacters: RealmKind.SeasonSix);
        Assert.Multiple(() =>
        {
            Assert.That(FormatAdmitted(p3FromOff), Is.EqualTo("9"));
            Assert.That(p3FromOff.GetExclusionReason(RealmKind.Classic), Does.Contain("Season 6.3, Season 9, Classic").And.Contain("Season 9"));
            Assert.That(p3FromOff.GetExclusionReason(RealmKind.SeasonNine), Is.Null);
        });
    }

    /// <summary>Season 9 without data doesn't count toward admission, priority, or keeping Arena alive.</summary>
    [Test]
    public void SeasonNineWithoutDataDoesNotCount()
    {
        var s9AndClassic = new RealmAdmission(
            new(false, true, false, true),
            false,
            false,
            hasSeasonNineData: false,
            soleRealmWithCharacters: RealmKind.SeasonNine);

        var s9AndArenaOnly = new RealmAdmission(
            new(false, true, true, false),
            true,
            false,
            hasSeasonNineData: false);

        var s9OnlyLinked = new RealmAdmission(
            new(false, true, false, false),
            true,
            false,
            hasSeasonNineData: false);

        Assert.Multiple(() =>
        {
            Assert.That(FormatAdmitted(s9AndClassic), Is.EqualTo("c"));
            Assert.That(s9AndClassic.GetExclusionReason(RealmKind.SeasonNine), Does.Contain("data is missing").And.Contain("Thiếu dữ liệu Mùa 9"));
            Assert.That(s9AndClassic.GetExclusionReason(RealmKind.Classic), Is.Null);

            Assert.That(FormatAdmitted(s9AndArenaOnly), Is.Empty);
            Assert.That(s9AndArenaOnly.GetExclusionReason(RealmKind.SeasonNine), Does.Contain("data is missing"));
            Assert.That(s9AndArenaOnly.GetExclusionReason(RealmKind.Arena), Does.Contain("can't run alone").And.Contain("không thể chạy một mình"));

            Assert.That(FormatAdmitted(s9OnlyLinked), Is.Empty);
            Assert.That(s9OnlyLinked.ShouldStartGameServers, Is.False);
            Assert.That(s9OnlyLinked.GetExclusionReason(RealmKind.SeasonNine), Does.Contain("data is missing"));
        });
    }

    private static string FormatAdmitted(RealmAdmission admission)
        => (admission.ShouldStartGameServers ? "6" : string.Empty)
            + (admission.IsAdmitted(RealmKind.SeasonNine) ? "9" : string.Empty)
            + (admission.IsAdmitted(RealmKind.Arena) ? "a" : string.Empty)
            + (admission.IsAdmitted(RealmKind.Classic) ? "c" : string.Empty);

    private static bool Get(JsonElement element, string name) => element.GetProperty(name).GetBoolean();
}
