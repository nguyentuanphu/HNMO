// <copyright file="PlayerRankingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Globalization;
using System.IO;
using System.Text.Json;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.DataModel.Statistics;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.PlayerRanking;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.PlugIns;
using Moq;

/// <summary>
/// Unit and integration tests for <see cref="PlayerRankingEngine"/>, <see cref="PlayerRankingPlugIn"/>, and <see cref="RankingChatCommandPlugIn"/>.
/// </summary>
[TestFixture]
public class PlayerRankingTests
{
    /// <summary>Verifies bulk stat allocation validation rules (valid, insufficient points, negatives, Command class gate, invalid JSON).</summary>
    [Test]
    public void EngineValidatesBulkAddStatsPlans()
    {
        var ok = PlayerRankingEngine.PlanBulkAddStats("""{"str":120,"agi":80,"vit":0,"ene":50,"cmd":0}""", 300, allowsCommand: false);
        Assert.That(ok.Valid, Is.True);
        Assert.That(ok.Strength, Is.EqualTo(120));
        Assert.That(ok.Agility, Is.EqualTo(80));
        Assert.That(ok.Energy, Is.EqualTo(50));
        Assert.That(ok.TotalPoints, Is.EqualTo(250));

        var noCmd = PlayerRankingEngine.PlanBulkAddStats("""{"cmd":10}""", 100, allowsCommand: false);
        Assert.That(noCmd.Valid, Is.False);
        Assert.That(noCmd.ErrorCode, Is.EqualTo("no_command"));

        var withCmd = PlayerRankingEngine.PlanBulkAddStats("""{"cmd":10,"ene":15}""", 100, allowsCommand: true);
        Assert.That(withCmd.Valid, Is.True);
        Assert.That(withCmd.Command, Is.EqualTo(10));
        Assert.That(withCmd.TotalPoints, Is.EqualTo(25));

        var over = PlayerRankingEngine.PlanBulkAddStats("""{"str":60,"agi":60}""", 100, allowsCommand: false);
        Assert.That(over.Valid, Is.False);
        Assert.That(over.ErrorCode, Is.EqualTo("insufficient_points"));

        var negative = PlayerRankingEngine.PlanBulkAddStats("""{"str":-5,"agi":10}""", 100, allowsCommand: false);
        Assert.That(negative.Valid, Is.False);
        Assert.That(negative.ErrorCode, Is.EqualTo("negative"));

        Assert.That(PlayerRankingEngine.PlanBulkAddStats("{bad", 100, false).ErrorCode, Is.EqualTo("invalid_json"));
    }

    /// <summary>Verifies online player ranking sorts by resets, master level, and level while excluding template players.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async ValueTask EngineRanksOnlinePlayersCleanlyAsync()
    {
        var ctx = GameContextTestHelper.CreateGameContext([]);
        var p1 = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        p1.SelectedCharacter!.Name = "Beta";
        p1.Attributes![Stats.Level] = 350;
        p1.Attributes[Stats.Resets] = 3;

        var p2 = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        p2.SelectedCharacter!.Name = "Alpha";
        p2.Attributes![Stats.Level] = 200;
        p2.Attributes[Stats.Resets] = 5;

        var template = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        template.SelectedCharacter!.Name = "HiddenBot";
        template.Attributes![Stats.Resets] = 99;
        template.Account!.IsTemplate = true;

        var rows = PlayerRankingEngine.BuildOnlineRanking([p1, p2, template], 10);
        Assert.That(rows.Count, Is.EqualTo(2));
        Assert.That(rows[0].Name, Is.EqualTo("Alpha"));
        Assert.That(rows[0].Resets, Is.EqualTo(5));
        Assert.That(rows[1].Name, Is.EqualTo("Beta"));
    }

