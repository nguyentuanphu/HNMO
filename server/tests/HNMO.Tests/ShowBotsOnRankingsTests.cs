// <copyright file="ShowBotsOnRankingsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.DataModel.Statistics;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.Engagement;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlugIns.PlayerRanking;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Security.Core;
using Microsoft.EntityFrameworkCore;
using Moq;

/// <summary>
/// Unit tests for N86 Part 1 (<see cref="BotConfiguration.ShowBotsOnRankings"/>).
/// </summary>
[TestFixture]
public sealed class ShowBotsOnRankingsTests
{
    /// <summary>
    /// Verifies <see cref="BotConfiguration.ShowBotsOnRankings"/> defaults to <c>false</c>
    /// and <see cref="BotFairnessRules.ShouldShowBotsOnRankings"/> reflects the live configuration.
    /// </summary>
    [Test]
    public void ConfigDefaultsToFalseAndHelperReadsLiveValue()
    {
        var defaults = new BotConfiguration();
        Assert.That(defaults.ShowBotsOnRankings, Is.False);
        Assert.That(BotFairnessRules.ShouldShowBotsOnRankings(null), Is.False);

        var botPlugInCfg = new PlugInConfiguration
        {
            TypeId = typeof(BotFeaturePlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(new BotConfiguration { ShowBotsOnRankings = false }),
        };
        var ctx = GameContextTestHelper.CreateGameContext([botPlugInCfg]);
        var botPlugIn = ctx.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>();
        Assert.That(botPlugIn, Is.Not.Null);
        Assert.That(BotFairnessRules.ShouldShowBotsOnRankings(ctx), Is.False);

        botPlugIn!.Configuration!.ShowBotsOnRankings = true;
        Assert.That(BotFairnessRules.ShouldShowBotsOnRankings(ctx), Is.True);
    }

    /// <summary>
    /// Verifies the EF character ranking SQL filters bots when <c>includeBots</c> is <c>false</c>
    /// and omits the bot filter (while still excluding templates) when <c>includeBots</c> is <c>true</c>.
    /// </summary>
    [Test]
    public void EntityFrameworkRankingQueriesToggleBotFilter()
    {
        using var context = new AccountContext();
        var accounts = context.Set<Persistence.EntityFramework.Model.Account>();

        var sqlExcluded = PlayerContext.CreateCharacterRankingQuery(accounts, Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id, 10, includeBots: false).ToQueryString();
        var sqlIncluded = PlayerContext.CreateCharacterRankingQuery(accounts, Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id, 10, includeBots: true).ToQueryString();

        Assert.That(sqlExcluded, Does.Contain("IsBot"));
        Assert.That(sqlExcluded, Does.Contain("IsTemplate"));
        Assert.That(sqlIncluded, Does.Not.Contain("IsBot"));
        Assert.That(sqlIncluded, Does.Contain("IsTemplate"));

        Guid[] classIds = [Guid.NewGuid()];
        var classExcluded = PlayerContext.CreateCharacterRankingByClassQuery(accounts, classIds, Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id, 10, includeBots: false).ToQueryString();
        var classIncluded = PlayerContext.CreateCharacterRankingByClassQuery(accounts, classIds, Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id, 10, includeBots: true).ToQueryString();

        Assert.That(classExcluded, Does.Contain("IsBot"));
        Assert.That(classIncluded, Does.Not.Contain("IsBot"));
        Assert.That(classIncluded, Does.Contain("IsTemplate"));
    }

    /// <summary>
    /// Verifies character and class boards include bots with identical sorting only when <c>includeBots</c> is <c>true</c>,
    /// while templates and game masters are always excluded and <see cref="IPlayerContext.GetCharacterSummariesByNamesAsync"/>
    /// always excludes bots.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task CharacterAndClassBoardsToggleBotsWhileSummariesExcludeThemAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        Guid dkId;
        Guid bkId;
        using (var context = provider.CreateNewPlayerContext(new GameConfiguration()))
        {
            var dk = context.CreateNew<CharacterClass>();
            dk.Name = "Dark Knight";
            var bk = context.CreateNew<CharacterClass>();
            bk.Name = "Blade Knight";
            dkId = dk.GetId();
            bkId = bk.GetId();

            AddAccount(context, dk, isBot: false, isTemplate: false, ("RealLow", 300, 0, 1, CharacterStatus.Normal));
            AddAccount(context, bk, isBot: false, isTemplate: false, ("RealTop", 400, 50, 3, CharacterStatus.Normal), ("GmHero", 400, 200, 20, CharacterStatus.GameMaster));
            AddAccount(context, bk, isBot: true, isTemplate: false, ("BotTop", 400, 100, 5, CharacterStatus.Normal));
            AddAccount(context, bk, isBot: false, isTemplate: true, ("TplHero", 400, 200, 15, CharacterStatus.Normal));
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        using var query = provider.CreateNewPlayerContext(new GameConfiguration());

        var overallOff = await query.GetCharacterRankingAsync(Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id, 10, includeBots: false).ConfigureAwait(false);
        Assert.That(overallOff.Select(r => r.Name), Is.EqualTo(new[] { "RealTop", "RealLow" }));

        var overallOn = await query.GetCharacterRankingAsync(Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id, 10, includeBots: true).ConfigureAwait(false);
        Assert.That(overallOn.Select(r => r.Name), Is.EqualTo(new[] { "BotTop", "RealTop", "RealLow" }));

        var classOff = await query.GetCharacterRankingsByClassAsync([dkId, bkId], Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id, 10, includeBots: false).ConfigureAwait(false);
        Assert.That(classOff.Select(r => r.Name), Is.EqualTo(new[] { "RealTop", "RealLow" }));

        var classOn = await query.GetCharacterRankingsByClassAsync([dkId, bkId], Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id, 10, includeBots: true).ConfigureAwait(false);
        Assert.That(classOn.Select(r => r.Name), Is.EqualTo(new[] { "BotTop", "RealTop", "RealLow" }));

        // PK/playtime summaries lookup must always exclude bots.
        var summaries = await query.GetCharacterSummariesByNamesAsync(["BotTop", "RealTop"], Stats.Level.Id, Stats.MasterLevel.Id, Stats.Resets.Id).ConfigureAwait(false);
        Assert.That(summaries.ContainsKey("RealTop"), Is.True);
        Assert.That(summaries.ContainsKey("BotTop"), Is.False);

        // ReadRankingOwnersAsync must always exclude bots; ReadCharacterRankingOwnersAsync includes them only when requested.
        var nonBotOwners = await query.ReadRankingOwnersAsync(["BotTop", "RealTop", "TplHero"]).ConfigureAwait(false);
        Assert.That(nonBotOwners.Select(o => o.Character), Is.EqualTo(new[] { "RealTop" }));

        var boardOwners = await query.ReadCharacterRankingOwnersAsync(["BotTop", "RealTop", "TplHero"], includeBots: true).ConfigureAwait(false);
        Assert.That(boardOwners.Select(o => o.Character), Is.EquivalentTo(new[] { "BotTop", "RealTop" }));
    }

    /// <summary>
    /// Verifies <see cref="PlayerRankingEngine.BuildOnlineRanking"/> includes bots only when <c>excludeBots</c> is <c>false</c>
    /// and emits zero bot markers in the serialized JSON.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async ValueTask OnlineRankingTogglesBotsWithNoBotMarkerInJsonAsync()
    {
        var ctx = GameContextTestHelper.CreateGameContext([]);
        var real = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        real.SelectedCharacter!.Name = "RealOne";
        real.Attributes![Stats.Level] = 300;
        real.Attributes[Stats.Resets] = 2;

        var bot = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        bot.SelectedCharacter!.Name = "SilentPeer";
        bot.Attributes![Stats.Level] = 400;
        bot.Attributes[Stats.Resets] = 5;
        bot.Account!.IsBot = true;

        var excluded = PlayerRankingEngine.BuildOnlineRanking([real, bot], 10, excludeBots: true);
        Assert.That(excluded.Select(r => r.Name), Is.EqualTo(new[] { "RealOne" }));

        var included = PlayerRankingEngine.BuildOnlineRanking([real, bot], 10, excludeBots: false);
        Assert.That(included.Select(r => r.Name), Is.EqualTo(new[] { "SilentPeer", "RealOne" }));

        var json = PlayerRankingEngine.SerializeAscii(included);
        Assert.That(json, Does.Not.Contain("isBot").IgnoreCase);
        Assert.That(json, Does.Not.Contain("bot").IgnoreCase);
    }

    /// <summary>
    /// Verifies <see cref="PlayerRankingPlugIn.SendStateAsync"/> applies <see cref="BotConfiguration.ShowBotsOnRankings"/>
    /// live without restart: bots appear on <c>characters</c>, <c>byClass</c>, and <c>online</c> when enabled,
    /// stay out of <c>defeated</c>, <c>playTime</c>, <c>guilds</c>, and <c>events</c>, and no public JSON field marks bots.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async ValueTask RankingPlugInAppliesSwitchLiveAndKeepsOtherBoardsBotFreeAsync()
    {
        var botCfg = new BotConfiguration { ShowBotsOnRankings = false };
        var rankingCfg = new PlayerRankingConfiguration { TopCount = 10, CacheSeconds = 300, FileName = string.Empty };
        var ctx = GameContextTestHelper.CreateGameContext(
        [
            new PlugInConfiguration
            {
                TypeId = typeof(BotFeaturePlugIn).GUID,
                IsActive = true,
                CustomConfiguration = JsonSerializer.Serialize(botCfg),
            },
            new PlugInConfiguration
            {
                TypeId = typeof(PlayerRankingPlugIn).GUID,
                IsActive = true,
                CustomConfiguration = JsonSerializer.Serialize(rankingCfg),
            },
        ]);

        Guid botCharId;
        using (var context = ctx.PersistenceContextProvider.CreateNewPlayerContext(ctx.Configuration))
        {
            var knight = context.CreateNew<CharacterClass>();
            knight.Name = "Blade Knight";
            ctx.Configuration.CharacterClasses.Add(knight);

            var castle = context.CreateNew<MiniGameDefinition>();
            castle.Type = MiniGameType.BloodCastle;
            castle.SaveRankingStatistics = true;
            ctx.Configuration.MiniGameDefinitions.Add(castle);

            var realAcc = context.CreateNew<Account>();
            realAcc.LoginName = "real_acc";
            var realChar = context.CreateNew<Character>();
            realChar.Name = "RealHero";
            realChar.CharacterClass = knight;
            realChar.Attributes.Add(new Persistence.BasicModel.StatAttribute(Stats.Level, 350));
            realChar.Attributes.Add(new Persistence.BasicModel.StatAttribute(Stats.MasterLevel, 10));
            realChar.Attributes.Add(new Persistence.BasicModel.StatAttribute(Stats.Resets, 2));
            realAcc.Characters.Add(realChar);

            var realMini = context.CreateNew<MiniGameRankingEntry>();
            realMini.Character = realChar;
            realMini.MiniGame = castle;
            realMini.Score = 500;
            realMini.Timestamp = DateTime.UtcNow;

            var botAcc = context.CreateNew<Account>();
            botAcc.LoginName = "bot_acc";
            botAcc.IsBot = true;
            var botChar = context.CreateNew<Character>();
            botChar.Name = "AlphaPeer";
            botChar.CharacterClass = knight;
            botChar.Attributes.Add(new Persistence.BasicModel.StatAttribute(Stats.Level, 400));
            botChar.Attributes.Add(new Persistence.BasicModel.StatAttribute(Stats.MasterLevel, 50));
            botChar.Attributes.Add(new Persistence.BasicModel.StatAttribute(Stats.Resets, 9));
            botAcc.Characters.Add(botChar);
            botCharId = botChar.Id;

            var botMini = context.CreateNew<MiniGameRankingEntry>();
            botMini.Character = botChar;
            botMini.MiniGame = castle;
            botMini.Score = 99999;
            botMini.Timestamp = DateTime.UtcNow;

            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        using (var guilds = ctx.PersistenceContextProvider.CreateNewGuildContext())
        {
            var botGuild = guilds.CreateNew<HNMO.DataModel.Entities.Guild>();
            botGuild.Name = "PeerGuild";
            botGuild.Score = 9999;
            var master = guilds.CreateNew<HNMO.DataModel.Entities.GuildMember>();
            master.Id = botCharId;
            master.GuildId = botGuild.Id;
            master.Status = GuildPosition.GuildMaster;
            botGuild.Members.Add(master);
            await guilds.SaveChangesAsync().ConfigureAwait(false);
        }

        var viewer = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        viewer.SelectedCharacter!.Name = "RealHero";
        viewer.Attributes![Stats.Level] = 350;
        viewer.Attributes[Stats.Resets] = 2;
        await ctx.AddPlayerAsync(viewer).ConfigureAwait(false);

        var botPlayer = await PlayerTestHelper.CreatePlayerAsync(ctx).ConfigureAwait(false);
        botPlayer.Account!.IsBot = true;
        botPlayer.SelectedCharacter!.Name = "AlphaPeer";
        botPlayer.Attributes![Stats.Level] = 400;
        botPlayer.Attributes[Stats.Resets] = 9;
        await ctx.AddPlayerAsync(botPlayer).ConfigureAwait(false);

        var plugIn = PlayerRankingPlugIn.Get(ctx)!;
        var stats = plugIn.GetStatsStore();
        stats.RecordDefeatedPlayer("AlphaPeer", DateTime.UtcNow, 50);
        stats.RecordDefeatedPlayer("RealHero", DateTime.UtcNow, 3);
        stats.RecordPlayMinutes(["AlphaPeer"], 900, DateTime.UtcNow);
        stats.RecordPlayMinutes(["RealHero"], 60, DateTime.UtcNow);

        string? json = null;
        Mock.Get(viewer.ViewPlugIns.GetPlugIn<IHnmoRankingViewPlugIn>()!)
            .Setup(v => v.ShowRankingStateAsync(It.IsAny<string>(), It.IsAny<bool>()))
            .Callback<string, bool>((payload, _) => json = payload)
            .Returns(ValueTask.CompletedTask);

        // OFF: bots excluded everywhere.
        await plugIn.SendStateAsync(viewer).ConfigureAwait(false);
        Assert.That(json, Is.Not.Null);
        Assert.That(json, Does.Not.Contain("isBot").IgnoreCase);
        var offNode = JsonNode.Parse(json!)!;
        Assert.That(offNode["characters"]!.AsArray().Select(n => n!["name"]!.GetValue<string>()), Is.EqualTo(new[] { "RealHero" }));
        Assert.That(offNode["byClass"]![0]!["entries"]!.AsArray().Select(n => n!["name"]!.GetValue<string>()), Is.EqualTo(new[] { "RealHero" }));
        Assert.That(offNode["online"]!.AsArray().Select(n => n!["name"]!.GetValue<string>()), Is.EqualTo(new[] { "RealHero" }));
        Assert.That(offNode["defeated"]!.AsArray().Select(n => n!["name"]!.GetValue<string>()), Is.EqualTo(new[] { "RealHero" }));
        Assert.That(offNode["playTime"]!.AsArray().Select(n => n!["name"]!.GetValue<string>()), Is.EqualTo(new[] { "RealHero" }));
        Assert.That(offNode["guilds"]!.AsArray(), Is.Empty);
        Assert.That(offNode["events"]![0]!["entries"]!.AsArray().Select(n => n!["name"]!.GetValue<string>()), Is.EqualTo(new[] { "RealHero" }));

        // Toggle ON live (with 300s cache still active): cache must refresh automatically.
        ctx.FeaturePlugIns.GetPlugIn<BotFeaturePlugIn>()!.Configuration!.ShowBotsOnRankings = true;
        await plugIn.SendStateAsync(viewer).ConfigureAwait(false);
        Assert.That(json, Does.Not.Contain("isBot").IgnoreCase);
        var onNode = JsonNode.Parse(json!)!;
        Assert.That(onNode["characters"]!.AsArray().Select(n => n!["name"]!.GetValue<string>()), Is.EqualTo(new[] { "AlphaPeer", "RealHero" }));
        Assert.That(onNode["byClass"]![0]!["entries"]!.AsArray().Select(n => n!["name"]!.GetValue<string>()), Is.EqualTo(new[] { "AlphaPeer", "RealHero" }));
        Assert.That(onNode["online"]!.AsArray().Select(n => n!["name"]!.GetValue<string>()), Is.EqualTo(new[] { "AlphaPeer", "RealHero" }));

        // Other boards must STILL exclude bots.
        Assert.That(onNode["defeated"]!.AsArray().Select(n => n!["name"]!.GetValue<string>()), Is.EqualTo(new[] { "RealHero" }));
        Assert.That(onNode["playTime"]!.AsArray().Select(n => n!["name"]!.GetValue<string>()), Is.EqualTo(new[] { "RealHero" }));
        Assert.That(onNode["guilds"]!.AsArray(), Is.Empty);
        Assert.That(onNode["events"]![0]!["entries"]!.AsArray().Select(n => n!["name"]!.GetValue<string>()), Is.EqualTo(new[] { "RealHero" }));
    }

    /// <summary>
    /// Verifies <see cref="WeeklyRankingsService.CreateSnapshot"/> always awards places 1..N to real players even when bots outscore them.
    /// </summary>
    [Test]
    public void WeeklyRankingsAlwaysExcludeBotsFromPrizes()
    {
        var backend = new InMemoryHnmoPlayerStateRowBackend();
        var service = new WeeklyRankingsService(backend);
        var now = new DateTimeOffset(2027, 1, 3, 12, 0, 0, TimeSpan.Zero);
        var policy = new EngagementHubPolicyState(
            FeaturePolicyStatus.Valid,
            IsVerified: true,
            ExpiresAt: now.AddDays(7),
            EnabledFeatures: [EngagementPolicyHelper.WeeklyRankingsFeatureId]);
        var config = new WeeklyRankingsConfig { HostEnabled = true, TopN = 10 };

        var candidates = new[]
        {
            new WeeklyRankingCandidate(Guid.NewGuid(), "bot_hash_1", "BotLeader", 99999, now, 400, IsBot: true),
            new WeeklyRankingCandidate(Guid.NewGuid(), "real_hash_1", "RealFirst", 500, now, 400, IsBot: false),
            new WeeklyRankingCandidate(Guid.NewGuid(), "real_hash_2", "RealSecond", 400, now, 390, IsBot: false),
        };

        var (snapshot, created) = service.CreateSnapshot(WeeklyRankingCategory.TopReset, "2027-W01", candidates, policy, config, now);
        Assert.That(created, Is.True);
        Assert.That(snapshot.Winners.Select(w => (w.Rank, w.DisplayName)), Is.EqualTo(new[] { (1, "RealFirst"), (2, "RealSecond") }));
    }

    private static void AddAccount(
        IContext context,
        CharacterClass characterClass,
        bool isBot,
        bool isTemplate,
        params (string Name, int Level, int MasterLevel, int Resets, CharacterStatus Status)[] characters)
    {
        var account = context.CreateNew<Account>();
        account.LoginName = Guid.NewGuid().ToString("N")[..10];
        account.IsBot = isBot;
        account.IsTemplate = isTemplate;
        foreach (var (name, level, masterLevel, resets, status) in characters)
        {
            var character = context.CreateNew<Character>();
            character.Name = name;
            character.CharacterClass = characterClass;
            character.CharacterStatus = status;
            character.Attributes.Add(new Persistence.BasicModel.StatAttribute(Stats.Level, level));
            character.Attributes.Add(new Persistence.BasicModel.StatAttribute(Stats.MasterLevel, masterLevel));
            character.Attributes.Add(new Persistence.BasicModel.StatAttribute(Stats.Resets, resets));
            account.Characters.Add(character);
        }
    }
}
