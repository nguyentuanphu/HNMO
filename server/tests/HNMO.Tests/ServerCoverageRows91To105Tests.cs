// <copyright file="ServerCoverageRows91To105Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.GuildWar;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.EventRewards;
using HNMO.Persistence.EntityFramework.LoginNames;
using HNMO.Security.Core;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Unit tests for server coverage rows 91–105 (the coverage list):
/// row 97 (<see cref="SoccerGameMap.CancelWhenAbandonedAsync"/>),
/// row 100 (<see cref="CastleSiegeParticipantTracker.BuildExtraPrizeRecipientsAsync"/>),
/// and row 103 (<see cref="LoginNameFiles"/> atomic file replacement).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ServerCoverageRows91To105Tests
{
    /// <summary>
    /// Row 97: verifies that <see cref="SoccerGameMap"/> cancels an ongoing battle score
    /// when no match participants remain on the map past <see cref="SoccerGameMap.AbandonedTimeout"/>.
    /// </summary>
    [Test]
    public async Task Row97_SoccerGameMap_CancelsMatchWhenAbandonedAsync()
    {
        var mapDef = new HNMO.Persistence.BasicModel.GameMapDefinition
        {
            Number = 6,
            Name = "Arena",
            TerrainData = new byte[3 + (256 * 256)],
            BattleZone = new HNMO.Persistence.BasicModel.BattleZoneDefinition
            {
                LeftTeamSpawnPointX = 10,
                LeftTeamSpawnPointY = 10,
                RightTeamSpawnPointX = 20,
                RightTeamSpawnPointY = 20,
            },
        };
        var map = new SoccerGameMap(mapDef, TimeSpan.FromMinutes(1), 8)
        {
            AbandonedCheckInterval = TimeSpan.FromMilliseconds(15),
            AbandonedTimeout = TimeSpan.FromMilliseconds(40),
        };
        var ballDef = new HNMO.Persistence.BasicModel.MonsterDefinition
        {
            Number = 200,
            Designation = "Soccer Ball",
        };
        var ball = new SoccerBall(new HNMO.Persistence.BasicModel.MonsterSpawnArea(), ballDef, map);
        await map.AddAsync(ball).ConfigureAwait(false);

        var score = new GuildWarScore();
        await map.StartBattleAsync(score).ConfigureAwait(false);

        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!score.HasEnded && DateTime.UtcNow < deadline)
        {
            await Task.Delay(20).ConfigureAwait(false);
        }

        Assert.That(score.HasEnded, Is.True);
        Assert.That(map.IsBattleOngoing, Is.False);
    }

    /// <summary>
    /// Row 100: verifies that <see cref="CastleSiegeParticipantTracker.BuildExtraPrizeRecipientsAsync"/>
    /// filters by minimum participation seconds and splits winners by final owner side.
    /// </summary>
    [Test]
    public async Task Row100_CastleSiegeParticipantTracker_BuildsWinnersAndFinishersAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        var siegeConfig = new HNMO.Persistence.BasicModel.CastleSiegeConfiguration
        {
            ParticipantRewardMinSeconds = 60,
        };
        siegeConfig.StateSchedule.Add(new HNMO.Persistence.BasicModel.CastleSiegeStateScheduleEntry { State = CastleSiegeState.Ready, DayOfWeek = DayOfWeek.Monday });
        siegeConfig.StateSchedule.Add(new HNMO.Persistence.BasicModel.CastleSiegeStateScheduleEntry { State = CastleSiegeState.Start, DayOfWeek = DayOfWeek.Tuesday });
        var siegeContext = new CastleSiegeContext(
            gameContext,
            siegeConfig,
            TimeProvider.System);

        var (emptyWinners, emptyFinishers) = await CastleSiegeParticipantTracker.BuildExtraPrizeRecipientsAsync(siegeContext).ConfigureAwait(false);
        Assert.That(emptyWinners, Is.Empty);
        Assert.That(emptyFinishers, Is.Empty);

        var ownerGuildId = Guid.NewGuid();
        var challengerGuildId = Guid.NewGuid();
        siegeContext.FinalGuildList[ownerGuildId] = new CastleSiegeGuildParticipant
        {
            PersistentGuildId = ownerGuildId,
            GuildId = 10,
            Side = CastleSiegeJoinSide.Defense,
        };
        siegeContext.FinalGuildList[challengerGuildId] = new CastleSiegeGuildParticipant
        {
            PersistentGuildId = challengerGuildId,
            GuildId = 20,
            Side = CastleSiegeJoinSide.None,
        };
        siegeContext.MiddleOwnerGuildId = ownerGuildId;

        var tooShortId = Guid.NewGuid();
        var winnerCharId = Guid.NewGuid();
        var loserCharId = Guid.NewGuid();
        siegeContext.ParticipantTracking[tooShortId] = new CastleSiegeParticipant
        {
            CharacterId = tooShortId,
            AccountId = Guid.NewGuid(),
            LoginName = "short_acc",
            CharacterName = "ShortChar",
            GuildId = 10,
            ParticipationTime = TimeSpan.FromSeconds(30),
        };
        siegeContext.ParticipantTracking[winnerCharId] = new CastleSiegeParticipant
        {
            CharacterId = winnerCharId,
            AccountId = Guid.NewGuid(),
            LoginName = "win_acc",
            CharacterName = "WinChar",
            GuildId = 10,
            ParticipationTime = TimeSpan.FromSeconds(90),
        };
        siegeContext.ParticipantTracking[loserCharId] = new CastleSiegeParticipant
        {
            CharacterId = loserCharId,
            AccountId = Guid.NewGuid(),
            LoginName = "lose_acc",
            CharacterName = "LoseChar",
            GuildId = 20,
            ParticipationTime = TimeSpan.FromSeconds(120),
        };

        var (winners, allFinishers) = await CastleSiegeParticipantTracker.BuildExtraPrizeRecipientsAsync(siegeContext).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(allFinishers.Select(r => r.LoginName), Is.EquivalentTo(new[] { "win_acc", "lose_acc" }));
            Assert.That(winners.Select(r => r.LoginName), Is.EqualTo(new[] { "win_acc" }));
        });
    }

    /// <summary>
    /// Row 103: verifies that <see cref="LoginNameFiles.Visit"/> atomically replaces modified
    /// state files on disk and cleans up any temporary files.
    /// </summary>
    [Test]
    public void Row103_LoginNameFiles_ReplacesModifiedStateFileCleanly()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-row103-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var worldsPath = Path.Combine(tempDir, "hnmo-worlds.json");
            File.WriteAllText(worldsPath, """{"Transfers":[{"AccountLogin":"olduser"}]}""");

            var files = new LoginNameFiles(tempDir, Path.Combine(tempDir, "missing-settings.json"));
            var changed = files.Visit(
                (root, _) =>
                {
                    if (root["Transfers"] is JsonArray arr && arr[0] is JsonObject obj
                        && string.Equals(obj["AccountLogin"]?.GetValue<string>(), "olduser", StringComparison.Ordinal))
                    {
                        obj["AccountLogin"] = "newuser";
                        return true;
                    }

                    return false;
                },
                write: true);

            Assert.Multiple(() =>
            {
                Assert.That(changed, Is.EqualTo(new[] { "hnmo-worlds.json" }));
                Assert.That(File.ReadAllText(worldsPath), Does.Contain("newuser"));
                Assert.That(Directory.GetFiles(tempDir, "*.tmp"), Is.Empty);
            });
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    /// <summary>
    /// Row 93: verifies that <see cref="EventExtraPrizeService"/> skips zero-chance and inactive items
    /// and clamps level and count for granted items.
    /// </summary>
    [Test]
    public void Row93_EventExtraPrizeService_RollItems_FiltersAndClampsItems()
    {
        var config = PlayerTestHelper.CreateGameConfiguration();
        config.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition
        {
            Group = 14,
            Number = 13,
            Name = "Jewel of Bless",
            IsActive = true,
            MaximumItemLevel = 3,
        });
        config.Items.Add(new HNMO.Persistence.BasicModel.ItemDefinition
        {
            Group = 14,
            Number = 14,
            Name = "Inactive Item",
            IsActive = false,
            MaximumItemLevel = 15,
        });

        var candidates = new List<ExtraEventPrizeItem>
        {
            new() { Group = 14, Number = 13, ChancePercent = 0, Level = 1, Count = 1 },
            new() { Group = 14, Number = 14, ChancePercent = 100, Level = 1, Count = 1 },
            new() { Group = 14, Number = 13, ChancePercent = 100, Level = 99, Count = 999 },
        };

        var method = typeof(EventExtraPrizeService).GetMethod("RollItems", BindingFlags.NonPublic | BindingFlags.Static)!;
        var result = (System.Collections.IList)method.Invoke(null, [config, candidates, Rand.GetRandomizer()])!;

        Assert.That(result, Has.Count.EqualTo(1));
        dynamic item = result[0]!;
        Assert.Multiple(() =>
        {
            Assert.That((int)item.Group, Is.EqualTo(14));
            Assert.That((int)item.Number, Is.EqualTo(13));
            Assert.That((int)item.Level, Is.EqualTo(3));
            Assert.That((int)item.Count, Is.EqualTo(20));
        });
    }

    /// <summary>
    /// Row 95: verifies that <see cref="FeaturePolicyVerifier"/> parses valid host switches
    /// (players, bots, and arbitrary feature flags) and rejects malformed switches/features.
    /// </summary>
    [Test]
    public void Row95_FeaturePolicyVerifier_TryParseHostSwitches_ValidatesAndParsesClaims()
    {
        var method = typeof(FeaturePolicyVerifier).GetMethod("TryParseHostSwitches", BindingFlags.NonPublic | BindingFlags.Static)!;

        using var validDoc = JsonDocument.Parse("""{"switches":{"players":50,"bots":10,"features":{"custom-flag":true,"other":false}}}""");
        object?[] validArgs = [validDoc.RootElement, "switches", null];
        Assert.That((bool)method.Invoke(null, validArgs)!, Is.True);
        var claims = (HostSwitchClaims)validArgs[2]!;
        Assert.Multiple(() =>
        {
            Assert.That(claims.PlayerLimit, Is.EqualTo(50));
            Assert.That(claims.BotLimit, Is.EqualTo(10));
            Assert.That(claims.Features["custom-flag"], Is.True);
            Assert.That(claims.Features["other"], Is.False);
        });

        using var badFeaturesDoc = JsonDocument.Parse("""{"switches":{"players":50,"features":{"bad":"yes"}}}""");
        object?[] badArgs = [badFeaturesDoc.RootElement, "switches", null];
        Assert.That((bool)method.Invoke(null, badArgs)!, Is.False);
    }
}