    /// <summary>Verifies <see cref="PlayerRankingPlugIn"/> distributes multiple stats, notifies player, and rejects over-budget requests.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async ValueTask BulkAddStatsAppliesMultiStatAllocationsAndRefusesInsufficientAsync()
    {
        var pluginCfg = new PlugInConfiguration
        {
            TypeId = typeof(PlayerRankingPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(new PlayerRankingConfiguration()),
        };
        var ctx = GameContextTestHelper.CreateGameContext([pluginCfg]);
        var player = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        player.Culture = CultureInfo.GetCultureInfo("vi-VN");
        player.SelectedCharacter!.LevelUpPoints = 500;

        var strBefore = (int)player.Attributes![Stats.BaseStrength];
        var agiBefore = (int)player.Attributes[Stats.BaseAgility];
        var eneBefore = (int)player.Attributes[Stats.BaseEnergy];

        var plugIn = PlayerRankingPlugIn.Get(ctx)!;
        Assert.That(plugIn, Is.Not.Null);

        await plugIn.HandleBulkAddStatsAsync(player, """{"str":200,"agi":150,"vit":0,"ene":50,"cmd":0}""").ConfigureAwait(false);

        Assert.That((int)player.Attributes[Stats.BaseStrength], Is.EqualTo(strBefore + 200));
        Assert.That((int)player.Attributes[Stats.BaseAgility], Is.EqualTo(agiBefore + 150));
        Assert.That((int)player.Attributes[Stats.BaseEnergy], Is.EqualTo(eneBefore + 50));
        Assert.That(player.SelectedCharacter.LevelUpPoints, Is.EqualTo(100));

        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Verify(v => v.ShowMessageAsync(It.Is<string>(m => m.Contains("Còn lại: 100")), MessageType.BlueNormal), Times.Once);

        // Over remaining points (100) must refuse cleanly without modifying attributes.
        await plugIn.HandleBulkAddStatsAsync(player, """{"str":120}""").ConfigureAwait(false);
        Assert.That((int)player.Attributes[Stats.BaseStrength], Is.EqualTo(strBefore + 200));
        Assert.That(player.SelectedCharacter.LevelUpPoints, Is.EqualTo(100));
    }

    /// <summary>Verifies <c>/rank</c> and <see cref="PlayerRankingPlugIn.SendStateAsync"/> deliver valid ranking state payloads.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async ValueTask RankingCommandAndViewPushValidSnapshotAsync()
    {
        var pluginCfg = new PlugInConfiguration
        {
            TypeId = typeof(PlayerRankingPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(new PlayerRankingConfiguration { TopCount = 10, FileName = string.Empty }),
        };
        var ctx = GameContextTestHelper.CreateGameContext([pluginCfg]);
        var player = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        await ctx.AddPlayerAsync(player).ConfigureAwait(false);
        player.SelectedCharacter!.Name = "RankHero";
        player.SelectedCharacter.LevelUpPoints = 42;

        var rankingView = Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoRankingViewPlugIn>()!);
        string? capturedJson = null;
        rankingView
            .Setup(v => v.ShowRankingStateAsync(It.IsAny<string>(), It.IsAny<bool>()))
            .Callback<string, bool>((json, _) => capturedJson = json)
            .Returns(ValueTask.CompletedTask);

        await new RankingChatCommandPlugIn().HandleCommandAsync(player, "/rank").ConfigureAwait(false);

        Assert.That(capturedJson, Is.Not.Null);
        using var doc = JsonDocument.Parse(capturedJson!);
        Assert.That(doc.RootElement.GetProperty("enableRankings").GetBoolean(), Is.True);
        Assert.That(doc.RootElement.GetProperty("enableBulkAddStats").GetBoolean(), Is.True);
        Assert.That(doc.RootElement.GetProperty("myRank").GetProperty("name").GetString(), Is.EqualTo("RankHero"));
        Assert.That(doc.RootElement.GetProperty("myRank").GetProperty("levelUpPoints").GetInt32(), Is.EqualTo(42));
        Assert.That(doc.RootElement.GetProperty("online").GetArrayLength(), Is.EqualTo(1));
    }

    /// <summary>The desktop game's ranking window reads this answer: characters, players online, guilds and events.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async ValueTask TheDesktopGameReadsTheRankingsAsync()
    {
        var ctx = GameContextTestHelper.CreateGameContext();
        var plugIn = new PlayerRankingPlugIn { Configuration = new PlayerRankingConfiguration { TopCount = 10, FileName = string.Empty } };
        Guid botMasterId;
        using (var context = ctx.PersistenceContextProvider.CreateNewPlayerContext(ctx.Configuration))
        {
            var knight = context.CreateNew<CharacterClass>();
            knight.Name = "Blade Knight";
            ctx.Configuration.CharacterClasses.Add(knight);
            var castle = context.CreateNew<MiniGameDefinition>();
            castle.Type = MiniGameType.BloodCastle;
            castle.SaveRankingStatistics = true;
            ctx.Configuration.MiniGameDefinitions.Add(castle);
            var square = context.CreateNew<MiniGameDefinition>();
            square.Type = MiniGameType.DevilSquare;
            square.SaveRankingStatistics = true;
            ctx.Configuration.MiniGameDefinitions.Add(square);

            foreach (var (name, level, masterLevel, resets, score) in new[] { ("RankHero", 400, 50, 2, 12500), ("Second", 350, 0, 1, 900) })
            {
                var account = context.CreateNew<Account>();
                account.LoginName = name.ToLowerInvariant();
                var character = context.CreateNew<Character>();
                character.Name = name;
                character.CharacterClass = knight;
                character.Attributes.Add(new Persistence.BasicModel.StatAttribute(Stats.Level, level));
                character.Attributes.Add(new Persistence.BasicModel.StatAttribute(Stats.MasterLevel, masterLevel));
                character.Attributes.Add(new Persistence.BasicModel.StatAttribute(Stats.Resets, resets));
                account.Characters.Add(character);
                var entry = context.CreateNew<MiniGameRankingEntry>();
                entry.Character = character;
                entry.MiniGame = castle;
                entry.Score = score;
                entry.Timestamp = DateTime.UtcNow;
            }

            // A guild which a bot founded, with the best score: it must not be listed.
            var botAccount = context.CreateNew<Account>();
            botAccount.LoginName = "bot1";
            botAccount.IsBot = true;
            var botCharacter = context.CreateNew<Character>();
            botCharacter.Name = "BotMaster";
            botAccount.Characters.Add(botCharacter);
            botMasterId = botCharacter.Id;
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var guilds = ctx.PersistenceContextProvider.CreateNewGuildContext())
        {
            var rival = guilds.CreateNew<HNMO.DataModel.Entities.Guild>();
            rival.Name = "Rivals";
            rival.Score = 5;
            var guild = guilds.CreateNew<HNMO.DataModel.Entities.Guild>();
            guild.Name = "Heroes";
            guild.Score = 1200;
            guild.Hostility = rival;
            var botGuild = guilds.CreateNew<HNMO.DataModel.Entities.Guild>();
            botGuild.Name = "BotGuild";
            botGuild.Score = 9999;
            var botMaster = guilds.CreateNew<HNMO.DataModel.Entities.GuildMember>();
            botMaster.Id = botMasterId;
            botMaster.GuildId = botGuild.Id;
            botMaster.Status = HNMO.Interfaces.GuildPosition.GuildMaster;
            botGuild.Members.Add(botMaster);
            await guilds.SaveChangesAsync().ConfigureAwait(false);
        }

        var player = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        await ctx.AddPlayerAsync(player).ConfigureAwait(false);
        player.SelectedCharacter!.Name = "RankHero";
        var stats = plugIn.GetStatsStore();
        var statsAt = new DateTime(2026, 12, 25, 1, 0, 0, DateTimeKind.Utc);
        stats.RecordDefeatedPlayer("RankHero", statsAt, 4);
        stats.RecordDefeatedPlayer("Second", statsAt.AddMinutes(1), 2);
        stats.RecordPlayMinutes(["RankHero"], 185, statsAt);
        stats.RecordPlayMinutes(["Second"], 60, statsAt.AddMinutes(1));

        string? answer = null;
        Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoRankingViewPlugIn>()!)
            .Setup(v => v.ShowRankingStateAsync(It.IsAny<string>(), It.IsAny<bool>()))
            .Callback<string, bool>((json, _) => answer = json)
            .Returns(ValueTask.CompletedTask);

        await plugIn.SendStateAsync(player).ConfigureAwait(false);

        Assert.That(answer, Is.Not.Null);
        var state = System.Text.Json.Nodes.JsonNode.Parse(answer!)!;
        Assert.That(state["characters"]!.AsArray(), Has.Count.EqualTo(2));
        Assert.That(state["byClass"]!.AsArray(), Has.Count.EqualTo(1));
        Assert.That(state["defeated"]!.AsArray(), Has.Count.EqualTo(2));
        Assert.That(state["playTime"]!.AsArray(), Has.Count.EqualTo(2));
        Assert.That(state["guilds"]!.AsArray(), Has.Count.EqualTo(2));
        Assert.That(state["events"]!.AsArray(), Has.Count.EqualTo(2));
        Assert.That(DateTimeOffset.TryParse(state["updatedAtUtc"]!.GetValue<string>(), CultureInfo.InvariantCulture, out _), Is.True);
        state["updatedAtUtc"] = "2026-12-25T01:02:03.0000000+00:00";
        DesktopAnswerFiles.Check("rankings", state.ToJsonString());
    }

