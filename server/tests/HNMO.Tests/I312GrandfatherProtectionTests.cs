// <copyright file="I312GrandfatherProtectionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework;
using NUnit.Framework;

/// <summary>
/// Requirements tests for i312 H2: genuine pre-1.0.8 multi-season hosts keep grandfathering via
/// OS-protected, machine-bound once-only storage outside the save folder, while settings-file shape
/// alone or newly added realms after the first 1.0.8 check never grant multi-season access without a Hub link.
/// </summary>
[TestFixture]
[NonParallelizable]
public class I312GrandfatherProtectionTests
{
    private string _tempDir = string.Empty;
    private string _saveDir = string.Empty;
    private string _sealDir = string.Empty;

    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-i312-h2-{Guid.NewGuid():N}");
        this._saveDir = Path.Combine(this._tempDir, "save");
        this._sealDir = Path.Combine(this._tempDir, "protected-seal");
        Directory.CreateDirectory(this._saveDir);

        GrandfatherSealStore.StoreDirectoryOverrideForTests = this._sealDir;
        GrandfatherSealStore.MachineEntropyOverrideForTests = "TEST-MACHINE-GUID-001";
        GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = null;
        GrandfatherSealStore.RegisterPre108DatabaseProbe(null);
    }

    [TearDown]
    public void TearDown()
    {
        GrandfatherSealStore.StoreDirectoryOverrideForTests = null;
        GrandfatherSealStore.MachineEntropyOverrideForTests = null;
        GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = null;
        GrandfatherSealStore.RegisterPre108DatabaseProbe(null);
        if (Directory.Exists(this._tempDir))
        {
            try
            {
                Directory.Delete(this._tempDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>Verifies settings-file JSON shape and save-folder state files alone grant nothing (and never poison checked=true before DB probe).</summary>
    [Test]
    public void SettingsShapeAndStateFilesAloneGrantNothing()
    {
        var settingsPath = Path.Combine(this._saveDir, HostSettingsStore.FileName);
        File.WriteAllText(settingsPath, """{ "seasonNineEnabled": true, "arenaEnabled": true }""");
        File.WriteAllText(Path.Combine(this._saveDir, "hnmo-state.json"), "{}");
        Directory.CreateDirectory(Path.Combine(this._saveDir, "s9"));
        File.WriteAllText(Path.Combine(this._saveDir, "s9", "hnmo-state.json"), "{}");

        // No DB probe registered yet: returns empty and does NOT lock out a later real DB probe.
        Assert.That(GrandfatherSealStore.DetectGenuinePre108Realms(this._saveDir), Is.Empty);
        var early = HostSettingsStore.LoadOrMigrate(settingsPath, null, null);
        Assert.Multiple(() =>
        {
            Assert.That(early.GrandfatheredMultiSeason, Is.False);
            Assert.That(HostSettingsStore.IsGrandfatheredAllowedFor(early), Is.False);
            Assert.That(GrandfatherSealStore.IsChecked(this._saveDir), Is.False);
        });

        // When DB probe runs and reports missing/empty databases (< 2 pre-1.0.8 seasons), checked=true is recorded with no grant.
        GrandfatherSealStore.RegisterPre108DatabaseProbe(_ => []);
        var loaded = HostSettingsStore.LoadOrMigrate(settingsPath, null, null);
        Assert.Multiple(() =>
        {
            Assert.That(loaded.GrandfatheredMultiSeason, Is.False);
            Assert.That(GrandfatherSealStore.IsChecked(this._saveDir), Is.True);
        });
    }

    /// <summary>Verifies DB probe returning fewer than 2 pre-1.0.8 seasons grants nothing and records checked=true.</summary>
    [Test]
    public void DatabaseProbeWithOneSeasonGrantsNothing()
    {
        var result = GrandfatherSealStore.EvaluateOrRecordFirstStart(this._saveDir, _ => [HnmoSeasonInstance.SeasonSix]);
        Assert.Multiple(() =>
        {
            Assert.That(result, Is.Empty);
            Assert.That(GrandfatherSealStore.IsChecked(this._saveDir), Is.True);
        });
    }

    /// <summary>Verifies first 1.0.8 start with at least 2 genuine pre-1.0.8 realms grants once and persists outside save/.</summary>
    [Test]
    public void FirstStartWithPre108RealmsGrantsOnceAndSurvivesSaveFolderChanges()
    {
        var granted = GrandfatherSealStore.EvaluateOrRecordFirstStart(
            this._saveDir,
            _ => [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine]);
        Assert.That(granted, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine }));
        Assert.That(GrandfatherSealStore.IsChecked(this._saveDir), Is.True);

        // Even if the save directory is cleared and recreated, the external protected record remains intact.
        Directory.Delete(this._saveDir, recursive: true);
        Directory.CreateDirectory(this._saveDir);
        var repeated = GrandfatherSealStore.EvaluateOrRecordFirstStart(this._saveDir, _ => []);
        Assert.That(repeated, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine }));
    }

    /// <summary>Verifies a later boot with newly added realm data sees checked=true and does not grant grandfathering.</summary>
    [Test]
    public void LaterBootWithNewRealmDataNeverReGrants()
    {
        var first = GrandfatherSealStore.EvaluateOrRecordFirstStart(this._saveDir, _ => [HnmoSeasonInstance.SeasonSix]);
        Assert.That(first, Is.Empty);
        Assert.That(GrandfatherSealStore.IsChecked(this._saveDir), Is.True);

        var second = GrandfatherSealStore.EvaluateOrRecordFirstStart(
            this._saveDir,
            _ => [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Classic]);
        Assert.That(second, Is.Empty);
    }

    /// <summary>Verifies a corrupted/unverifiable seal file fails closed and never re-grants.</summary>
    [Test]
    public void CorruptSealFileFailsClosed()
    {
        _ = GrandfatherSealStore.EvaluateOrRecordFirstStart(this._saveDir, _ => [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine]);
        var sealFile = Directory.GetFiles(this._sealDir)[0];
        File.WriteAllBytes(sealFile, [0x01, 0x02, 0x03, 0x04]);

        var afterCorrupt = GrandfatherSealStore.EvaluateOrRecordFirstStart(
            this._saveDir,
            _ => [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine]);
        Assert.That(afterCorrupt, Is.Empty);
    }

    /// <summary>Verifies schema-state migration classification uses the 1.0.7/1.0.8 boundary instead of a fixed date.</summary>
    [Test]
    public void IsPre108MigrationIdClassifies107Vs108SchemaState()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Pre108RealmDatabaseProbe.IsPre108MigrationId(null), Is.False);
            Assert.That(Pre108RealmDatabaseProbe.IsPre108MigrationId(string.Empty), Is.False);
            Assert.That(Pre108RealmDatabaseProbe.IsPre108MigrationId("20261212024336_AddCharacterTimedEffects"), Is.True);
            Assert.That(Pre108RealmDatabaseProbe.IsPre108MigrationId("20261212120000_AddAdminAuditChainGuards"), Is.True);
            Assert.That(Pre108RealmDatabaseProbe.IsPre108MigrationId(Pre108RealmDatabaseProbe.First108MigrationId), Is.False);
            Assert.That(Pre108RealmDatabaseProbe.IsPre108MigrationId(Pre108RealmDatabaseProbe.First108DataMigrationId), Is.False);
            Assert.That(Pre108RealmDatabaseProbe.IsPre108MigrationId("20261228000000_FutureMigration"), Is.False);
        });
    }

    /// <summary>Verifies pre-1.0.8 s6 + s9 + arena databases include arena and admit both s9 and arena after load.</summary>
    [Test]
    public void Pre108S6S9ArenaIncludesArenaAndAdmitsS9AndArena()
    {
        var pre108Dbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "hnmo", "hnmo_s9", "hnmo_arena" };
        var detected = Pre108RealmDatabaseProbe.DetectWithProbe("hnmo", pre108Dbs.Contains);
        Assert.That(detected, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena }));

        var settingsPath = Path.Combine(this._saveDir, HostSettingsStore.FileName);
        File.WriteAllText(settingsPath, """{ "seasonSixEnabled": true, "seasonNineEnabled": true, "arenaEnabled": true }""");
        GrandfatherSealStore.RegisterPre108DatabaseProbe(_ => detected);

        var loaded = HostSettingsStore.LoadOrMigrate(settingsPath, null, null);
        Assert.Multiple(() =>
        {
            Assert.That(loaded.GrandfatheredMultiSeason, Is.True);
            Assert.That(HostSettingsStore.IsGrandfatheredAllowedFor(loaded, HnmoSeasonInstance.SeasonNine), Is.True);
            Assert.That(HostSettingsStore.IsGrandfatheredAllowedFor(loaded, HnmoSeasonInstance.Arena), Is.True);
        });
    }

    /// <summary>Verifies pre-1.0.8 single playable season + arena (i324) probes and grants grandfathering.</summary>
    /// <param name="playableSeason">Canonical playable season key paired with Arena.</param>
    /// <param name="playableDb">Database name of that playable season.</param>
    [TestCase(HnmoSeasonInstance.SeasonSix, "hnmo")]
    [TestCase(HnmoSeasonInstance.SeasonNine, "hnmo_s9")]
    [TestCase(HnmoSeasonInstance.Classic, "hnmo_classic")]
    public void Pre108SinglePlayableSeasonPlusArenaProbesAndGrantsGrandfather(string playableSeason, string playableDb)
    {
        var probed = new System.Collections.Generic.List<string>();
        var pre108Dbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { playableDb, "hnmo_arena" };
        var detected = Pre108RealmDatabaseProbe.DetectWithProbe("hnmo", db =>
        {
            probed.Add(db);
            return pre108Dbs.Contains(db);
        });

        var granted = GrandfatherSealStore.EvaluateOrRecordFirstStart(
            this._saveDir,
            _ => detected);

        Assert.Multiple(() =>
        {
            Assert.That(probed, Does.Contain("hnmo_arena"));
            Assert.That(detected, Is.EquivalentTo(new[] { playableSeason, HnmoSeasonInstance.Arena }));
            Assert.That(granted, Is.EquivalentTo(new[] { playableSeason, HnmoSeasonInstance.Arena }));
            Assert.That(GrandfatherSealStore.IsChecked(this._saveDir), Is.True);
        });
    }

    /// <summary>Verifies pre-1.0.8 arena alone (0 playable seasons) never probes or grants grandfathering.</summary>
    [Test]
    public void Pre108ArenaOnlyWithoutPlayableSeasonGrantsNothing()
    {
        var probed = new System.Collections.Generic.List<string>();
        var pre108Dbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "hnmo_arena" };
        var detected = Pre108RealmDatabaseProbe.DetectWithProbe("hnmo", db =>
        {
            probed.Add(db);
            return pre108Dbs.Contains(db);
        });

        var sealedViaDirectList = GrandfatherSealStore.EvaluateOrRecordFirstStart(
            this._saveDir,
            _ => [HnmoSeasonInstance.Arena]);

        Assert.Multiple(() =>
        {
            Assert.That(probed, Does.Not.Contain("hnmo_arena"));
            Assert.That(detected, Is.Empty);
            Assert.That(sealedViaDirectList, Is.Empty);
        });
    }

    /// <summary>Verifies pre-1.0.8 s6 + s9 without a pre-1.0.8 arena database does not grant arena.</summary>
    [Test]
    public void Pre108S6AndS9WithoutArenaDoesNotGrantArena()
    {
        var probed = new System.Collections.Generic.List<string>();
        var pre108Dbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "hnmo", "hnmo_s9" };
        var detected = Pre108RealmDatabaseProbe.DetectWithProbe("hnmo", db =>
        {
            probed.Add(db);
            return pre108Dbs.Contains(db);
        });

        var settingsPath = Path.Combine(this._saveDir, HostSettingsStore.FileName);
        File.WriteAllText(settingsPath, """{ "seasonSixEnabled": true, "seasonNineEnabled": true, "arenaEnabled": true }""");
        GrandfatherSealStore.RegisterPre108DatabaseProbe(_ => detected);
        var loaded = HostSettingsStore.LoadOrMigrate(settingsPath, null, null);

        Assert.Multiple(() =>
        {
            Assert.That(probed, Does.Contain("hnmo_arena"));
            Assert.That(detected, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine }));
            Assert.That(HostSettingsStore.IsGrandfatheredAllowedFor(loaded, HnmoSeasonInstance.Arena), Is.False);
        });
    }

    /// <summary>Verifies unlinked new hosts are limited to 1 playable season while linked hosts run all seasons.</summary>
    [Test]
    public void UnlinkedHostGetsOneSeasonAndLinkedHostGetsAll()
    {
        var proposed = new HostSettings
        {
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ClassicEnabled = true,
            ArenaEnabled = true,
        };
        var unlinked = SeasonAdmissionService.EvaluateAdmission(
            proposed,
            current: null,
            isStart: false,
            targetSeason: null,
            runningRealms: null,
            linkStatus: new HostHubLinkStatus(false, null, null, [], null, "not-linked"));
        var linked = SeasonAdmissionService.EvaluateAdmission(
            proposed,
            current: null,
            isStart: false,
            targetSeason: null,
            runningRealms: null,
            linkStatus: new HostHubLinkStatus(true, "h***@example.test", "acct-1", ["google"], DateTimeOffset.UtcNow, "ok"));

        Assert.Multiple(() =>
        {
            Assert.That(unlinked.Allowed, Is.False);
            Assert.That(unlinked.MaxAllowed, Is.EqualTo(1));
            Assert.That(linked.Allowed, Is.True);
        });
    }
}
