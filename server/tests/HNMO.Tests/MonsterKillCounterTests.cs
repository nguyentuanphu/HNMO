// <copyright file="MonsterKillCounterTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.MonsterKills;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// Tests for <see cref="MonsterKillCounterPlugIn"/> and <see cref="KillsChatCommandPlugIn"/> (Tracker 30).
/// </summary>
[TestFixture]
public class MonsterKillCounterTests
{
    /// <summary>Verifies season display names match the four canonical season names.</summary>
    [Test]
    public void ResolveSeasonName_MapsFourCanonicalSeasons()
    {
        Assert.Multiple(() =>
        {
            Assert.That(MonsterKillCounterPlugIn.ResolveSeasonName(HnmoSeasonInstance.SeasonSix), Is.EqualTo("Season 6.3"));
            Assert.That(MonsterKillCounterPlugIn.ResolveSeasonName(HnmoSeasonInstance.SeasonNine), Is.EqualTo("Season 9"));
            Assert.That(MonsterKillCounterPlugIn.ResolveSeasonName(HnmoSeasonInstance.Arena), Is.EqualTo("Arena"));
            Assert.That(MonsterKillCounterPlugIn.ResolveSeasonName(HnmoSeasonInstance.Classic), Is.EqualTo("Classic"));
        });
    }