    /// <summary>Verifies <see cref="PlayerRankingPlugIn"/> tracks lifetime PK kills excluding same-account, duel, mini-game, and bot kills.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async ValueTask PlugInTracksDefeatedPlayersAndExcludesDuelsEventsAndSameAccountAsync()
    {
        var ctx = GameContextTestHelper.CreateGameContext();
        using (var context = ctx.PersistenceContextProvider.CreateNewPlayerContext(ctx.Configuration))
        {
            var dk = context.CreateNew<CharacterClass>();
            dk.Name = "Dark Knight";
            ctx.Configuration.CharacterClasses.Add(dk);
            var a1 = context.CreateNew<Account>();
            a1.LoginName = "killer_acc";
            var c1 = context.CreateNew<Character>();
            c1.Name = "KillerHero";
            c1.CharacterClass = dk;
            a1.Characters.Add(c1);
            var a2 = context.CreateNew<Account>();
            a2.LoginName = "victim_acc";
            var c2 = context.CreateNew<Character>();
            c2.Name = "VictimHero";
            c2.CharacterClass = dk;
            a2.Characters.Add(c2);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var plugIn = new PlayerRankingPlugIn { Configuration = new PlayerRankingConfiguration { CacheSeconds = 0, FileName = string.Empty } };
        var killer = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        killer.Account!.LoginName = "killer_acc";
        killer.SelectedCharacter!.Name = "KillerHero";

        var victim = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        victim.Account!.LoginName = "victim_acc";
        victim.SelectedCharacter!.Name = "VictimHero";

        // Genuine cross-account open-world kill counts.
        await plugIn.AttackableGotKilledAsync(victim, killer).ConfigureAwait(false);

        // Same-account kill does not count.
        var alt = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        alt.Account!.LoginName = "killer_acc";
        alt.SelectedCharacter!.Name = "AltHero";
        await plugIn.AttackableGotKilledAsync(alt, killer).ConfigureAwait(false);

        // Duel and mini-game kills do not count.
        var duelVictim = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        duelVictim.Account!.LoginName = "duel_acc";
        duelVictim.SelectedCharacter!.Name = "DuelVictim";
        await using var duelRoom = new DuelRoom(new DuelArea { Index = 1 }, killer, duelVictim);
        duelVictim.DuelRoom = duelRoom;
        await plugIn.AttackableGotKilledAsync(duelVictim, killer).ConfigureAwait(false);

        var eventVictim = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        eventVictim.Account!.LoginName = "event_acc";
        eventVictim.SelectedCharacter!.Name = "EventVictim";
        var miniGameInitializer = new Mock<IMapInitializer>();
        miniGameInitializer.Setup(m => m.CreateGameMap(It.IsAny<GameMapDefinition>()))
            .Returns<GameMapDefinition>(map => new GameMap(map, TimeSpan.FromMinutes(1), 16));
        var miniGameDef = new Persistence.BasicModel.MiniGameDefinition
        {
            Type = MiniGameType.ChaosCastle,
            Entrance = new Persistence.BasicModel.ExitGate { Map = eventVictim.CurrentMap?.Definition ?? new Persistence.BasicModel.GameMapDefinition() },
            EnterDuration = TimeSpan.FromMinutes(5),
        };
        await using var miniGame = new MiniGameContext(new MiniGameMapKey(0, 0, string.Empty), miniGameDef, ctx, miniGameInitializer.Object);
        eventVictim.CurrentMiniGame = miniGame;
        await plugIn.AttackableGotKilledAsync(eventVictim, killer).ConfigureAwait(false);

        // Bot victim does not count.
        var botVictim = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        botVictim.Account!.IsBot = true;
        botVictim.SelectedCharacter!.Name = "BotVictim";
        await plugIn.AttackableGotKilledAsync(botVictim, killer).ConfigureAwait(false);

        string? json = null;
        Mock.Get(killer.ViewPlugIns.GetPlugIn<IHnmoRankingViewPlugIn>()!)
            .Setup(v => v.ShowRankingStateAsync(It.IsAny<string>(), It.IsAny<bool>()))
            .Callback<string, bool>((payload, _) => json = payload)
            .Returns(ValueTask.CompletedTask);

        await plugIn.SendStateAsync(killer).ConfigureAwait(false);
        using var doc = JsonDocument.Parse(json!);
        var defeated = doc.RootElement.GetProperty("defeated");
        Assert.That(defeated.GetArrayLength(), Is.EqualTo(1));
        Assert.That(defeated[0].GetProperty("name").GetString(), Is.EqualTo("KillerHero"));
        Assert.That(defeated[0].GetProperty("defeatedPlayers").GetInt32(), Is.EqualTo(1));
        Assert.That(doc.RootElement.GetProperty("myRank").GetProperty("defeatedPlayers").GetInt32(), Is.EqualTo(1));
    }

    /// <summary>Verifies play-time tracking counts active online players only and formats Classic by-class boards cleanly.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async ValueTask PlugInAccumulatesPlayTimeAndRespectsClassicClassesAsync()
    {
        var ctx = GameContextTestHelper.CreateGameContext();
        using (var context = ctx.PersistenceContextProvider.CreateNewPlayerContext(ctx.Configuration))
        {
            var dw = context.CreateNew<CharacterClass>();
            dw.Number = 0;
            dw.Name = "Dark Wizard";
            dw.IsActive = true;
            var dk = context.CreateNew<CharacterClass>();
            dk.Number = 4;
            dk.Name = "Dark Knight";
            dk.IsActive = true;
            var dl = context.CreateNew<CharacterClass>();
            dl.Number = 16;
            dl.Name = "Dark Lord";
            dl.IsActive = false;
            ctx.Configuration.CharacterClasses.Add(dw);
            ctx.Configuration.CharacterClasses.Add(dk);
            ctx.Configuration.CharacterClasses.Add(dl);

            var acc = context.CreateNew<Account>();
            acc.LoginName = "active_acc";
            var ch = context.CreateNew<Character>();
            ch.Name = "TimeHero";
            ch.CharacterClass = dk;
            acc.Characters.Add(ch);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        var plugIn = new PlayerRankingPlugIn { Configuration = new PlayerRankingConfiguration { CacheSeconds = 0, FileName = string.Empty } };
        var active = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        active.Account!.LoginName = "active_acc";
        active.SelectedCharacter!.Name = "TimeHero";
        await active.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await active.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await ctx.AddPlayerAsync(active).ConfigureAwait(false);

        var bot = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        bot.Account!.IsBot = true;
        bot.SelectedCharacter!.Name = "BotRunner";
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
        await bot.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        await ctx.AddPlayerAsync(bot).ConfigureAwait(false);

        var at = new DateTime(2026, 12, 25, 2, 0, 0, DateTimeKind.Utc);
        await plugIn.RecordPlayTimeTickAsync(ctx, at, 15).ConfigureAwait(false);

        var prevClassic = ClassicRules.ActiveOverride;
        ClassicRules.ActiveOverride = true;
        try
        {
            string? json = null;
            Mock.Get(active.ViewPlugIns.GetPlugIn<IHnmoRankingViewPlugIn>()!)
                .Setup(v => v.ShowRankingStateAsync(It.IsAny<string>(), It.IsAny<bool>()))
                .Callback<string, bool>((payload, _) => json = payload)
                .Returns(ValueTask.CompletedTask);

            await plugIn.SendStateAsync(active).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json!);
            var byClass = doc.RootElement.GetProperty("byClass").EnumerateArray().Select(e => e.GetProperty("className").GetString()).ToList();
            Assert.That(byClass, Is.EqualTo(new[] { "Dark Wizard", "Dark Knight" }));

            var playTime = doc.RootElement.GetProperty("playTime");
            Assert.That(playTime.GetArrayLength(), Is.EqualTo(1));
            Assert.That(playTime[0].GetProperty("name").GetString(), Is.EqualTo("TimeHero"));
            Assert.That(playTime[0].GetProperty("playMinutes").GetInt64(), Is.EqualTo(15));
            Assert.That(doc.RootElement.GetProperty("myRank").GetProperty("playMinutes").GetInt64(), Is.EqualTo(15));
        }
        finally
        {
            ClassicRules.ActiveOverride = prevClassic;
        }
    }

    /// <summary>Deleting a single character forgets its ranking stats so a new character of the same name starts at zero.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async ValueTask DeletingSingleCharacterClearsDefeatedAndPlayTimeSoNewCharacterStartsAtZeroAsync()
    {
        var stateFile = Path.Combine(Path.GetTempPath(), $"hnmo-ranking-delete-test-{Guid.NewGuid():N}.json");
        try
        {
            var pluginCfg = new PlugInConfiguration
            {
                TypeId = typeof(PlayerRankingPlugIn).GUID,
                IsActive = true,
                CustomConfiguration = JsonSerializer.Serialize(new PlayerRankingConfiguration
                {
                    CacheSeconds = 60,
                    FileName = stateFile,
                }),
            };
            var ctx = GameContextTestHelper.CreateGameContext([pluginCfg]);
            var plugIn = PlayerRankingPlugIn.Get(ctx)!;
            Assert.That(plugIn, Is.Not.Null);

            CharacterClass knight;
            using (var setupCtx = ctx.PersistenceContextProvider.CreateNewPlayerContext(ctx.Configuration))
            {
                knight = setupCtx.CreateNew<CharacterClass>();
                knight.Number = 4;
                knight.Name = "Dark Knight";
                knight.IsActive = true;
                ctx.Configuration.CharacterClasses.Add(knight);
                await setupCtx.SaveChangesAsync().ConfigureAwait(false);
            }

            var ownerPlayer = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
            var account = ownerPlayer.PersistenceContext.CreateNew<Account>();
            account.LoginName = "delete_test_acc";
            account.SecurityCode = "1234";

            var doomed = ownerPlayer.PersistenceContext.CreateNew<Character>();
            doomed.Name = "ReusedHero";
            doomed.CharacterClass = knight;
            var sibling = ownerPlayer.PersistenceContext.CreateNew<Character>();
            sibling.Name = "SiblingHero";
            sibling.CharacterClass = knight;
            account.Characters.Add(doomed);
            account.Characters.Add(sibling);
            await ownerPlayer.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);

            var store = plugIn.GetStatsStore();
            var at = new DateTime(2026, 12, 26, 4, 0, 0, DateTimeKind.Utc);
            store.RecordDefeatedPlayer("ReusedHero", at, 7);
            store.RecordPlayMinutes(["ReusedHero", "SiblingHero"], 95, at);
            store.RecordDefeatedPlayer("SiblingHero", at, 3);

            // Warm leaderboard cache before deleting ReusedHero.
            ownerPlayer.SelectedCharacter!.Name = "ReusedHero";
            await plugIn.SendStateAsync(ownerPlayer).ConfigureAwait(false);

            ownerPlayer.Account = account;
            await ownerPlayer.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
            await new DeleteCharacterAction().DeleteCharacterAsync(ownerPlayer, "ReusedHero", "1234").ConfigureAwait(false);
            await ownerPlayer.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);

            Assert.That(account.Characters.Any(c => c.Name == "ReusedHero"), Is.False);
            Assert.That(store.GetCharacter("ReusedHero"), Is.Null, "in-memory store must forget deleted character");
            Assert.That(new PlayerRankingStatsStore(stateFile).GetCharacter("ReusedHero"), Is.Null, "persisted store must forget deleted character");
            Assert.That(store.GetCharacter("SiblingHero")?.DefeatedPlayers, Is.EqualTo(3), "sibling stats remain untouched");

            // Re-create a brand-new character with the exact same name.
            var recreated = ownerPlayer.PersistenceContext.CreateNew<Character>();
            recreated.Name = "ReusedHero";
            recreated.CharacterClass = knight;
            account.Characters.Add(recreated);
            await ownerPlayer.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);

