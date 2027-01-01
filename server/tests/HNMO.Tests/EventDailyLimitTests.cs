// <copyright file="EventDailyLimitTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Globalization;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions.MiniGames;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Moq;
using NUnit.Framework;

/// <summary>
/// Tests for Row 31: host switch (<see cref="PlayerRulesConfiguration.EventDailyLimitEnabled"/>) and
/// host <see cref="IGameContext.ServerTimeZone"/> for daily Chaos Castle / Arca Battle entry limits.
/// </summary>
[TestFixture]
public class EventDailyLimitTests
{
    /// <summary>Verifies host timezone resets at the host's own midnight and two realms keep separate counts.</summary>
    [Test]
    public void HostTimeZone_ResetsAtHostMidnight_AndTwoRealmsStayIsolated()
    {
        var now = new DateTimeOffset(2026, 12, 30, 14, 59, 0, TimeSpan.Zero); // 23:59 in UTC+9, 09:59 in UTC-5
        var backend = new InMemoryHnmoPlayerStateRowBackend();
        var service = new EventEntryAndRankingService(backend, () => now);

        var tokyo = TimeZoneInfo.CreateCustomTimeZone("HostPlus9", TimeSpan.FromHours(9), "HostPlus9", "HostPlus9");
        var newYork = TimeZoneInfo.CreateCustomTimeZone("HostMinus5", TimeSpan.FromHours(-5), "HostMinus5", "HostMinus5");
        var accountId = Guid.NewGuid();

        Assert.That(service.TryConsumeDailyEntry(accountId, EventEntryAndRankingService.ChaosCastleEventKey, out _, out _, tokyo, maxDailyEntries: 1, realmKey: "s6"), Is.True);
        Assert.That(service.TryConsumeDailyEntry(accountId, EventEntryAndRankingService.ChaosCastleEventKey, out _, out _, tokyo, maxDailyEntries: 1, realmKey: "s6"), Is.False);

        // Second realm/season is isolated.
        Assert.That(service.TryConsumeDailyEntry(accountId, EventEntryAndRankingService.ChaosCastleEventKey, out _, out _, tokyo, maxDailyEntries: 1, realmKey: "s9"), Is.True);

        // Advance 2 minutes -> 15:01 UTC = 00:01 next day in UTC+9 (resets!), still same day in UTC-5.
        now = now.AddMinutes(2);
        Assert.That(service.TryConsumeDailyEntry(accountId, EventEntryAndRankingService.ChaosCastleEventKey, out _, out _, tokyo, maxDailyEntries: 1, realmKey: "s6"), Is.True);

        Assert.That(service.TryConsumeDailyEntry(accountId, EventEntryAndRankingService.ArcaBattleEventKey, out _, out _, newYork, maxDailyEntries: 1, realmKey: "s9"), Is.True);
        Assert.That(service.TryConsumeDailyEntry(accountId, EventEntryAndRankingService.ArcaBattleEventKey, out _, out _, newYork, maxDailyEntries: 1, realmKey: "s9"), Is.False);

        // Release frees the slot.
        service.ReleaseDailyEntry(accountId, EventEntryAndRankingService.ArcaBattleEventKey, newYork, realmKey: "s9");
        Assert.That(service.TryConsumeDailyEntry(accountId, EventEntryAndRankingService.ArcaBattleEventKey, out _, out _, newYork, maxDailyEntries: 1, realmKey: "s9"), Is.True);
    }

    /// <summary>Verifies a failing LoadAll refuses entry instead of counting from zero or overwriting persisted counts, and recovers on the next load.</summary>
    [Test]
    public void FailingLoad_RefusesEntryWithoutOverwriting_AndRecoversOnNextLoad()
    {
        var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        var accountId = Guid.NewGuid();
        var inner = new InMemoryHnmoPlayerStateRowBackend();
        Assert.That(
            new EventEntryAndRankingService(inner, () => now).TryConsumeDailyEntry(
                accountId,
                EventEntryAndRankingService.ChaosCastleEventKey,
                out _,
                out _,
                TimeZoneInfo.Utc,
                maxDailyEntries: 2,
                realmKey: "s6"),
            Is.True);

        var throwOnLoad = true;
        var backendMock = new Mock<IHnmoPlayerStateRowBackend>();
        backendMock.Setup(b => b.LoadAll(It.IsAny<string>())).Returns<string>(f =>
        {
            if (throwOnLoad)
            {
                throw new System.IO.IOException("Simulated store read failure");
            }

            return inner.LoadAll(f);
        });
        backendMock.Setup(b => b.UpsertBatch(It.IsAny<IReadOnlyList<HnmoFeatureRow>>(), It.IsAny<IReadOnlyList<(string Feature, string ScopeId)>>()))
            .Callback<IReadOnlyList<HnmoFeatureRow>, IReadOnlyList<(string Feature, string ScopeId)>>((upserts, deletes) => inner.UpsertBatch(upserts, deletes));

        var service = new EventEntryAndRankingService(backendMock.Object, () => now);
        Assert.Multiple(() =>
        {
            Assert.That(
                service.TryConsumeDailyEntry(
                    accountId,
                    EventEntryAndRankingService.ChaosCastleEventKey,
                    out var countOnFail,
                    out _,
                    out var loadFailed,
                    TimeZoneInfo.Utc,
                    maxDailyEntries: 2,
                    realmKey: "s6"),
                Is.False);
            Assert.That(loadFailed, Is.True);
            Assert.That(countOnFail, Is.EqualTo(0));
            backendMock.Verify(
                b => b.UpsertBatch(It.IsAny<IReadOnlyList<HnmoFeatureRow>>(), It.IsAny<IReadOnlyList<(string Feature, string ScopeId)>>()),
                Times.Never);
        });

        throwOnLoad = false;
        Assert.Multiple(() =>
        {
            Assert.That(
                service.TryConsumeDailyEntry(
                    accountId,
                    EventEntryAndRankingService.ChaosCastleEventKey,
                    out var recoveredCount,
                    out _,
                    out var loadFailedAfter,
                    TimeZoneInfo.Utc,
                    maxDailyEntries: 2,
                    realmKey: "s6"),
                Is.True);
            Assert.That(loadFailedAfter, Is.False);
            Assert.That(recoveredCount, Is.EqualTo(2));
        });
    }