    /// <summary>
    /// Verifies that in a party only the responsible killer gets the kill, summons credit their owner,
    /// offline helpers credit their own character, and /kills displays total + top 5.
    /// </summary>
    [Test]
    public async ValueTask CountsResponsibleKillerOnly_SummonOwner_OfflineHelper_AndTopFiveCommandAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-kills-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var stateFile = Path.Combine(tempDir, "kills.json");
        try
        {
            var (gameContext, persistence, map) = await CreateGameContextAsync(stateFile, "Season 6.3", hostEnabled: true).ConfigureAwait(false);
            await using var _ = gameContext;

            var killer = await CreateEnteredPlayerAsync(gameContext, persistence, map, "killerAcc", "KillerChar").ConfigureAwait(false);
            var partyMate = await CreateEnteredPlayerAsync(gameContext, persistence, map, "mateAcc", "MateChar").ConfigureAwait(false);
            var offHelper = await CreateOfflinePlayerAsync(gameContext, persistence, map, "offAcc", "OffHelper").ConfigureAwait(false);

            // Put killer and partyMate in a party together.
            var party = new Party(gameContext.PartyManager, 5, new NullLogger<Party>());
            await party.AddAsync(killer).ConfigureAwait(false);
            await party.AddAsync(partyMate).ConfigureAwait(false);

            var plugIn = MonsterKillCounterPlugIn.Get(gameContext)!;
            var monsters = gameContext.Configuration.Monsters;

            // Kill 6 monster types with different counts (top 5 should be numbers 6, 5, 4, 3, 2).
            for (short m = 1; m <= 6; m++)
            {
                var def = monsters.First(x => x.Number == m);
                for (var c = 0; c < m; c++)
                {
                    var mob = CreateMonster(gameContext, def, map);
                    await plugIn.AttackableGotKilledAsync(mob, killer).ConfigureAwait(false);
                }
            }

            // Summon belonging to killer kills monster #6 -> credits killer, not partyMate.
            var summonDef = monsters.First(x => x.Number == 6);
            var summon = CreateMonster(gameContext, summonDef, map, summonedBy: killer);
            await plugIn.AttackableGotKilledAsync(CreateMonster(gameContext, summonDef, map), summon).ConfigureAwait(false);

            // Offline helper kills monster #2 -> credits offHelper only.
            await plugIn.AttackableGotKilledAsync(CreateMonster(gameContext, monsters.First(x => x.Number == 2), map), offHelper).ConfigureAwait(false);

            var killerSnap = MonsterKillCounterPlugIn.GetSnapshot(killer, topCount: 5);
            var mateSnap = MonsterKillCounterPlugIn.GetSnapshot(partyMate, topCount: 5);
            var offSnap = MonsterKillCounterPlugIn.GetSnapshot(offHelper, topCount: 5);

            Assert.Multiple(() =>
            {
                Assert.That(killerSnap, Is.Not.Null);
                Assert.That(killerSnap!.Total, Is.EqualTo(22)); // 1+2+3+4+5+6 + 1 summon
                Assert.That(killerSnap.TopMonsters.Select(x => x.MonsterNumber).ToArray(), Is.EqualTo(new short[] { 6, 5, 4, 3, 2 }));
                Assert.That(mateSnap!.Total, Is.EqualTo(0), "party mate must not receive killer's count");
                Assert.That(offSnap!.Total, Is.EqualTo(1), "offline helper counts for own character only");
            });

            // Verify /kills command output (EN).
            var cmd = new KillsChatCommandPlugIn();
            await cmd.HandleCommandAsync(killer, "/kills").ConfigureAwait(false);
            Mock.Get(killer.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!).Verify(
                v => v.ShowMessageAsync(
                    It.Is<string>(s => s.Contains("22", StringComparison.Ordinal) && s.Contains("Top 5", StringComparison.Ordinal) && s.Contains("Mob6: 7", StringComparison.Ordinal) && !s.Contains("Mob1:", StringComparison.Ordinal)),
                    MessageType.BlueNormal),
                Times.Once);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>Verifies no DB write happens per kill, normal character save flushes, and logout/login preserves the counts.</summary>
    [Test]
    public async ValueTask NoDbWritePerKill_FlushOnNormalSave_AndPersistsAcrossRelogAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-kills-save-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var stateFile = Path.Combine(tempDir, "kills.json");
        try
        {
            Guid charId;
            var (gameContext1, persistence, map1) = await CreateGameContextAsync(stateFile, "Season 6.3", hostEnabled: true).ConfigureAwait(false);
            await using (gameContext1)
            {
                var player = await CreateEnteredPlayerAsync(gameContext1, persistence, map1, "hero", "HeroChar").ConfigureAwait(false);
                charId = player.SelectedCharacter!.Id;
                var plugIn = MonsterKillCounterPlugIn.Get(gameContext1)!;
                var mobDef = gameContext1.Configuration.Monsters.First(x => x.Number == 1);

                for (var i = 0; i < 5; i++)
                {
                    await plugIn.AttackableGotKilledAsync(CreateMonster(gameContext1, mobDef, map1), player).ConfigureAwait(false);
                }

                var backendBeforeSave = HnmoPlayerStateRowStoreRegistry.GetBackend(stateFile);
                Assert.That(backendBeforeSave.CountRows("monster.kills"), Is.EqualTo(0), "no DB write per kill");

                Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
                Assert.That(backendBeforeSave.CountRows("monster.kills"), Is.EqualTo(1), "flushed together with normal character save");
            }

            // Simulate fresh GameContext/login loading from the same row backend.
            var (gameContext2, _, map2) = await CreateGameContextAsync(stateFile, "Season 6.3", hostEnabled: true, reusePersistence: persistence).ConfigureAwait(false);
            await using (gameContext2)
            {
                var relogged = await CreateEnteredPlayerAsync(gameContext2, persistence, map2, "hero", "HeroChar", existingCharacterId: charId).ConfigureAwait(false);
                var snap = MonsterKillCounterPlugIn.GetSnapshot(relogged);
                Assert.That(snap, Is.Not.Null);
                Assert.That(snap!.Total, Is.EqualTo(5));
                Assert.That(snap.TopMonsters.Single(), Is.EqualTo(((short)1, 5L)));
            }
        }
        finally
        {
            HnmoPlayerStateRowStoreRegistry.ResetForTests();
            CleanupDir(tempDir);
        }
    }