            var recreatedPlayer = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
            recreatedPlayer.SelectedCharacter!.Name = "ReusedHero";
            await ctx.AddPlayerAsync(recreatedPlayer).ConfigureAwait(false);

            string? json = null;
            Mock.Get(recreatedPlayer.ViewPlugIns.GetPlugIn<IHnmoRankingViewPlugIn>()!)
                .Setup(v => v.ShowRankingStateAsync(It.IsAny<string>(), It.IsAny<bool>()))
                .Callback<string, bool>((payload, _) => json = payload)
                .Returns(ValueTask.CompletedTask);

            await plugIn.SendStateAsync(recreatedPlayer).ConfigureAwait(false);
            Assert.That(json, Is.Not.Null);
            using var doc = JsonDocument.Parse(json!);
            var myRank = doc.RootElement.GetProperty("myRank");
            Assert.That(myRank.GetProperty("defeatedPlayers").GetInt32(), Is.Zero);
            Assert.That(myRank.GetProperty("playMinutes").GetInt64(), Is.Zero);
            Assert.That(
                doc.RootElement.GetProperty("defeated").EnumerateArray().Select(e => e.GetProperty("name").GetString()),
                Does.Not.Contain("ReusedHero").And.Contain("SiblingHero"));
            Assert.That(
                doc.RootElement.GetProperty("playTime").EnumerateArray().Select(e => e.GetProperty("name").GetString()),
                Does.Not.Contain("ReusedHero").And.Contain("SiblingHero"));