    /// <summary>Verifies EnterMiniGameAction respects EventDailyLimitEnabled (off vs on) and sends EN/VI refusal messages.</summary>
    [TestCase(false, "vi-VN", "Hỗn Nguyên Lâu")]
    [TestCase(true, "vi-VN", "Hỗn Nguyên Lâu")]
    [TestCase(true, "en-US", "Daily Chaos Castle entry limit reached")]
    public async Task EnterMiniGameAction_RespectsHostSwitch_AndShowsEnViMessagesAsync(bool enabled, string culture, string expectedText)
    {
        var rules = new PlayerRulesConfiguration
        {
            EventDailyLimitEnabled = enabled,
            EventDailyLimit = 1,
        };
        var rulesCfg = new PlugInConfiguration
        {
            TypeId = typeof(PlayerRulesPlugIn).GUID,
            IsActive = true,
            CustomConfiguration = JsonSerializer.Serialize(rules),
        };

        var gameContext = GameContextTestHelper.CreateGameContext([rulesCfg]);
        if (gameContext.FeaturePlugIns.GetPlugIn<PlayerRulesPlugIn>() is { } existingRulesPlugIn)
        {
            existingRulesPlugIn.Configuration = rules;
        }
        else
        {
            gameContext.FeaturePlugIns.AddPlugIn(new PlayerRulesPlugIn { Configuration = rules }, true);
        }

        Assert.That(PlayerRulesPlugIn.For(gameContext).EventDailyLimitEnabled, Is.EqualTo(enabled));
        gameContext.ServerTimeZone = TimeZoneInfo.Utc;

        var ccMap = gameContext.Configuration.Maps.First();
        ccMap.IsActive = true;
        var ccDef = new HNMO.Persistence.BasicModel.MiniGameDefinition
        {
            Type = MiniGameType.ChaosCastle,
            IsActive = true,
            GameLevel = 1,
            MinimumCharacterLevel = 1,
            MaximumCharacterLevel = 400,
            MinimumSpecialCharacterLevel = 1,
            MaximumSpecialCharacterLevel = 400,
            MapCreationPolicy = MiniGameMapCreationPolicy.OnePerPlayer,
            Entrance = new HNMO.Persistence.BasicModel.ExitGate { Map = ccMap, X1 = 10, Y1 = 10, X2 = 10, Y2 = 10 },
        };
        gameContext.Configuration.MiniGameDefinitions.Add(ccDef);

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var accountId = Guid.NewGuid();
        var accountMock = new Mock<HNMO.DataModel.Entities.Account>();
        accountMock.SetupAllProperties();
        accountMock.As<HNMO.Persistence.IIdentifiable>().Setup(a => a.Id).Returns(accountId);
        accountMock.Setup(a => a.Attributes).Returns(new List<HNMO.AttributeSystem.StatAttribute>());
        accountMock.Setup(a => a.UnlockedCharacterClasses).Returns(new List<HNMO.DataModel.Configuration.CharacterClass>());
        accountMock.Object.IsBot = false;
        player.Account = accountMock.Object;
        Assert.That(HNMO.Persistence.ObjectExtensions.GetId(player.Account), Is.EqualTo(accountId));

        var realmKey = gameContext.Configuration.GetId().ToString("N");
        // Seed 1 consumed entry today for this account.
        Assert.That(
            EventEntryAndRankingService.Shared.TryConsumeDailyEntry(
                accountId,
                EventEntryAndRankingService.ChaosCastleEventKey,
                out _,
                out _,
                gameContext.ServerTimeZone,
                maxDailyEntries: 1,
                realmKey: realmKey),
            Is.True);

        player.IsAlive = true;
        player.Attributes![Stats.Level] = 100;
        player.Attributes[Stats.CurrentHealth] = 100;
        player.Culture = new CultureInfo(culture);

        var action = new EnterMiniGameAction();
        await action.TryEnterMiniGameAsync(player, MiniGameType.ChaosCastle, 1, 0xFF).ConfigureAwait(false);

        if (enabled)
        {
            Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!).Verify(
                p => p.ShowMessageAsync(It.Is<string>(m => m.Contains(expectedText)), MessageType.BlueNormal),
                Times.Once);
        }
        else
        {
            Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!).Verify(
                p => p.ShowMessageAsync(It.Is<string>(m => m.Contains(expectedText)), MessageType.BlueNormal),
                Times.Never);
        }
    }

    /// <summary>Two separate processes sharing one versioned backend see each other's entries and retry on conflict.</summary>
    [Test]
    public void TwoProcesses_VersionedBackend_ShareStateAndRefuseCorruptRows()
    {
        var tempFile = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"hnmo-ev31-{Guid.NewGuid():N}.state.json");
        try
        {
            var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
            var backendA = HnmoPlayerStateRowStoreRegistry.GetBackend(tempFile);
            var backendB = HnmoPlayerStateRowStoreRegistry.GetBackend(tempFile);
            var svcA = new EventEntryAndRankingService(backendA, () => now);
            var svcB = new EventEntryAndRankingService(backendB, () => now);
            var accountId = Guid.NewGuid();

            // Process A warms up, then Process B consumes 1/2.
            Assert.That(svcA.TryConsumeDailyEntry(accountId, EventEntryAndRankingService.ChaosCastleEventKey, out var countA1, out _, TimeZoneInfo.Utc, maxDailyEntries: 2, realmKey: "s6"), Is.True);
            Assert.That(countA1, Is.EqualTo(1));

            // Process B sees 1 used from Process A and consumes 2/2.
            Assert.That(svcB.TryConsumeDailyEntry(accountId, EventEntryAndRankingService.ChaosCastleEventKey, out var countB2, out _, TimeZoneInfo.Utc, maxDailyEntries: 2, realmKey: "s6"), Is.True);
            Assert.That(countB2, Is.EqualTo(2));

            // Process A sees 2/2 used (not stale cache) and refuses 3rd entry.
            Assert.That(svcA.TryConsumeDailyEntry(accountId, EventEntryAndRankingService.ChaosCastleEventKey, out _, out var usedA, out var loadFailedA, TimeZoneInfo.Utc, maxDailyEntries: 2, realmKey: "s6"), Is.False);
            Assert.That(loadFailedA, Is.False);
            Assert.That(usedA, Is.EqualTo(2));

            // Corrupt row -> fail-closed (loadFailed = true, refused instead of counting as 0).
            var versionedB = (IHnmoVersionedRowBackend)backendB;
            var scope = $"s6:{EventEntryAndRankingService.ChaosCastleEventKey}:2026-12-30:{accountId:N}";
            var row = versionedB.FindVersioned("event_daily_entries", scope)!;
            Assert.That(versionedB.TryCommit(new HnmoVersionedWrite(new HnmoFeatureRow("event_daily_entries", scope, "{corrupt", now.UtcDateTime), row.Version), [], []), Is.True);

            Assert.That(svcA.TryConsumeDailyEntry(accountId, EventEntryAndRankingService.ChaosCastleEventKey, out _, out _, out var loadFailedCorrupt, TimeZoneInfo.Utc, maxDailyEntries: 2, realmKey: "s6"), Is.False);
            Assert.That(loadFailedCorrupt, Is.True);
        }
        finally
        {
            if (System.IO.File.Exists(tempFile))
            {
                System.IO.File.Delete(tempFile);
            }
        }
    }

    /// <summary>Verifies <see cref="EventEntryAndRankingService.DailyEntryRecord"/> uses explicit camelCase JSON property names.</summary>
    [Test]
    public void DailyEntryRecord_SerializesExactCamelCaseJsonNames()
    {
        var accountId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var now = new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);
        var record = new EventEntryAndRankingService.DailyEntryRecord(accountId, "cc", "2026-12-30", 2, now);
        var json = System.Text.Json.JsonSerializer.Serialize(record);

        Assert.Multiple(() =>
        {
            Assert.That(json, Does.Contain("\"accountId\":\"11111111-2222-3333-4444-555555555555\""));
            Assert.That(json, Does.Contain("\"eventKey\":\"cc\""));
            Assert.That(json, Does.Contain("\"dayKey\":\"2026-12-30\""));
            Assert.That(json, Does.Contain("\"count\":2"));
            Assert.That(json, Does.Contain("\"updatedAtUtc\":"));
        });
    }
}
