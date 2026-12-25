// <copyright file="HnmoStateStoreTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Diagnostics;
using System.IO;
using System.Text.Json;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.Chat;
using HNMO.GameLogic.PlugIns.Community;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.Guilds;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.GameLogic.PlugIns.TopRaces;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Tests for <see cref="HnmoStateStore"/>: unified storage, migration to <c>old/</c>,
/// concurrent atomic writes, and <c>.bak</c> recovery.
/// </summary>
[TestFixture]
public class HnmoStateStoreTests
{
    private string _saveDir = null!;

    /// <summary>Creates a fresh temporary save folder per test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._saveDir = Path.Combine(Path.GetTempPath(), $"hnmo-state-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._saveDir);
    }

    /// <summary>Cleans up the temporary save folder.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._saveDir))
        {
            Directory.Delete(this._saveDir, true);
        }
    }

    /// <summary>
    /// Verifies that all ten legacy JSON files in <c>save/</c> are migrated into <c>hnmo-state.json</c>
    /// and moved (not deleted) into <c>save/old/</c>.
    /// </summary>
    [Test]
    public void MigratesAllLegacyFilesIntoUnifiedStoreAndMovesToOldFolder()
    {
        var now = new DateTime(2026, 11, 16, 12, 0, 0, DateTimeKind.Utc);
        var opts = new JsonSerializerOptions { WriteIndented = false };

        var safetyData = new AccountSafetyStoreData();
        safetyData.Accounts["alice"] = new SafetyAccountRecord { WrongTries = 2 };
        File.WriteAllText(Path.Combine(this._saveDir, "account-safety.json"), JsonSerializer.Serialize(safetyData, opts));

        var whisperData = new List<OfflineWhisper>
        {
            new("Bob", "Alice", "hello", now),
        };
        File.WriteAllText(Path.Combine(this._saveDir, "offline-whispers.json"), JsonSerializer.Serialize(whisperData, opts));

        var communityData = new CommunityStoreData();
        communityData.PaidDiscordUsers["discord-1"] = "alice";
        File.WriteAllText(Path.Combine(this._saveDir, "community.json"), JsonSerializer.Serialize(communityData, opts));

        var giftData = new GiftCodeStoreData();
        giftData.Uses["WELCOME"] = 3;
        File.WriteAllText(Path.Combine(this._saveDir, "gift-codes.json"), JsonSerializer.Serialize(giftData, opts));

        var guildData = new GuildStoreData();
        guildData.Today["g1"] = 42;
        File.WriteAllText(Path.Combine(this._saveDir, "guilds.json"), JsonSerializer.Serialize(guildData, opts));

        var missionData = new MissionStoreData();
        missionData.Accounts["alice"] = new MissionAccountState { InviteCode = "INV1" };
        File.WriteAllText(Path.Combine(this._saveDir, "missions.json"), JsonSerializer.Serialize(missionData, opts));

        var onboardingData = new OnboardingStoreData { ActivatedAtUtc = now };
        File.WriteAllText(Path.Combine(this._saveDir, "onboarding.json"), JsonSerializer.Serialize(onboardingData, opts));

        var resetData = new ResetStoreData();
        resetData.Characters["c1"] = new ResetCharacterRecord { Resets = 5 };
        File.WriteAllText(Path.Combine(this._saveDir, "resets.json"), JsonSerializer.Serialize(resetData, opts));

        var topRaceData = new TopRaceStoreData();
        topRaceData.Seen["c1"] = new TopRaceSeen { Level = 350 };
        File.WriteAllText(Path.Combine(this._saveDir, "top-races.json"), JsonSerializer.Serialize(topRaceData, opts));

        var bossData = new WorldBossStoreData();
        bossData.Bosses["kundun"] = new WorldBossState { NextSpawnUtc = now };
        File.WriteAllText(Path.Combine(this._saveDir, "world-bosses.json"), JsonSerializer.Serialize(bossData, opts));

        var unifiedPath = Path.Combine(this._saveDir, HnmoStateStore.StateFileName);
        Assert.That(File.Exists(unifiedPath), Is.False);

        var safety = new AccountSafetyStore(Path.Combine(this._saveDir, "account-safety.json"));
        var whispers = new OfflineWhisperStore(Path.Combine(this._saveDir, "offline-whispers.json"));
        var community = new CommunityStore(Path.Combine(this._saveDir, "community.json"));
        var gifts = new GiftCodeStore(Path.Combine(this._saveDir, "gift-codes.json"));
        var guilds = new GuildStore(Path.Combine(this._saveDir, "guilds.json"));
        var missions = new MissionStore(Path.Combine(this._saveDir, "missions.json"));
        var onboarding = new OnboardingStore(Path.Combine(this._saveDir, "onboarding.json"), now);
        var resets = new ResetStore(Path.Combine(this._saveDir, "resets.json"));
        var topRaces = new TopRaceStore(Path.Combine(this._saveDir, "top-races.json"));
        var bosses = new WorldBossStore(Path.Combine(this._saveDir, "world-bosses.json"));

        Assert.That(safety.Data.Accounts["alice"].WrongTries, Is.EqualTo(2));
        Assert.That(whispers.Count("Alice", now.AddMinutes(1)), Is.EqualTo(1));
        Assert.That(community.Data.PaidDiscordUsers["discord-1"], Is.EqualTo("alice"));
        Assert.That(gifts.Data.Uses["WELCOME"], Is.EqualTo(3));
        Assert.That(guilds.Data.Today["g1"], Is.EqualTo(42));
        Assert.That(missions.Data.Accounts["alice"].InviteCode, Is.EqualTo("INV1"));
        Assert.That(onboarding.Data.ActivatedAtUtc, Is.EqualTo(now));
        Assert.That(resets.Data.Characters["c1"].Resets, Is.EqualTo(5));
        Assert.That(topRaces.Data.Seen["c1"].Level, Is.EqualTo(350));
        Assert.That(bosses.Data.Bosses["kundun"].NextSpawnUtc, Is.EqualTo(now));

        Assert.That(File.Exists(unifiedPath), Is.True);
        Assert.That(File.Exists(unifiedPath + ".bak"), Is.True);

        var oldDir = Path.Combine(this._saveDir, HnmoStateStore.OldDirectoryName);
        string[] legacyNames =
        [
            "account-safety.json",
            "offline-whispers.json",
            "community.json",
            "gift-codes.json",
            "guilds.json",
            "missions.json",
            "onboarding.json",
            "resets.json",
            "top-races.json",
            "world-bosses.json",
        ];

        foreach (var name in legacyNames)
        {
            Assert.That(File.Exists(Path.Combine(this._saveDir, name)), Is.False, $"Legacy file {name} should be moved out of save/.");
            Assert.That(File.Exists(Path.Combine(oldDir, name)), Is.True, $"Legacy file {name} should be preserved in save/old/.");
        }
    }

    /// <summary>
    /// Verifies atomic writes under concurrent saves across multiple sections.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ConcurrentSavesAcrossSectionsStayAtomicAndValid()
    {
        var statePath = Path.Combine(this._saveDir, HnmoStateStore.StateFileName);
        var store = new HnmoStateStore(statePath);
        var opts = new JsonSerializerOptions { WriteIndented = false };

        var tasks = Enumerable.Range(0, 12).Select(worker => Task.Run(() =>
        {
            for (var i = 0; i < 20; i++)
            {
                store.WriteSection($"section-{worker}", new SampleSection { Counter = i, Worker = worker }, opts);
            }
        }));

        await Task.WhenAll(tasks).ConfigureAwait(false);

        Assert.That(File.Exists(statePath), Is.True);
        Assert.That(File.Exists(statePath + ".bak"), Is.True);

        var reloaded = new HnmoStateStore(statePath);
        for (var worker = 0; worker < 12; worker++)
        {
            var section = reloaded.ReadSection<SampleSection>($"section-{worker}", opts);
            Assert.That(section, Is.Not.Null);
            Assert.That(section!.Worker, Is.EqualTo(worker));
            Assert.That(section.Counter, Is.EqualTo(19));
        }
    }

    /// <summary>
    /// Verifies that a half-written or corrupted primary file recovers from <c>.bak</c>.
    /// </summary>
    [Test]
    public void HalfWrittenPrimaryRecoversFromBackup()
    {
        var statePath = Path.Combine(this._saveDir, HnmoStateStore.StateFileName);
        var opts = new JsonSerializerOptions { WriteIndented = false };

        var store = new HnmoStateStore(statePath);
        store.WriteSection("guilds", new SampleSection { Worker = 7, Counter = 99 }, opts);
        store.WriteSection("missions", new SampleSection { Worker = 8, Counter = 100 }, opts);

        // Simulate a crash mid-write that left truncated JSON in the primary file while .bak holds the previous state.
        File.WriteAllText(statePath, "{\"version\":1,\"sections\":{\"guilds\":{\"Worker\":7");

        var recovered = new HnmoStateStore(statePath);
        var guilds = recovered.ReadSection<SampleSection>("guilds", opts);
        Assert.That(guilds, Is.Not.Null);
        Assert.That(guilds!.Worker, Is.EqualTo(7));
        Assert.That(guilds.Counter, Is.EqualTo(99));
        Assert.That(File.Exists(statePath + ".broken"), Is.True);
    }

    /// <summary>
    /// Verifies that two independent <see cref="HnmoStateStore"/> instances over the same file
    /// do not clobber each other's sections when writing without re-opening.
    /// </summary>
    [Test]
    public void IndependentStoresDoNotClobberEachOtherSections()
    {
        var statePath = Path.Combine(this._saveDir, HnmoStateStore.StateFileName);
        var opts = new JsonSerializerOptions { WriteIndented = false };

        var seed = new HnmoStateStore(statePath);
        seed.WriteSection("seed", new SampleSection { Worker = 0, Counter = 1 }, opts);

        var storeA = new HnmoStateStore(statePath);
        var storeB = new HnmoStateStore(statePath);

        storeA.WriteSection("sectionX", new SampleSection { Worker = 1, Counter = 10 }, opts);
        storeB.WriteSection("sectionY", new SampleSection { Worker = 2, Counter = 20 }, opts);

        Assert.That(storeB.HasSection("sectionX"), Is.True);
        Assert.That(storeB.ReadSection<SampleSection>("sectionX", opts)?.Counter, Is.EqualTo(10));
        Assert.That(storeA.HasSection("sectionY"), Is.True);
        Assert.That(storeA.ReadSection<SampleSection>("sectionY", opts)?.Counter, Is.EqualTo(20));

        var reloaded = new HnmoStateStore(statePath);
        Assert.That(reloaded.ReadSection<SampleSection>("seed", opts)?.Counter, Is.EqualTo(1));
        Assert.That(reloaded.ReadSection<SampleSection>("sectionX", opts)?.Counter, Is.EqualTo(10));
        Assert.That(reloaded.ReadSection<SampleSection>("sectionY", opts)?.Counter, Is.EqualTo(20));
    }

    /// <summary>
    /// Verifies that when one store removes a section and another independent store writes a different section,
    /// the removed section stays removed.
    /// </summary>
    [Test]
    public void IndependentStoreRemovalIsRespectedBySiblingStore()
    {
        var statePath = Path.Combine(this._saveDir, HnmoStateStore.StateFileName);
        var opts = new JsonSerializerOptions { WriteIndented = false };

        var seed = new HnmoStateStore(statePath);
        seed.WriteSection("sectionY", new SampleSection { Worker = 1, Counter = 1 }, opts);
        seed.WriteSection("sectionZ", new SampleSection { Worker = 2, Counter = 2 }, opts);

        var storeA = new HnmoStateStore(statePath);
        var storeB = new HnmoStateStore(statePath);

        storeA.RemoveSection("sectionZ");
        storeB.WriteSection("sectionY", new SampleSection { Worker = 2, Counter = 42 }, opts);

        Assert.That(storeB.HasSection("sectionZ"), Is.False);
        Assert.That(storeA.ReadSection<SampleSection>("sectionY", opts)?.Counter, Is.EqualTo(42));

        var reloaded = new HnmoStateStore(statePath);
        Assert.That(reloaded.HasSection("sectionZ"), Is.False);
        Assert.That(reloaded.ReadSection<SampleSection>("sectionY", opts)?.Counter, Is.EqualTo(42));
    }

    /// <summary>
    /// Verifies that a store can remove a section that was added by another independent store after construction.
    /// </summary>
    [Test]
    public void IndependentStoreCanRemoveSectionAddedBySiblingStore()
    {
        var statePath = Path.Combine(this._saveDir, HnmoStateStore.StateFileName);
        var opts = new JsonSerializerOptions { WriteIndented = false };

        var storeA = new HnmoStateStore(statePath);
        var storeB = new HnmoStateStore(statePath);

        storeB.WriteSection("sectionZ", new SampleSection { Worker = 3, Counter = 99 }, opts);
        storeA.RemoveSection("sectionZ");

        Assert.That(storeB.HasSection("sectionZ"), Is.False);
        var reloaded = new HnmoStateStore(statePath);
        Assert.That(reloaded.HasSection("sectionZ"), Is.False);
    }

    /// <summary>
    /// Verifies concurrent writes across multiple independent <see cref="HnmoStateStore"/> instances over the same file.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task ConcurrentMultiStoreStressTestPreservesAllSections()
    {
        var statePath = Path.Combine(this._saveDir, HnmoStateStore.StateFileName);
        var opts = new JsonSerializerOptions { WriteIndented = false };

        const int storeCount = 6;
        const int iterations = 25;
        var stores = Enumerable.Range(0, storeCount)
            .Select(_ => new HnmoStateStore(statePath))
            .ToArray();

        var tasks = Enumerable.Range(0, storeCount).Select(worker => Task.Run(() =>
        {
            for (var i = 0; i < iterations; i++)
            {
                stores[worker].WriteSection($"worker-{worker}", new SampleSection { Worker = worker, Counter = i }, opts);
            }
        }));

        await Task.WhenAll(tasks).ConfigureAwait(false);

        Assert.That(File.Exists(statePath), Is.True);
        Assert.That(File.Exists(statePath + ".bak"), Is.True);

        var reloaded = new HnmoStateStore(statePath);
        for (var worker = 0; worker < storeCount; worker++)
        {
            var section = reloaded.ReadSection<SampleSection>($"worker-{worker}", opts);
            Assert.That(section, Is.Not.Null, $"Section worker-{worker} should not be clobbered.");
            Assert.That(section!.Worker, Is.EqualTo(worker));
            Assert.That(section.Counter, Is.EqualTo(iterations - 1));
        }
    }

    /// <summary>
    /// Helper test invoked as a child OS process by <see cref="TwoRealProcessesWritingConcurrentlyPreserveAllSections"/>.
    /// No-ops when <c>HNMO_STATE_WORKER_PATH</c> is not set.
    /// </summary>
    [Test]
    public void CrossProcessWorker()
    {
        var statePath = Environment.GetEnvironmentVariable("HNMO_STATE_WORKER_PATH");
        var sectionKey = Environment.GetEnvironmentVariable("HNMO_STATE_WORKER_SECTION");
        if (string.IsNullOrWhiteSpace(statePath) || string.IsNullOrWhiteSpace(sectionKey))
        {
            return;
        }

        var workerId = int.Parse(Environment.GetEnvironmentVariable("HNMO_STATE_WORKER_ID") ?? "1", System.Globalization.CultureInfo.InvariantCulture);
        var iterations = int.Parse(Environment.GetEnvironmentVariable("HNMO_STATE_WORKER_ITERATIONS") ?? "15", System.Globalization.CultureInfo.InvariantCulture);
        var opts = new JsonSerializerOptions { WriteIndented = false };
        var store = new HnmoStateStore(statePath);
        for (var i = 0; i < iterations; i++)
        {
            store.WriteSection(sectionKey, new SampleSection { Worker = workerId, Counter = i }, opts);
        }
    }

    /// <summary>
    /// Verifies that two separate OS processes writing concurrently to the same <c>hnmo-state.json</c>
    /// preserve all sections without clobbering each other.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task TwoRealProcessesWritingConcurrentlyPreserveAllSections()
    {
        var statePath = Path.Combine(this._saveDir, HnmoStateStore.StateFileName);
        var opts = new JsonSerializerOptions { WriteIndented = false };
        var seed = new HnmoStateStore(statePath);
        seed.WriteSection("seed", new SampleSection { Worker = 0, Counter = 1 }, opts);

        var assemblyPath = typeof(HnmoStateStoreTests).Assembly.Location;
        const int iterations = 15;

        Process StartWorker(string section, int workerId)
        {
            var psi = new ProcessStartInfo("dotnet", $"test \"{assemblyPath}\" --filter \"FullyQualifiedName~HnmoStateStoreTests.CrossProcessWorker\"")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
            };
            psi.Environment["HNMO_STATE_WORKER_PATH"] = statePath;
            psi.Environment["HNMO_STATE_WORKER_SECTION"] = section;
            psi.Environment["HNMO_STATE_WORKER_ID"] = workerId.ToString(System.Globalization.CultureInfo.InvariantCulture);
            psi.Environment["HNMO_STATE_WORKER_ITERATIONS"] = iterations.ToString(System.Globalization.CultureInfo.InvariantCulture);
            return Process.Start(psi)!;
        }

        using var procA = StartWorker("procA", 1);
        using var procB = StartWorker("procB", 2);

        await Task.WhenAll(procA.WaitForExitAsync(), procB.WaitForExitAsync()).ConfigureAwait(false);

        Assert.That(procA.ExitCode, Is.EqualTo(0), await procA.StandardError.ReadToEndAsync().ConfigureAwait(false));
        Assert.That(procB.ExitCode, Is.EqualTo(0), await procB.StandardError.ReadToEndAsync().ConfigureAwait(false));

        var reloaded = new HnmoStateStore(statePath);
        Assert.That(reloaded.ReadSection<SampleSection>("seed", opts)?.Counter, Is.EqualTo(1));
        Assert.That(reloaded.ReadSection<SampleSection>("procA", opts)?.Counter, Is.EqualTo(iterations - 1));
        Assert.That(reloaded.ReadSection<SampleSection>("procB", opts)?.Counter, Is.EqualTo(iterations - 1));
    }

    /// <summary>
    /// Verifies that when <c>hnmo-state.json</c> on disk is damaged during a save:
    /// (a) with a valid <c>.bak</c>, <c>.bak</c> is not overwritten with corrupt JSON and the damaged file is preserved as <c>.broken</c>;
    /// (b) without a valid <c>.bak</c>, the running program writes its own memory, which nothing has emptied, and the damaged file is preserved.
    /// </summary>
    [Test]
    public void DamagedPrimaryOnDiskDuringSaveDoesNotOverwriteBackupOrClobber()
    {
        var statePath = Path.Combine(this._saveDir, HnmoStateStore.StateFileName);
        var opts = new JsonSerializerOptions { WriteIndented = false };

        var store = new HnmoStateStore(statePath);
        store.WriteSection("sectionA", new SampleSection { Worker = 1, Counter = 10 }, opts);
        store.WriteSection("sectionB", new SampleSection { Worker = 2, Counter = 20 }, opts);

        const string corruptJson = "{\"version\":1,\"sections\":{\"broken\":";
        File.WriteAllText(statePath, corruptJson);

        // (a) Valid .bak exists: merge from .bak, preserve corrupt primary as .broken, do not clobber .bak with corrupt JSON.
        store.WriteSection("sectionC", new SampleSection { Worker = 3, Counter = 30 }, opts);
        Assert.That(File.Exists(statePath + ".broken"), Is.True);
        Assert.That(File.ReadAllText(statePath + ".broken"), Is.EqualTo(corruptJson));

        var reloaded = new HnmoStateStore(statePath);
        Assert.That(reloaded.ReadSection<SampleSection>("sectionA", opts)?.Counter, Is.EqualTo(10));
        Assert.That(reloaded.ReadSection<SampleSection>("sectionC", opts)?.Counter, Is.EqualTo(30));

        // (b) No valid .bak exists: the running program still knows every section, so none is lost.
        File.Delete(statePath + ".bak");
        File.Delete(statePath + ".broken");
        File.WriteAllText(statePath, corruptJson);

        store.WriteSection("sectionD", new SampleSection { Worker = 4, Counter = 40 }, opts);
        Assert.That(File.ReadAllText(statePath + ".broken"), Is.EqualTo(corruptJson));
        Assert.That(HnmoStateStore.TryReadSections(statePath)?.Keys, Is.EquivalentTo(new[] { "sectionA", "sectionB", "sectionC", "sectionD" }));
    }

    /// <summary>
    /// Verifies that when another program holds <see cref="SharedStateFile.Lock"/> past the timeout,
    /// <see cref="HnmoStateStore.WriteSection{T}"/> throws without touching disk or leaving unpersisted state in memory.
    /// </summary>
    [Test]
    public void WriteSectionFailsCleanlyWhenLockIsHeldByAnotherProgram()
    {
        var statePath = Path.Combine(this._saveDir, HnmoStateStore.StateFileName);
        var opts = new JsonSerializerOptions { WriteIndented = false };

        var store = new HnmoStateStore(statePath);
        store.WriteSection("sectionA", new SampleSection { Worker = 1, Counter = 10 }, opts);

        using (var externalLock = SharedStateFile.Lock(statePath))
        {
            Assert.That(externalLock, Is.Not.Null);
            Assert.That(
                () => store.WriteSection("sectionB", new SampleSection { Worker = 2, Counter = 20 }, opts),
                Throws.InstanceOf<IOException>(),
                "The callers and the start of the server handle an IOException, not a TimeoutException.");
        }

        Assert.That(store.HasSection("sectionB"), Is.False);
        var reloaded = new HnmoStateStore(statePath);
        Assert.That(reloaded.HasSection("sectionA"), Is.True);
        Assert.That(reloaded.HasSection("sectionB"), Is.False);
    }

    /// <summary>
    /// Verifies that shared host sections (<c>hostFeaturePauses</c> and <c>phoneReach</c>) written from
    /// S9/Classic/Arena via <see cref="HnmoStateStore.OpenShared"/> and S6.3's own section writes
    /// over the same <c>hnmo-state.json</c> preserve all sections.
    /// </summary>
    [Test]
    public void SharedHostPauseAndPhoneReachSectionsSurviveConcurrentS6Writes()
    {
        var statePath = Path.Combine(this._saveDir, HnmoStateStore.StateFileName);
        var opts = new JsonSerializerOptions { WriteIndented = false };

        var s6Store = new HnmoStateStore(statePath);
        var sharedStore = HnmoStateStore.OpenShared(statePath)!;

        // S9/Classic/Arena save hostFeaturePauses and phoneReach while S6.3 writes its own section.
        var gate = new HubFeatureGate();
        gate.SetHostPausedFeatures(["trade"], statePath, "s9");
        gate.SetHostPausedFeatures(["market"], statePath, "classic");
        sharedStore.WriteSection("phoneReach", new SampleSection { Worker = 9, Counter = 77 }, opts);
        s6Store.WriteSection("guilds", new SampleSection { Worker = 6, Counter = 88 }, opts);

        Assert.That(sharedStore.ReadSection<SampleSection>("guilds", opts)?.Counter, Is.EqualTo(88));
        Assert.That(s6Store.ReadSection<SampleSection>("phoneReach", opts)?.Counter, Is.EqualTo(77));
        Assert.That(s6Store.HasSection("hostFeaturePauses"), Is.True);

        var reloaded = new HnmoStateStore(statePath);
        Assert.That(reloaded.HasSection("hostFeaturePauses"), Is.True);
        Assert.That(reloaded.ReadSection<SampleSection>("phoneReach", opts)?.Counter, Is.EqualTo(77));
        Assert.That(reloaded.ReadSection<SampleSection>("guilds", opts)?.Counter, Is.EqualTo(88));
    }

    private sealed class SampleSection
    {
        public int Worker { get; set; }

        public int Counter { get; set; }
    }
}