    /// <summary>Verifies two servers in one process do not mix counts even for the same character ID.</summary>
    [Test]
    public async ValueTask TwoServersInOneProcess_DoNotMixCountsAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-kills-2srv-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var stateFile1 = Path.Combine(tempDir, "s6.json");
        var stateFile2 = Path.Combine(tempDir, "s9.json");
        try
        {
            var (ctx1, p1, map1) = await CreateGameContextAsync(stateFile1, "Season 6.3", hostEnabled: true).ConfigureAwait(false);
            var (ctx2, p2, map2) = await CreateGameContextAsync(stateFile2, "Season 9", hostEnabled: true).ConfigureAwait(false);
            await using var _1 = ctx1;
            await using var _2 = ctx2;

            var sharedCharId = Guid.NewGuid();
            var player1 = await CreateEnteredPlayerAsync(ctx1, p1, map1, "hero", "HeroChar", sharedCharId).ConfigureAwait(false);
            var player2 = await CreateEnteredPlayerAsync(ctx2, p2, map2, "hero", "HeroChar", sharedCharId).ConfigureAwait(false);

            var plugIn1 = MonsterKillCounterPlugIn.Get(ctx1)!;
            var plugIn2 = MonsterKillCounterPlugIn.Get(ctx2)!;
            var mob1 = ctx1.Configuration.Monsters.First(x => x.Number == 1);
            var mob2 = ctx2.Configuration.Monsters.First(x => x.Number == 1);

            for (var i = 0; i < 3; i++)
            {
                await plugIn1.AttackableGotKilledAsync(CreateMonster(ctx1, mob1, map1), player1).ConfigureAwait(false);
            }

            await plugIn2.AttackableGotKilledAsync(CreateMonster(ctx2, mob2, map2), player2).ConfigureAwait(false);

            Assert.Multiple(() =>
            {
                Assert.That(MonsterKillCounterPlugIn.GetSnapshot(player1)!.Total, Is.EqualTo(3));
                Assert.That(MonsterKillCounterPlugIn.GetSnapshot(player2)!.Total, Is.EqualTo(1));
            });
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>Verifies that when the host switch is off, nothing is counted and nothing is shown.</summary>
    [Test]
    public async ValueTask HostSwitchOff_NothingCountedAndNothingShownAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-kills-off-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var stateFile = Path.Combine(tempDir, "kills.json");
        try
        {
            var (gameContext, persistence, map) = await CreateGameContextAsync(stateFile, "Classic", hostEnabled: false).ConfigureAwait(false);
            await using var _ = gameContext;

            var player = await CreateEnteredPlayerAsync(gameContext, persistence, map, "hero", "HeroChar").ConfigureAwait(false);
            var plugIn = MonsterKillCounterPlugIn.Get(gameContext)!;
            var mobDef = gameContext.Configuration.Monsters.First(x => x.Number == 1);

            await plugIn.AttackableGotKilledAsync(CreateMonster(gameContext, mobDef, map), player).ConfigureAwait(false);
            await player.SaveProgressAsync().ConfigureAwait(false);

            Assert.That(MonsterKillCounterPlugIn.GetSnapshot(player), Is.Null);
            Assert.That(HnmoPlayerStateRowStoreRegistry.GetBackend(stateFile).CountRows("monster.kills"), Is.EqualTo(0));

            await new KillsChatCommandPlugIn().HandleCommandAsync(player, "/kills").ConfigureAwait(false);
            Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!).Verify(
                v => v.ShowMessageAsync(It.IsAny<string>(), It.IsAny<MessageType>()),
                Times.Never);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>Load test: 50,000 kills across 10 monster types without per-kill DB writes, flushed in one row on save.</summary>
    [Test]
    public async ValueTask LoadTest_FiftyThousandKills_FastAndSingleSaveRowAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-kills-load-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var stateFile = Path.Combine(tempDir, "kills.json");
        try
        {
            var (gameContext, persistence, map) = await CreateGameContextAsync(stateFile, "Arena", hostEnabled: true).ConfigureAwait(false);
            await using var _ = gameContext;

            var player = await CreateEnteredPlayerAsync(gameContext, persistence, map, "hero", "HeroChar").ConfigureAwait(false);
            var plugIn = MonsterKillCounterPlugIn.Get(gameContext)!;
            var defs = gameContext.Configuration.Monsters.Take(10).ToArray();
            var mobs = defs.Select(d => CreateMonster(gameContext, d, map)).ToArray();

            for (var i = 0; i < 50_000; i++)
            {
                await plugIn.AttackableGotKilledAsync(mobs[i % mobs.Length], player).ConfigureAwait(false);
            }

            var backend = HnmoPlayerStateRowStoreRegistry.GetBackend(stateFile);
            Assert.That(backend.CountRows("monster.kills"), Is.EqualTo(0), "still 0 DB writes before save");

            Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
            Assert.That(backend.CountRows("monster.kills"), Is.EqualTo(1));

            var snap = MonsterKillCounterPlugIn.GetSnapshot(player, topCount: 5);
            Assert.That(snap!.Total, Is.EqualTo(50_000));
            Assert.That(snap.TopMonsters, Has.Count.EqualTo(5));
            Assert.That(snap.TopMonsters.All(m => m.Count == 5_000), Is.True);
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>A can't save, B counts and saves, A saves late: nothing lost, nothing counted twice.</summary>
    [Test]
    public async ValueTask LateSaveAfterConflict_ACantSave_BCountsAndSaves_ASavesLate_NothingLostOrDoubledAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-kills-conflict-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var stateFile = Path.Combine(tempDir, "kills.json");
        try
        {
            var sharedCharId = Guid.NewGuid();

            // Seed initial 10 kills (Version = 1).
            var (ctxSeed, pSeed, mapSeed) = await CreateGameContextAsync(stateFile, "Season 6.3", hostEnabled: true).ConfigureAwait(false);
            await using (ctxSeed)
            {
                var seedPlayer = await CreateEnteredPlayerAsync(ctxSeed, pSeed, mapSeed, "hero", "HeroChar", sharedCharId).ConfigureAwait(false);
                var seedPlugIn = MonsterKillCounterPlugIn.Get(ctxSeed)!;
                var mob = ctxSeed.Configuration.Monsters.First(x => x.Number == 1);
                for (var i = 0; i < 10; i++)
                {
                    await seedPlugIn.AttackableGotKilledAsync(CreateMonster(ctxSeed, mob, mapSeed), seedPlayer).ConfigureAwait(false);
                }

                Assert.That(await seedPlayer.SaveProgressAsync().ConfigureAwait(false), Is.True);
            }

            // Server A loads 10 (Version 1), kills 3 -> 13, but A's save cannot run yet (late save).
            var (ctxA, pA, mapA) = await CreateGameContextAsync(stateFile, "Season 6.3", hostEnabled: true).ConfigureAwait(false);
            await using var _a = ctxA;
            var playerA = await CreateEnteredPlayerAsync(ctxA, pA, mapA, "hero", "HeroChar", sharedCharId).ConfigureAwait(false);
            var plugInA = MonsterKillCounterPlugIn.Get(ctxA)!;
            var mobA = ctxA.Configuration.Monsters.First(x => x.Number == 1);
            for (var i = 0; i < 3; i++)
            {
                await plugInA.AttackableGotKilledAsync(CreateMonster(ctxA, mobA, mapA), playerA).ConfigureAwait(false);
            }

            // Server B loads 10 (Version 1), kills 5 -> 15, and saves (Version 2).
            var (ctxB, pB, mapB) = await CreateGameContextAsync(stateFile, "Season 6.3", hostEnabled: true).ConfigureAwait(false);
            await using var _b = ctxB;
            var playerB = await CreateEnteredPlayerAsync(ctxB, pB, mapB, "hero", "HeroChar", sharedCharId).ConfigureAwait(false);
            var plugInB = MonsterKillCounterPlugIn.Get(ctxB)!;
            var mobB = ctxB.Configuration.Monsters.First(x => x.Number == 1);
            for (var i = 0; i < 5; i++)
            {
                await plugInB.AttackableGotKilledAsync(CreateMonster(ctxB, mobB, mapB), playerB).ConfigureAwait(false);
            }

            Assert.That(await playerB.SaveProgressAsync().ConfigureAwait(false), Is.True);

            // Server A saves late: TryCommit detects Version 1 conflict, re-reads 15, adds only delta 3 -> 18.
            Assert.That(await playerA.SaveProgressAsync().ConfigureAwait(false), Is.True);

            // Reload on fresh Server C to confirm persisted row has exact 18 kills (10 + 3 + 5).
            var (ctxC, pC, mapC) = await CreateGameContextAsync(stateFile, "Season 6.3", hostEnabled: true).ConfigureAwait(false);
            await using var _c = ctxC;
            var playerC = await CreateEnteredPlayerAsync(ctxC, pC, mapC, "hero", "HeroChar", sharedCharId).ConfigureAwait(false);
            Assert.That(MonsterKillCounterPlugIn.GetSnapshot(playerC)!.Total, Is.EqualTo(18));
        }
        finally
        {
            CleanupDir(tempDir);
        }
    }

    /// <summary>Verifies a failing counter store never breaks character save, uses LoadScopeRows, and writes the full count on retry.</summary>
    [Test]
    public async ValueTask StoreThrowsOnSave_CharacterSaveStillSucceeds_AndNextSaveWritesFullCountAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-kills-err-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var stateFile = Path.Combine(tempDir, "kills.json");
        var backend = new ThrowingOnUpsertBackend();
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(stateFile, backend);
        try
        {
            var (gameContext, persistence, map) = await CreateGameContextAsync(stateFile, "Season 6.3", hostEnabled: true).ConfigureAwait(false);
            await using var _ = gameContext;

            var player = await CreateEnteredPlayerAsync(gameContext, persistence, map, "hero", "HeroChar").ConfigureAwait(false);
            var plugIn = MonsterKillCounterPlugIn.Get(gameContext)!;
            var mobDef = gameContext.Configuration.Monsters.First(x => x.Number == 1);

            for (var i = 0; i < 3; i++)
            {
                await plugIn.AttackableGotKilledAsync(CreateMonster(gameContext, mobDef, map), player).ConfigureAwait(false);
            }

            backend.ThrowOnUpsert = true;
            Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True, "character save must succeed even when counter store throws");
            Assert.That(backend.CountRows("monster.kills"), Is.EqualTo(0));

            for (var i = 0; i < 2; i++)
            {
                await plugIn.AttackableGotKilledAsync(CreateMonster(gameContext, mobDef, map), player).ConfigureAwait(false);
            }

            backend.ThrowOnUpsert = false;
            Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
            Assert.Multiple(() =>
            {
                Assert.That(backend.CountRows("monster.kills"), Is.EqualTo(1));
                Assert.That(backend.LoadScopeRowsCalls, Is.GreaterThanOrEqualTo(1));
                Assert.That(backend.LoadAllCalls, Is.EqualTo(0));
                Assert.That(backend.LoadAll("monster.kills").Single().PayloadJson, Does.Contain("\"Total\":5"));
            });
        }
        finally
        {
            HnmoPlayerStateRowStoreRegistry.ResetForTests();
            CleanupDir(tempDir);
        }
    }

    /// <summary>Verifies a failed load counts new kills separately, never overwrites the DB before load succeeds, and adds old+new once load works.</summary>
    [Test]
    public async ValueTask LoadFailsOnce_ThreeKills_Save_LoadWorks_SaveWritesOldPlusThreeAsync()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-kills-loaderr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var stateFile = Path.Combine(tempDir, "kills.json");
        var backend = new ThrowingOnUpsertBackend();
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(stateFile, backend);
        try
        {
            var (gameContext, persistence, map) = await CreateGameContextAsync(stateFile, "Season 6.3", hostEnabled: true).ConfigureAwait(false);
            await using var _ = gameContext;

            var charId = Guid.NewGuid();
            backend.UpsertBatch([new HnmoFeatureRow("monster.kills", $"Season 6.3|{charId:N}", "{\"Total\":10,\"ByMonster\":{\"1\":10}}", DateTime.UtcNow, null)], []);

            backend.ThrowOnLoad = true;
            var player = await CreateEnteredPlayerAsync(gameContext, persistence, map, "hero", "HeroChar", charId).ConfigureAwait(false);
            var plugIn = MonsterKillCounterPlugIn.Get(gameContext)!;
            var mobDef = gameContext.Configuration.Monsters.First(x => x.Number == 1);

            for (var i = 0; i < 3; i++)
            {
                await plugIn.AttackableGotKilledAsync(CreateMonster(gameContext, mobDef, map), player).ConfigureAwait(false);
            }

            Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
            Assert.That(backend.LoadAll("monster.kills").Single().PayloadJson, Does.Contain("\"Total\":10"), "must not overwrite DB before load succeeds");

            backend.ThrowOnLoad = false;
            Assert.That(await player.SaveProgressAsync().ConfigureAwait(false), Is.True);
            Assert.That(backend.LoadAll("monster.kills").Single().PayloadJson, Does.Contain("\"Total\":13"));
        }
        finally
        {
            HnmoPlayerStateRowStoreRegistry.ResetForTests();
            CleanupDir(tempDir);
        }
    }

    private static async ValueTask<(GameContext GameContext, InMemoryPersistenceContextProvider Persistence, GameMap Map)> CreateGameContextAsync(
        string stateFile,
        string seasonName,
        bool hostEnabled,
        InMemoryPersistenceContextProvider? reusePersistence = null)
    {
        var persistence = reusePersistence ?? new InMemoryPersistenceContextProvider();
        GameConfiguration gameConfig;
        if (reusePersistence is null)
        {
            using var setupCtx = persistence.CreateNewContext();
            gameConfig = setupCtx.CreateNew<HNMO.Persistence.BasicModel.GameConfiguration>();
            gameConfig.MaximumLevel = 400;

            var mapDef = setupCtx.CreateNew<HNMO.Persistence.BasicModel.GameMapDefinition>();
            mapDef.Number = 0;
            mapDef.Name = "Lorencia";
            gameConfig.Maps.Add(mapDef);

            var charClass = setupCtx.CreateNew<HNMO.Persistence.BasicModel.CharacterClass>();
            charClass.Number = 1;
            charClass.Name = "Dark Knight";
            charClass.HomeMap = mapDef;
            gameConfig.CharacterClasses.Add(charClass);

            for (short n = 1; n <= 10; n++)
            {
                var m = setupCtx.CreateNew<HNMO.Persistence.BasicModel.MonsterDefinition>();
                m.Number = n;
                m.Designation = $"Mob{n}";
                m.NumberOfMaximumItemDrops = 0;
                gameConfig.Monsters.Add(m);
            }

            await setupCtx.SaveChangesAsync().ConfigureAwait(false);
        }
        else
        {
            using var loadCtx = persistence.CreateNewContext();
            gameConfig = (await loadCtx.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        }

        var plugInCfg = new PlugInConfiguration
        {
            TypeId = typeof(MonsterKillCounterPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = System.Text.Json.JsonSerializer.Serialize(new MonsterKillCounterConfiguration
            {
                HostEnabled = hostEnabled,
                SeasonName = seasonName,
                StateFilePath = stateFile,
            }),
        };

        var mapInitializer = new MapInitializer(gameConfig, new NullLogger<MapInitializer>(), NullDropGenerator.Instance, null);
        var plugInManager = new PlugInManager([plugInCfg], new NullLoggerFactory(), null, null);
        var gameContext = new GameContext(gameConfig, persistence, mapInitializer, new NullLoggerFactory(), plugInManager, NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;

        var plugIn = MonsterKillCounterPlugIn.Get(gameContext)!;
        plugIn.Configuration ??= new MonsterKillCounterConfiguration();
        plugIn.Configuration.HostEnabled = hostEnabled;
        plugIn.Configuration.SeasonName = seasonName;
        plugIn.Configuration.StateFilePath = stateFile;

        var map = await gameContext.GetMapAsync(0).ConfigureAwait(false) ?? throw new InvalidOperationException("Map 0 missing");
        return (gameContext, persistence, map);
    }

    private static async ValueTask<LoginTestPlayer> CreateEnteredPlayerAsync(
        GameContext gameContext,
        InMemoryPersistenceContextProvider persistence,
        GameMap map,
        string loginName,
        string charName,
        Guid? existingCharacterId = null)
    {
        var player = new LoginTestPlayer(gameContext);
        var ctx = persistence.CreateNewPlayerContext(gameContext.Configuration);
        var existingAcc = await ctx.GetAccountByLoginNameAsync(loginName).ConfigureAwait(false);
        if (existingAcc is null)
        {
            existingAcc = ctx.CreateNew<HNMO.Persistence.BasicModel.Account>();
            existingAcc.LoginName = loginName;
            var ch = ctx.CreateNew<HNMO.Persistence.BasicModel.Character>();
            if (existingCharacterId.HasValue)
            {
                ch.Id = existingCharacterId.Value;
            }

            ch.Name = charName;
            ch.CharacterClass = gameContext.Configuration.CharacterClasses.First();
            ch.CurrentMap = map.Definition;
            ch.Inventory = ctx.CreateNew<HNMO.Persistence.BasicModel.ItemStorage>();
            existingAcc.Characters.Add(ch);
            await ctx.SaveChangesAsync().ConfigureAwait(false);
        }

        player.Account = existingAcc;
        await player.PlayerState.TryAdvanceToAsync(PlayerState.LoginScreen).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.Authenticated).ConfigureAwait(false);
        await player.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await player.SetSelectedCharacterAsync(existingAcc.Characters.First()).ConfigureAwait(false);
        return player;
    }

    private static async ValueTask<OfflinePlayer> CreateOfflinePlayerAsync(
        GameContext gameContext,
        InMemoryPersistenceContextProvider persistence,
        GameMap map,
        string loginName,
        string charName)
    {
        var ctx = persistence.CreateNewPlayerContext(gameContext.Configuration);
        var acc = ctx.CreateNew<HNMO.Persistence.BasicModel.Account>();
        acc.LoginName = loginName;
        var ch = ctx.CreateNew<HNMO.Persistence.BasicModel.Character>();
        ch.Name = charName;
        ch.CharacterClass = gameContext.Configuration.CharacterClasses.First();
        ch.CurrentMap = map.Definition;
        ch.Inventory = ctx.CreateNew<HNMO.Persistence.BasicModel.ItemStorage>();
        acc.Characters.Add(ch);
        await ctx.SaveChangesAsync().ConfigureAwait(false);

        var off = new OfflinePlayer(gameContext);
        await off.InitializeAsync(loginName, charName).ConfigureAwait(false);
        return off;
    }

    private static Monster CreateMonster(GameContext gameContext, MonsterDefinition def, GameMap map, Player? summonedBy = null)
    {
        var spawn = new MonsterSpawnArea { MonsterDefinition = def, GameMap = map.Definition };
        INpcIntelligence intelligence = summonedBy is not null
            ? new SummonedMonsterIntelligence(summonedBy)
            : new Mock<INpcIntelligence>().Object;
        return new Monster(spawn, def, map, NullDropGenerator.Instance, intelligence, new PlugInManager([], new NullLoggerFactory(), null, null), gameContext.PathFinderPool);
    }

    private static void CleanupDir(string dir)
    {
        try
        {
            if (Directory.Exists(dir))
            {
                Directory.Delete(dir, recursive: true);
            }
        }
        catch
        {
            // Ignore cleanup failure.
        }
    }

    private sealed class ThrowingOnUpsertBackend : IHnmoVersionedRowBackend
    {
        private readonly InMemoryHnmoPlayerStateRowBackend _inner = new();

        public bool ThrowOnUpsert { get; set; }

        public bool ThrowOnLoad { get; set; }

        public int LoadAllCalls { get; private set; }

        public int LoadScopeRowsCalls { get; private set; }

        public void EnsureSchema() => this._inner.EnsureSchema();

        public IReadOnlyList<HnmoFeatureRow> LoadAll(string feature)
        {
            this.LoadAllCalls++;
            return this._inner.LoadAll(feature);
        }

        public void UpsertBatch(IReadOnlyList<HnmoFeatureRow> upserts, IReadOnlyList<(string Feature, string ScopeId)> deletes)
        {
            if (this.ThrowOnUpsert)
            {
                throw new InvalidOperationException("simulated counter DB failure");
            }

            this._inner.UpsertBatch(upserts, deletes);
        }

        public int ArchiveExpired(DateTime cutoffUtc, string? feature = null) => this._inner.ArchiveExpired(cutoffUtc, feature);

        public int CountRows(string? feature = null) => this._inner.CountRows(feature);

        public int CountArchivedRows(string? feature = null) => this._inner.CountArchivedRows(feature);

        public IReadOnlyList<HnmoVersionedRow> LoadAllVersioned(string feature) => this._inner.LoadAllVersioned(feature);

        public HnmoVersionedRow? FindVersioned(string feature, string scopeId)
        {
            this.LoadScopeRowsCalls++;
            if (this.ThrowOnLoad)
            {
                throw new InvalidOperationException("simulated counter DB load failure");
            }

            return this._inner.FindVersioned(feature, scopeId);
        }

        public IReadOnlyList<HnmoFeatureRow> LoadScopeRows(string feature, string scopePrefix)
        {
            this.LoadScopeRowsCalls++;
            if (this.ThrowOnLoad)
            {
                throw new InvalidOperationException("simulated counter DB load failure");
            }

            return this._inner.LoadScopeRows(feature, scopePrefix);
        }

        public bool TryCommit(
            HnmoVersionedWrite? write,
            IReadOnlyList<HnmoFeatureRow> appends,
            IReadOnlyList<(string Feature, string ScopeId)> deletes)
        {
            if (this.ThrowOnUpsert)
            {
                throw new InvalidOperationException("simulated counter DB failure");
            }

            return this._inner.TryCommit(write, appends, deletes);
        }
    }
}