            // Also verify deletion while PlayerRankingPlugIn is inactive clears stored stats for a later re-enable.
            store.RecordDefeatedPlayer("SiblingHero", at.AddMinutes(5), 1);
            var inactiveCfg = new PlugInConfiguration
            {
                TypeId = typeof(PlayerRankingPlugIn).GUID,
                IsActive = false,
                CustomConfiguration = JsonSerializer.Serialize(new PlayerRankingConfiguration { FileName = stateFile }),
            };
            var inactiveCtx = GameContextTestHelper.CreateGameContext([inactiveCfg]);
            var inactiveOwner = await PlayerTestHelper.CreatePlayerAsync(inactiveCtx).ConfigureAwait(false);
            var inactiveAcc = inactiveOwner.PersistenceContext.CreateNew<Account>();
            inactiveAcc.LoginName = "delete_inactive_acc";
            inactiveAcc.SecurityCode = "1234";
            var siblingInInactive = inactiveOwner.PersistenceContext.CreateNew<Character>();
            siblingInInactive.Name = "SiblingHero";
            inactiveAcc.Characters.Add(siblingInInactive);
            await inactiveOwner.PersistenceContext.SaveChangesAsync().ConfigureAwait(false);
            inactiveOwner.Account = inactiveAcc;
            await inactiveOwner.PlayerState.TryAdvanceToAsync(PlayerState.CharacterSelection).ConfigureAwait(false);
            await new DeleteCharacterAction().DeleteCharacterAsync(inactiveOwner, "SiblingHero", "1234").ConfigureAwait(false);
            Assert.That(new PlayerRankingStatsStore(stateFile).GetCharacter("SiblingHero"), Is.Null);
        }
        finally
        {
            foreach (var f in new[] { stateFile, stateFile + ".bak" })
            {
                if (File.Exists(f))
                {
                    File.Delete(f);
                }
            }
        }
    }
}
