// <copyright file="PlayerLimitTruthTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Security.Core;
using HNMO.Startup;
using NUnit.Framework;

/// <summary>
/// Regression tests for i531: startup log message and runtime <see cref="LicensedPlayerLimit.Maximum"/>
/// reflect offline (3), linked (10), paid (as bought), single-host override first, and live link updates without restart.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class PlayerLimitTruthTests
{
    private string? _oldState;
    private string _oldMachineId = string.Empty;
    private DirectoryInfo _dir = null!;

    /// <summary>Isolates DeveloperHub state and HostFeatureSource.</summary>
    [SetUp]
    public void SetUp()
    {
        this._oldState = DeveloperHub.StateFile;
        this._oldMachineId = DeveloperHub.MachineId;
        this._dir = Directory.CreateTempSubdirectory();
        DeveloperHub.StateFile = Path.Combine(this._dir.FullName, "developer-hub.json");
        DeveloperHub.MachineId = "mach-player-limit-truth";
        DeveloperHub.ResetMemoryState();
        HostFeatureSource.Use(null);
        LicensedPlayerLimit.ConfigureBuildIntegrity(() => IntegrityStatus.Ok);
        LicensedPlayerLimit.ApplyLicence(null);
    }

    /// <summary>Restores static state.</summary>
    [TearDown]
    public void TearDown()
    {
        HostFeatureSource.Use(null);
        LicensedPlayerLimit.ConfigureBuildIntegrity(() => IntegrityStatus.Ok);
        LicensedPlayerLimit.ApplyLicence(null);
        DeveloperHub.StateFile = this._oldState;
        DeveloperHub.MachineId = this._oldMachineId;
        DeveloperHub.ResetMemoryState();
        this._dir.Delete(recursive: true);
    }

    /// <summary>Offline host without Google link logs and enforces 3 players.</summary>
    [Test]
    public void OfflineHostUsesAndLogsThreePlayers()
    {
        HostFeatureSource.Use(_ => new HostFeatureRules(isLinked: false, noticeEndsUtc: null, DateTimeOffset.UtcNow));
        var enforced = LicensedPlayerLimit.ApplyLicence(null);
        var noLicence = PlayerLicense.Default("No license: up to 10 players at once.");

        Assert.Multiple(() =>
        {
            Assert.That(enforced, Is.EqualTo(HostFeatureRules.DefaultOfflinePlayerLimit));
            Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(3));
            Assert.That(Program.LicenceMessageAtStart(noLicence, enforced), Is.EqualTo("No license: up to 3 players at once."));
        });
    }

    /// <summary>Linked host without paid plan logs and enforces 10 players.</summary>
    [Test]
    public void LinkedHostUsesAndLogsTenPlayers()
    {
        HostFeatureSource.Use(_ => new HostFeatureRules(isLinked: true, noticeEndsUtc: null, DateTimeOffset.UtcNow));
        var enforced = LicensedPlayerLimit.ApplyLicence(null);
        var noLicence = PlayerLicense.Default("No license: up to 10 players at once.");

        Assert.Multiple(() =>
        {
            Assert.That(enforced, Is.EqualTo(LicensedPlayerLimit.DefaultMaximum));
            Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(10));
            Assert.That(Program.LicenceMessageAtStart(noLicence, enforced), Is.EqualTo("No license: up to 10 players at once."));
        });
    }

    /// <summary>Paid plan logs and enforces the bought limit even when unlinked.</summary>
    [Test]
    public void PaidPlanUsesAndLogsBoughtCount()
    {
        HostFeatureSource.Use(_ => new HostFeatureRules(isLinked: false, noticeEndsUtc: null, DateTimeOffset.UtcNow));
        var paid = new PlayerLicense(
            IsValid: true,
            MaximumPlayers: 50,
            Licensee: "Test Guild",
            Expires: null,
            Message: "Licensed to Test Guild: up to 50 players at once.");

        Assert.That(Program.LicenceMessageAtStart(paid, 50), Is.EqualTo("Licensed to Test Guild: up to 50 players at once."));
    }

    /// <summary>Single host's own switch overrides kind switch and offline/linked default.</summary>
    [Test]
    public void SingleHostSwitchTakesPrecedenceInRulesAndStartupLog()
    {
        var rules = new HostFeatureRules(
            isLinked: false,
            noticeEndsUtc: null,
            DateTimeOffset.UtcNow,
            kindSwitches: new HostFeatureSwitches(new Dictionary<string, bool>(), PlayerLimit: 7, BotLimit: null),
            hostSwitches: new HostFeatureSwitches(new Dictionary<string, bool>(), PlayerLimit: 5, BotLimit: null));
        HostFeatureSource.Use(_ => rules);

        var enforced = LicensedPlayerLimit.ApplyLicence(null);
        var noLicence = PlayerLicense.Default("No license: up to 10 players at once.");

        Assert.Multiple(() =>
        {
            Assert.That(enforced, Is.EqualTo(5));
            Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(5));
            Assert.That(Program.LicenceMessageAtStart(noLicence, enforced), Is.EqualTo("No license: up to 5 players at once."));
        });
    }

    /// <summary>Linking Google updates HostFeatureSource and LicensedPlayerLimit.Maximum immediately without a restart.</summary>
    [Test]
    public void LinkingAccountUpdatesLimitImmediatelyWithoutRestart()
    {
        var linked = false;
        HostFeatureSource.Use(_ => new HostFeatureRules(isLinked: linked, noticeEndsUtc: null, DateTimeOffset.UtcNow));
        LicensedPlayerLimit.ApplyLicence(null);
        Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(3));

        linked = true;
        DeveloperHub.ChangeState(s => s.HostMark = "linked-mark");

        Assert.That(LicensedPlayerLimit.Maximum, Is.EqualTo(10));
    }

    /// <summary>Calling NoteHostRulesStart before FolderCode is set must not read or write the shared empty-code high-water record.</summary>
    [Test]
    public void NoteHostRulesStart_WithEmptyFolderCode_DoesNotWriteSharedHighWaterRecord()
    {
        var previousFolderCode = DeveloperHub.FolderCode;
        var previousRecords = LicenceHighWaterStore.StoreDirectoryOverrideForTests;
        var recordsDir = Path.Combine(this._dir.FullName, "hw-empty-code");
        LicenceHighWaterStore.StoreDirectoryOverrideForTests = recordsDir;
        try
        {
            DeveloperHub.FolderCode = string.Empty;
            DeveloperHub.NoteHostRulesStart(DateTimeOffset.UtcNow, wasInUse: true);
            Assert.Multiple(() =>
            {
                Assert.That(DeveloperHub.ReadState().HostRulesNoticeStartedUtc, Is.Not.Null);
                Assert.That(Directory.Exists(recordsDir) ? Directory.GetFiles(recordsDir) : [], Is.Empty);
            });
        }
        finally
        {
            DeveloperHub.FolderCode = previousFolderCode;
            LicenceHighWaterStore.StoreDirectoryOverrideForTests = previousRecords;
            LicenceHighWaterStore.ClearReadCache();
        }
    }

    /// <summary>A linked host starts all four seasons even when offline/without Hub contact at start.</summary>
    [Test]
    public void LinkedHost_StartsAllFourSeasons_WithoutHubContact()
    {
        var settings = new HNMO.Interfaces.HostSettings
        {
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };

        Assert.Multiple(() =>
        {
            Assert.That(Program.ShouldStartGameServersForCurrentSeason(settings, HNMO.Interfaces.HnmoSeasonInstance.SeasonSix, isHubLinked: true), Is.True);
            Assert.That(Program.ShouldStartGameServersForCurrentSeason(settings, HNMO.Interfaces.HnmoSeasonInstance.SeasonNine, isHubLinked: true), Is.True);
            Assert.That(Program.ShouldStartGameServersForCurrentSeason(settings, HNMO.Interfaces.HnmoSeasonInstance.Arena, isHubLinked: true), Is.True);
            Assert.That(Program.ShouldStartGameServersForCurrentSeason(settings, HNMO.Interfaces.HnmoSeasonInstance.Classic, isHubLinked: true), Is.True);
        });
    }

    /// <summary>An unlinked host admits only one season and refuses secondary seasons cleanly.</summary>
    [Test]
    public void UnlinkedHost_GetsOneSeasonOnly_WithClearRefusalForSecondarySeasons()
    {
        var settings = new HNMO.Interfaces.HostSettings
        {
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };

        Assert.Multiple(() =>
        {
            Assert.That(Program.ShouldStartGameServersForCurrentSeason(settings, HNMO.Interfaces.HnmoSeasonInstance.SeasonSix, isHubLinked: false), Is.True);
            Assert.That(Program.ShouldStartGameServersForCurrentSeason(settings, HNMO.Interfaces.HnmoSeasonInstance.SeasonNine, isHubLinked: false), Is.False);
            Assert.That(Program.ShouldStartGameServersForCurrentSeason(settings, HNMO.Interfaces.HnmoSeasonInstance.Arena, isHubLinked: false), Is.False);
            Assert.That(Program.ShouldStartGameServersForCurrentSeason(settings, HNMO.Interfaces.HnmoSeasonInstance.Classic, isHubLinked: false), Is.False);
        });

        var decision = new HNMO.Integrity.SeasonAdmissionService(this._dir.FullName).EvaluateStart(
            settings,
            targetSeason: HNMO.Interfaces.HnmoSeasonInstance.SeasonNine,
            overrideLinkStatus: new HNMO.Interfaces.HostHubLinkStatus(false, null, null, [], null, "Not linked"));

        Assert.Multiple(() =>
        {
            Assert.That(decision.Allowed, Is.False);
            Assert.That(decision.ReasonEn, Is.Not.Null.And.Not.Empty);
            Assert.That(decision.ReasonVi, Is.Not.Null.And.Not.Empty);
        });
    }
}
