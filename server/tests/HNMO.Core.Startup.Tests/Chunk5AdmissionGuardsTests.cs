// <copyright file="Chunk5AdmissionGuardsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Startup.Tests;

using HNMO.GameLogic;

/// <summary>Unit tests for Chunk 5B season admission save guards, grandfather probe tri-state, unknown probe seasons, and default host bot limit.</summary>
[TestFixture]
internal sealed class Chunk5AdmissionGuardsTests
{
    /// <summary>Refuses disabling the last visible enabled season while another enabled season stays hidden.</summary>
    [Test]
    public void EvaluateSaveRefusesLastVisibleSeasonWhenHiddenEnabledSeasonRemains()
    {
        var currentEnabled = new Dictionary<RealmKind, bool>
        {
            [RealmKind.SeasonSix] = true,
            [RealmKind.SeasonNine] = true,
            [RealmKind.Classic] = false,
        };
        var currentVisible = new Dictionary<RealmKind, bool>
        {
            [RealmKind.SeasonSix] = true,
            [RealmKind.SeasonNine] = false,
            [RealmKind.Classic] = false,
        };
        var proposedEnabled = new Dictionary<RealmKind, bool>
        {
            [RealmKind.SeasonSix] = false,
            [RealmKind.SeasonNine] = true,
            [RealmKind.Classic] = false,
        };

        var decision = SeasonAdmissionSaveRules.EvaluateSave(currentEnabled, currentVisible, proposedEnabled);

        Assert.Multiple(() =>
        {
            Assert.That(decision.IsAllowed, Is.False);
            Assert.That(decision.ErrorCode, Is.EqualTo(SeasonAdmissionSaveRules.LastVisibleSeasonErrorCode));
            Assert.That(decision.Message, Does.Contain("last visible enabled season"));
            Assert.That(decision.Message, Does.Contain("mùa hiển thị đang bật cuối cùng"));
        });
    }

    /// <summary>Allows disabling a visible enabled season when another visible enabled season remains or no hidden enabled season stays on.</summary>
    [Test]
    public void EvaluateSaveAllowsWhenAnotherVisibleRemainsOrNoHiddenEnabledRemains()
    {
        var twoVisible = new Dictionary<RealmKind, bool>
        {
            [RealmKind.SeasonSix] = true,
            [RealmKind.SeasonNine] = true,
            [RealmKind.Classic] = true,
        };
        var visibilityTwoVisible = new Dictionary<RealmKind, bool>
        {
            [RealmKind.SeasonSix] = true,
            [RealmKind.SeasonNine] = true,
            [RealmKind.Classic] = false,
        };
        var disableOneVisible = new Dictionary<RealmKind, bool>
        {
            [RealmKind.SeasonSix] = false,
            [RealmKind.SeasonNine] = true,
            [RealmKind.Classic] = true,
        };
        Assert.That(SeasonAdmissionSaveRules.EvaluateSave(twoVisible, visibilityTwoVisible, disableOneVisible).IsAllowed, Is.True);

        var onlyVisible = new Dictionary<RealmKind, bool>
        {
            [RealmKind.SeasonSix] = true,
            [RealmKind.SeasonNine] = true,
        };
        var onlyS6Visible = new Dictionary<RealmKind, bool>
        {
            [RealmKind.SeasonSix] = true,
            [RealmKind.SeasonNine] = false,
        };
        var disableBoth = new Dictionary<RealmKind, bool>
        {
            [RealmKind.SeasonSix] = false,
            [RealmKind.SeasonNine] = false,
        };
        Assert.That(SeasonAdmissionSaveRules.EvaluateSave(onlyVisible, onlyS6Visible, disableBoth).IsAllowed, Is.True);
    }

    /// <summary>Verifies <see cref="GrandfatherProbeResult.Unknown"/> defers sealing and grants no unverified multi-realm right.</summary>
    [Test]
    public void GrandfatherProbeUnknownDefersSealingAndDeniesMultiRealmRight()
    {
        var switches = new RealmSwitches(true, true, true, true);
        var admission = new RealmAdmission(
            switches,
            isLinked: false,
            isGrandfathered: true,
            hasSeasonNineData: true,
            previousRealms: [RealmKind.SeasonSix, RealmKind.SeasonNine, RealmKind.Arena],
            soleRealmWithCharacters: RealmKind.Classic,
            grandfatherProbe: GrandfatherProbeResult.Unknown);

        Assert.Multiple(() =>
        {
            Assert.That(admission.ShouldDeferSealing, Is.True);
            Assert.That(admission.ShouldStartGameServers, Is.False);
            Assert.That(admission.IsAdmitted(RealmKind.Classic), Is.True);
            Assert.That(admission.IsAdmitted(RealmKind.SeasonNine), Is.False);
            Assert.That(admission.IsAdmitted(RealmKind.Arena), Is.False);
        });
    }

    /// <summary>Verifies an unlinked single playable season is admitted even when present in <c>UnknownProbeSeasons</c>.</summary>
    [Test]
    public void SinglePlayableUnlinkedSeasonIsAdmittedDespiteUnknownProbeSeasons()
    {
        var switches = new RealmSwitches(false, false, false, true);
        var admission = new RealmAdmission(
            switches,
            isLinked: false,
            isGrandfathered: false,
            grandfatherProbe: GrandfatherProbeResult.Unknown,
            unknownProbeSeasons: [RealmKind.Classic]);

        Assert.Multiple(() =>
        {
            Assert.That(admission.ShouldDeferSealing, Is.True);
            Assert.That(admission.IsAdmitted(RealmKind.Classic), Is.True);
            Assert.That(admission.UnknownProbeSeasons, Is.EquivalentTo(new[] { RealmKind.Classic }));
        });
    }

    /// <summary>Verifies default <see cref="IServerHostSettings.BotLimit"/> is <c>null</c>.</summary>
    [Test]
    public void ServerHostSettingsDefaultBotLimitIsNull()
    {
        IServerHostSettings settings = new RealmServerSettings(0);
        Assert.That(settings.BotLimit, Is.Null);
    }
}
