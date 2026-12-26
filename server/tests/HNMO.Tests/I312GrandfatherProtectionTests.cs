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
        GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = null;
        GrandfatherSealStore.RegisterPre108DatabaseProbe(null);
    }

    [TearDown]
    public void TearDown()
    {
        HostSettingsStore.HubLinkReader = null;
        GrandfatherSealStore.StoreDirectoryOverrideForTests = null;
        GrandfatherSealStore.MachineEntropyOverrideForTests = null;
        GrandfatherSealStore.Pre108RealmsProbeOverrideForTests = null;
        GrandfatherSealStore.Pre108TriStateProbeOverrideForTests = null;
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
        // On Linux and macOS the secret and the lock files are in the same directory.
        var sealFile = Directory.GetFiles(this._sealDir).Single(file => Path.GetExtension(file) is ".bin" or ".json");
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

    /// <summary>A server without a linked account keeps its old seasons for the notice time, then one of them.</summary>
    /// <param name="daysAgo">When the notice time began; none: not noted yet.</param>
    /// <param name="areKept">Whether all seasons run.</param>
    [TestCase(null, true)]
    [TestCase(13, true)]
    [TestCase(15, false)]
    public void OldSeasonsAreKeptForTheNoticeTime(int? daysAgo, bool areKept)
    {
        var settingsPath = Path.Combine(this._saveDir, HostSettingsStore.FileName);
        File.WriteAllText(settingsPath, """{ "seasonSixEnabled": true, "seasonNineEnabled": true, "arenaEnabled": true }""");
        GrandfatherSealStore.RegisterPre108DatabaseProbe(_ => [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena]);
        var stateFile = Path.Combine(this._saveDir, HubFolderLimits.StateFileName);
        if (daysAgo is { } days)
        {
            var state = new HNMO.GameLogic.DeveloperHubState { HostRulesNoticeStartedUtc = DateTime.UtcNow.AddDays(-days) };
            File.WriteAllText(stateFile, System.Text.Json.JsonSerializer.Serialize(state));
        }

        var loaded = HostSettingsStore.LoadOrMigrate(settingsPath, null, null);
        var plan = SeasonAdmissionService.EvaluateUnattendedBoot(loaded, new HostHubLinkStatus(false, null, null, [], null, "Not linked"));
        string[] expected = areKept
            ? [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena]
            : [HnmoSeasonInstance.SeasonSix];

        Assert.Multiple(() =>
        {
            Assert.That(plan.PermittedSeasons, Is.EquivalentTo(expected));
            Assert.That(HnmoSeasonInstance.SeasonsWithoutHubLink(loaded), Is.EquivalentTo(expected));
            Assert.That(HnmoSeasonInstance.IsPlayableSeason(loaded, HnmoSeasonInstance.SeasonNine, isHubLinked: true), Is.True, "a linked server keeps all");
        });
    }

    /// <summary>A state file which can't be read never takes a season away.</summary>
    [Test]
    public void ADamagedStateFileDoesNotEndTheNoticeTime()
    {
        File.WriteAllText(Path.Combine(this._saveDir, HubFolderLimits.StateFileName), "{ \"HostRulesNoticeStartedUtc\": ");
        Assert.That(HostRulesNotice.IsOver(this._saveDir, DateTime.UtcNow), Is.False);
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

    /// <summary>Verifies pre-1.0.8 arena alone (0 playable seasons) is found but never grants grandfathering.</summary>
    [Test]
    public void Pre108ArenaOnlyWithoutPlayableSeasonGrantsNothing()
    {
        var pre108Dbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "hnmo_arena" };
        var detected = Pre108RealmDatabaseProbe.DetectWithProbe("hnmo", pre108Dbs.Contains);

        var sealedSeasons = GrandfatherSealStore.EvaluateOrRecordFirstStart(this._saveDir, _ => detected);

        Assert.Multiple(() =>
        {
            Assert.That(detected, Is.EquivalentTo(new[] { HnmoSeasonInstance.Arena }));
            Assert.That(sealedSeasons, Is.Empty);
            Assert.That(GrandfatherSealStore.IsChecked(this._saveDir), Is.True);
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

    /// <summary>A season which is on but was empty before 1.0.8 stays off; it never keeps an old one from running.</summary>
    /// <param name="old">The seasons with characters before 1.0.8.</param>
    /// <param name="on">The seasons which are switched on.</param>
    /// <param name="runs">The seasons which run without a Hub link.</param>
    [TestCase("s6,s9", "s6,s9,arena", "s6,s9")]
    [TestCase("s6,s9,arena", "s6,s9,arena,classic", "s6,s9,arena")]
    [TestCase("s9,arena", "s6,s9,arena", "s9,arena")]
    [TestCase("s6,s9", "s9,classic", "s9")]
    [TestCase("s6,s9", "classic,arena", "classic")]
    [TestCase("classic", "s9,classic", "classic")]
    [TestCase("s9", "s6,s9", "s9")]
    [TestCase("s9", "s6,classic", "s6")]
    [TestCase("arena", "s6,arena", "s6")]
    [TestCase("", "s6,s9,arena,classic", "s6")]
    public void EmptySeasonStaysOffAndOldOnesRun(string old, string on, string runs)
    {
        var (launcher, server, _) = this.SeasonsWhichRun(Keys(old), Keys(on), linked: false);
        Assert.Multiple(() =>
        {
            Assert.That(launcher, Is.EquivalentTo(Keys(runs)));
            Assert.That(server, Is.EquivalentTo(Keys(runs)));
        });
    }

    /// <summary>Launcher and server program agree in every combination, and nobody gets a season more.</summary>
    /// <param name="linked">Whether the host has a Hub link.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void LauncherAndServerAgreeInEveryCombination(bool linked)
    {
        string[] all = [HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine, HnmoSeasonInstance.Arena, HnmoSeasonInstance.Classic];
        string[] Pick(int mask) => all.Where((_, i) => (mask & (1 << i)) != 0).ToArray();
        for (var oldMask = 0; oldMask < 16; oldMask++)
        {
            for (var onMask = 1; onMask < 16; onMask++)
            {
                string[] old = Pick(oldMask), on = Pick(onMask);
                if (on is [HnmoSeasonInstance.Arena])
                {
                    continue;
                }

                var (launcher, server, primary) = this.SeasonsWhichRun(old, on, linked);
                var name = $"old {string.Join(',', old)}; on {string.Join(',', on)}";
                Assert.That(server, Is.EquivalentTo(launcher), name);
                Assert.That(launcher, Does.Contain(primary), name);
                Assert.That(primary, Is.Not.EqualTo(HnmoSeasonInstance.Arena), name);
                Assert.That(launcher, linked ? Is.EquivalentTo(on) : Is.Not.Empty.And.SubsetOf(on), name);
                Assert.That(linked || launcher.Length == 1 || launcher.All(old.Contains), Is.True, name);
                Assert.That(linked || on.Length > 1 || launcher.SequenceEqual(on), Is.True, name);
                if (!linked && old.Intersect(on).Any(s => s != HnmoSeasonInstance.Arena))
                {
                    Assert.That(launcher, Is.EquivalentTo(old.Intersect(on)), name);
                }
            }
        }
    }

    /// <summary>
    /// The primary season (admin panel, game port, Hub report and licence pickup) is one that runs, not the empty one
    /// which is on and stays off. With a Hub link every season runs and the order stays Season 6.3, Season 9, Classic.
    /// </summary>
    /// <param name="old">The seasons with characters before 1.0.8.</param>
    /// <param name="on">The seasons which are switched on.</param>
    /// <param name="linked">Whether the host has a Hub link.</param>
    /// <param name="primary">The primary season.</param>
    /// <param name="adminPort">Its admin port.</param>
    /// <param name="gamePort">Its game port.</param>
    [TestCase("s9", "s6,s9", false, "s9", 8096, 44506)]
    [TestCase("s9", "s6,s9", true, "s6", 8095, 44406)]
    [TestCase("classic", "s9,classic", false, "classic", 8098, 44706)]
    [TestCase("classic", "s6,s9,arena,classic", false, "classic", 8098, 44706)]
    [TestCase("s9,arena", "s6,s9,arena", false, "s9", 8096, 44506)]
    [TestCase("arena,classic", "s6,arena,classic", false, "classic", 8098, 44706)]
    [TestCase("s6,s9", "s6,s9,arena", false, "s6", 8095, 44406)]
    [TestCase("", "s6,s9", false, "s6", 8095, 44406)]
    public void PrimarySeasonIsOneWhichRuns(string old, string on, bool linked, string primary, int adminPort, int gamePort)
    {
        _ = this.SeasonsWhichRun(Keys(old), Keys(on), linked, out var settings);
        Assert.Multiple(() =>
        {
            Assert.That(settings.GetPrimarySeason(), Is.EqualTo(primary));
            Assert.That(settings.GetPrimaryAdminPort(), Is.EqualTo(adminPort));
            Assert.That(settings.GetPrimaryConnectServerPort(), Is.EqualTo(gamePort));
            Assert.That(HnmoSeasonInstance.AllSeasons.Select(s => s.Key).Where(s => HnmoSeasonInstance.IsPrimaryHubInstance(s, settings)), Is.EqualTo(new[] { primary }));
        });
    }

    /// <summary>The only old season is Season 9 and its data pack is missing: Season 6.3 runs, for both programs.</summary>
    [Test]
    public void SeasonNineWithoutItsDataKeepsNoOtherSeasonOff()
    {
        const string Variable = "HNMO_S9_DATA_AVAILABLE";
        var before = Environment.GetEnvironmentVariable(Variable);
        try
        {
            Environment.SetEnvironmentVariable(Variable, "0");
            var (_, server, primary) = this.SeasonsWhichRun(["s9"], ["s6", "s9"], linked: false);
            Assert.That(server, Is.EqualTo(new[] { "s6" }));
            Assert.That(primary, Is.EqualTo("s6"));
        }
        finally
        {
            Environment.SetEnvironmentVariable(Variable, before);
        }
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

    private static string[] Keys(string list) => list.Split(',', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Loads the settings as both programs do and asks the launcher's plan and each season's own check.</summary>
    private (string[] Launcher, string[] Server, string Primary) SeasonsWhichRun(string[] old, string[] on, bool linked)
        => this.SeasonsWhichRun(old, on, linked, out _);

    private (string[] Launcher, string[] Server, string Primary) SeasonsWhichRun(string[] old, string[] on, bool linked, out HostSettings loaded)
    {
        var saveDir = Path.Combine(this._tempDir, $"case-{Guid.NewGuid():N}");
        Directory.CreateDirectory(saveDir);
        var path = Path.Combine(saveDir, HostSettingsStore.FileName);
        string Is(string season) => on.Contains(season) ? "true" : "false";
        File.WriteAllText(
            path,
            $$"""{ "seasonSixEnabled": {{Is("s6")}}, "seasonNineEnabled": {{Is("s9")}}, "arenaEnabled": {{Is("arena")}}, "classicEnabled": {{Is("classic")}} }""");
        GrandfatherSealStore.RegisterPre108DatabaseProbe(_ => old);
        _ = HostSettingsStore.LoadOrMigrate(path, null, null);

        // From here on only the record counts, as in the server program and at the second start.
        GrandfatherSealStore.RegisterPre108DatabaseProbe(null);
        HostSettingsStore.HubLinkReader = _ => linked;
        var settings = loaded = HostSettingsStore.TryLoad(path)!;
        var link = new HostHubLinkStatus(linked, null, null, [], null, "test");
        return (
            [.. SeasonAdmissionService.EvaluateUnattendedBoot(settings, link).PermittedSeasons],
            [.. HnmoSeasonInstance.AllSeasons.Select(s => s.Key).Where(s => HnmoSeasonInstance.IsPlayableSeason(settings, s, linked))],
            settings.GetPrimarySeason());
    }

    /// <summary>
    /// Verifies that an error on any database (s6, s9, arena, classic) writes no seal, decides the current
    /// start from what is known, gives the failed realm the restart-to-recheck message, and seals on a good second start.
    /// </summary>
    /// <param name="failingDb">The database name returning <see cref="Pre108DatabaseProbeState.NotKnown"/> on first start.</param>
    /// <param name="failingSeason">The canonical season key corresponding to <paramref name="failingDb"/>.</param>
    [TestCase("hnmo", HnmoSeasonInstance.SeasonSix)]
    [TestCase("hnmo_s9", HnmoSeasonInstance.SeasonNine)]
    [TestCase("hnmo_arena", HnmoSeasonInstance.Arena)]
    [TestCase("hnmo_classic", HnmoSeasonInstance.Classic)]
    public void TriStateProbe_ErrorOnEachDatabase_WritesNoSeal_AndGoodSecondStartSealsAndGrants(
        string failingDb,
        string failingSeason)
    {
        var settingsPath = Path.Combine(this._saveDir, HostSettingsStore.FileName);
        File.WriteAllText(
            settingsPath,
            """{ "seasonSixEnabled": true, "seasonNineEnabled": true, "arenaEnabled": true, "classicEnabled": true }""");

        var pre108Dbs = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "hnmo",
            "hnmo_s9",
            "hnmo_arena",
            "hnmo_classic",
        };

        var failCurrentStart = true;
        GrandfatherSealStore.RegisterPre108TriStateDatabaseProbe(_ =>
            Pre108RealmDatabaseProbe.DetectWithProbeTriState("hnmo", db =>
            {
                if (failCurrentStart && string.Equals(db, failingDb, StringComparison.OrdinalIgnoreCase))
                {
                    return Pre108DatabaseProbeState.NotKnown;
                }

                return pre108Dbs.Contains(db)
                    ? Pre108DatabaseProbeState.OldDataFound
                    : Pre108DatabaseProbeState.NoneFound;
            }));

        // First start: failingDb errors -> NO seal written.
        var firstEval = GrandfatherSealStore.EvaluateOrRecordFirstStartWithStatus(this._saveDir);
        Assert.Multiple(() =>
        {
            Assert.That(firstEval.SealWritten, Is.False);
            Assert.That(GrandfatherSealStore.IsChecked(this._saveDir), Is.False);
            Assert.That(firstEval.UnknownSeasons, Is.EquivalentTo(new[] { failingSeason }));
        });

        var loadedFirst = HostSettingsStore.LoadOrMigrate(settingsPath, null, null);
        var admission = new SeasonAdmissionService(
            this._saveDir,
            linkStatusReader: () => new HostHubLinkStatus(false, null, null, [], null, "not-linked"));

        var bootFirst = admission.EvaluateBoot(loadedFirst);
        var startFailing = admission.EvaluateStart(loadedFirst, failingSeason);

        Assert.Multiple(() =>
        {
            Assert.That(bootFirst.PermittedSeasons, Does.Not.Contain(failingSeason));
            Assert.That(bootFirst.UnknownProbeSeasons, Is.Not.Null.And.Contain(failingSeason));
            Assert.That(startFailing.Allowed, Is.False);
            Assert.That(startFailing.ReasonKey, Is.EqualTo(SeasonAdmissionRules.GrandfatherProbeFailedErrorKey));
            Assert.That(startFailing.ReasonEn, Is.EqualTo(SeasonAdmissionRules.GrandfatherProbeFailedMessageEn));
            Assert.That(startFailing.ReasonVi, Is.EqualTo(SeasonAdmissionRules.GrandfatherProbeFailedMessageVi));
            Assert.That(startFailing.ReasonEn, Does.Not.Contain("Only 1 season"));
        });

        // If s6 and s9 were both known, they stay admitted for this start even while arena/classic failed.
        if (failingSeason is HnmoSeasonInstance.Arena or HnmoSeasonInstance.Classic)
        {
            Assert.That(bootFirst.PermittedSeasons, Is.SupersetOf(new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine }));
        }

        // Second start: all databases succeed -> seal IS written and all 4 seasons are grandfathered.
        failCurrentStart = false;
        var secondEval = GrandfatherSealStore.EvaluateOrRecordFirstStartWithStatus(this._saveDir);
        var loadedSecond = HostSettingsStore.LoadOrMigrate(settingsPath, null, null);
        var bootSecond = admission.EvaluateBoot(loadedSecond);

        Assert.Multiple(() =>
        {
            Assert.That(secondEval.SealWritten, Is.True);
            Assert.That(GrandfatherSealStore.IsChecked(this._saveDir), Is.True);
            Assert.That(secondEval.UnknownSeasons, Is.Empty);
            Assert.That(secondEval.GrantedSeasons, Is.EquivalentTo(new[]
            {
                HnmoSeasonInstance.SeasonSix,
                HnmoSeasonInstance.SeasonNine,
                HnmoSeasonInstance.Arena,
                HnmoSeasonInstance.Classic,
            }));
            Assert.That(bootSecond.Decision.Allowed, Is.True);
            Assert.That(bootSecond.PermittedSeasons, Is.EquivalentTo(new[]
            {
                HnmoSeasonInstance.SeasonSix,
                HnmoSeasonInstance.SeasonNine,
                HnmoSeasonInstance.Arena,
                HnmoSeasonInstance.Classic,
            }));
        });
    }

    /// <summary>
    /// Verifies that a fresh 1.0.8 install with one season (no old data, missing secondary DBs)
    /// writes the seal and gets the normal 1-season limit.
    /// </summary>
    [Test]
    public void TriStateProbe_FreshInstallWithOneSeason_WritesSealAndGetsNormalLimit()
    {
        var settingsPath = Path.Combine(this._saveDir, HostSettingsStore.FileName);
        File.WriteAllText(
            settingsPath,
            """{ "seasonSixEnabled": true, "seasonNineEnabled": true, "arenaEnabled": false, "classicEnabled": false }""");

        GrandfatherSealStore.RegisterPre108TriStateDatabaseProbe(_ =>
            Pre108RealmDatabaseProbe.DetectWithProbeTriState("hnmo", _ => Pre108DatabaseProbeState.NoneFound));

        var eval = GrandfatherSealStore.EvaluateOrRecordFirstStartWithStatus(this._saveDir);
        var loaded = HostSettingsStore.LoadOrMigrate(settingsPath, null, null);
        var admission = new SeasonAdmissionService(
            this._saveDir,
            linkStatusReader: () => new HostHubLinkStatus(false, null, null, [], null, "not-linked"));
        var boot = admission.EvaluateBoot(loaded);

        Assert.Multiple(() =>
        {
            Assert.That(eval.SealWritten, Is.True);
            Assert.That(eval.GrantedSeasons, Is.Empty);
            Assert.That(eval.UnknownSeasons, Is.Empty);
            Assert.That(GrandfatherSealStore.IsChecked(this._saveDir), Is.True);
            Assert.That(boot.Decision.Allowed, Is.False);
            Assert.That(boot.Decision.ReasonKey, Is.EqualTo(SeasonAdmissionRules.HubLinkRequiredErrorKey));
            Assert.That(boot.PermittedSeasons, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonSix }));
        });
    }

    /// <summary>Verifies an invalid connection string reports NotKnown rather than empty NoneFound.</summary>
    [Test]
    public void DetectTriState_InvalidConnectionString_ReportsNotKnown()
    {
        var result = Pre108RealmDatabaseProbe.DetectTriState("not-a-valid-connection-string");
        Assert.Multiple(() =>
        {
            Assert.That(result.HasUnknown, Is.True);
            Assert.That(result.FoundSeasons, Is.Empty);
            Assert.That(result.UnknownSeasons, Is.EquivalentTo(new[]
            {
                HnmoSeasonInstance.SeasonSix,
                HnmoSeasonInstance.SeasonNine,
                HnmoSeasonInstance.Classic,
            }));
        });
    }

    /// <summary>Verifies a 1-season unlinked host still boots its single enabled season even if that season is in UnknownProbeSeasons.</summary>
    [Test]
    public void EvaluateBoot_SingleSeasonUnlinkedHost_AdmitsSingleSeasonEvenWhenInUnknownProbeSeasons()
    {
        var settingsPath = Path.Combine(this._saveDir, HostSettingsStore.FileName);
        File.WriteAllText(
            settingsPath,
            """{ "seasonSixEnabled": true, "seasonNineEnabled": false, "arenaEnabled": false, "classicEnabled": false }""");

        GrandfatherSealStore.RegisterPre108TriStateDatabaseProbe(_ =>
            Pre108RealmDatabaseProbe.DetectWithProbeTriState("hnmo", db =>
                string.Equals(db, "hnmo", StringComparison.OrdinalIgnoreCase)
                    ? Pre108DatabaseProbeState.NotKnown
                    : Pre108DatabaseProbeState.NoneFound));

        var eval = GrandfatherSealStore.EvaluateOrRecordFirstStartWithStatus(this._saveDir);
        var loaded = HostSettingsStore.LoadOrMigrate(settingsPath, null, null);
        var admission = new SeasonAdmissionService(
            this._saveDir,
            linkStatusReader: () => new HostHubLinkStatus(false, null, null, [], null, "not-linked"));
        var boot = admission.EvaluateBoot(loaded);

        Assert.Multiple(() =>
        {
            Assert.That(eval.SealWritten, Is.False);
            Assert.That(eval.UnknownSeasons, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonSix }));
            Assert.That(boot.Decision.Allowed, Is.True);
            Assert.That(boot.PermittedSeasons, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonSix }));
        });
    }

    /// <summary>
    /// Verifies Test B scenario: Boot #1 sees s6=OldDataFound and s9=NotKnown (s6 boots and applies 1.0.8 migrations);
    /// Boot #2 sees s6=NoneFound (migrated) and s9=OldDataFound -> unions pending s6 + s9, seals Checked=true, and admits both.
    /// </summary>
    [Test]
    public void Boot1UnknownS9_S6MigratesDuringBoot1_Boot2UnionsPendingFoundAndSealsBoth()
    {
        var settingsPath = Path.Combine(this._saveDir, HostSettingsStore.FileName);
        File.WriteAllText(
            settingsPath,
            """{ "seasonSixEnabled": true, "seasonNineEnabled": true, "arenaEnabled": false, "classicEnabled": false }""");

        var bootNumber = 1;
        GrandfatherSealStore.RegisterPre108TriStateDatabaseProbe(_ =>
            Pre108RealmDatabaseProbe.DetectWithProbeTriState("hnmo", db =>
            {
                if (bootNumber == 1)
                {
                    if (string.Equals(db, "hnmo", StringComparison.OrdinalIgnoreCase))
                    {
                        return Pre108DatabaseProbeState.OldDataFound;
                    }

                    if (string.Equals(db, "hnmo_s9", StringComparison.OrdinalIgnoreCase))
                    {
                        return Pre108DatabaseProbeState.NotKnown;
                    }

                    return Pre108DatabaseProbeState.NoneFound;
                }

                // Boot #2: s6 already migrated to 1.0.8 during Boot #1 -> NoneFound; s9 is now healthy -> OldDataFound.
                return string.Equals(db, "hnmo_s9", StringComparison.OrdinalIgnoreCase)
                    ? Pre108DatabaseProbeState.OldDataFound
                    : Pre108DatabaseProbeState.NoneFound;
            }));

        // Boot #1: s6 found, s9 unknown -> Checked remains false, pending s6 persisted.
        var eval1 = GrandfatherSealStore.EvaluateOrRecordFirstStartWithStatus(this._saveDir);
        Assert.Multiple(() =>
        {
            Assert.That(eval1.SealWritten, Is.False);
            Assert.That(GrandfatherSealStore.IsChecked(this._saveDir), Is.False);
            Assert.That(eval1.UnknownSeasons, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonNine }));
        });

        // Boot #2: s6 probes NoneFound (migrated), s9 probes OldDataFound -> union {s6, s9}, seal Checked=true!
        bootNumber = 2;
        var eval2 = GrandfatherSealStore.EvaluateOrRecordFirstStartWithStatus(this._saveDir);
        var loaded2 = HostSettingsStore.LoadOrMigrate(settingsPath, null, null);
        var admission = new SeasonAdmissionService(
            this._saveDir,
            linkStatusReader: () => new HostHubLinkStatus(false, null, null, [], null, "not-linked"));
        var boot2 = admission.EvaluateBoot(loaded2);

        Assert.Multiple(() =>
        {
            Assert.That(eval2.SealWritten, Is.True);
            Assert.That(GrandfatherSealStore.IsChecked(this._saveDir), Is.True);
            Assert.That(eval2.UnknownSeasons, Is.Empty);
            Assert.That(eval2.GrantedSeasons, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine }));
            Assert.That(boot2.Decision.Allowed, Is.True);
            Assert.That(boot2.PermittedSeasons, Is.EquivalentTo(new[] { HnmoSeasonInstance.SeasonSix, HnmoSeasonInstance.SeasonNine }));
        });
    }

    /// <summary>
    /// The first 1.0.8 start can't read only the arena database, and the playable realms are migrated by that start.
    /// The next start must still look at the arena: the pending record knows the playable realms.
    /// </summary>
    /// <param name="playableDatabases">The databases of the playable realms with data from before 1.0.8.</param>
    /// <param name="playableSeasons">Their season keys.</param>
    [TestCase("hnmo", HnmoSeasonInstance.SeasonSix)]
    [TestCase("hnmo_s9", HnmoSeasonInstance.SeasonNine)]
    [TestCase("hnmo_classic", HnmoSeasonInstance.Classic)]
    [TestCase("hnmo,hnmo_s9", HnmoSeasonInstance.SeasonSix + "," + HnmoSeasonInstance.SeasonNine)]
    public void ArenaUnreadableOnFirstStart_IsStillGrantedAfterThePlayableRealmsAreMigrated(string playableDatabases, string playableSeasons)
    {
        var databases = playableDatabases.Split(',');
        var firstStart = true;
        Pre108ProbeResult Probe(string saveDirectory) => Pre108RealmDatabaseProbe.DetectWithProbeTriState("hnmo", db =>
        {
            if (string.Equals(db, "hnmo_arena", StringComparison.OrdinalIgnoreCase))
            {
                return firstStart ? Pre108DatabaseProbeState.NotKnown : Pre108DatabaseProbeState.OldDataFound;
            }

            return firstStart && databases.Contains(db, StringComparer.OrdinalIgnoreCase)
                ? Pre108DatabaseProbeState.OldDataFound
                : Pre108DatabaseProbeState.NoneFound;
        });

        var first = GrandfatherSealStore.EvaluateOrRecordFirstStartWithStatus(this._saveDir, pre108TriStateProbe: Probe);
        firstStart = false;
        var second = GrandfatherSealStore.EvaluateOrRecordFirstStartWithStatus(this._saveDir, pre108TriStateProbe: Probe);

        Assert.Multiple(() =>
        {
            Assert.That(first.SealWritten, Is.False);
            Assert.That(first.UnknownSeasons, Is.EquivalentTo(new[] { HnmoSeasonInstance.Arena }));
            Assert.That(second.SealWritten, Is.True);
            Assert.That(second.GrantedSeasons, Is.EquivalentTo(playableSeasons.Split(',').Append(HnmoSeasonInstance.Arena)));
        });
    }
}
