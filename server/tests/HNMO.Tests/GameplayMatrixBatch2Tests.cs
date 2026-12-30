// <copyright file="GameplayMatrixBatch2Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MiniGames;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.SeasonNineEvents;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.GameServer.MessageHandler.MiniGames;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Pathfinding;
using Moq;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Regression tests for GAME-110-MATRIX-BATCH-2:
/// QEV-002 (Doppelganger CurrentMiniGame guard), QEV-003 (S6/S9 chat event warp guards),
/// QEV-004 (Arca Battle guildless fail-closed), QEV-006 (WorldBosses ArenaRules.Active guard),
/// QEV-008 (LegacyQuestReward 0xA3 receiver class), and SKL-011 (NovaSkillStartPlugin preconditions).
/// </summary>
[TestFixture]
public class GameplayMatrixBatch2Tests
{
    /// <summary>SKL-011: NovaSkillStartPlugin does not deduct AG when player is dead, stunned, or in a safe zone.</summary>
    [Test]
    public async ValueTask NovaStart_WhenDeadStunnedOrInSafeZone_DoesNotDeductAgAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var agElement = new SimpleElement(200, AggregateType.AddRaw);
        player.Attributes!.AddElement(agElement, Stats.CurrentAbility);

        var novaStart = new BasicModel.Skill { Number = 58, Name = "Nova Start" };
        novaStart.ConsumeRequirements.Add(new BasicModel.AttributeRequirement { Attribute = Stats.CurrentAbility, MinimumValue = 30 });
        var novaEnd = new BasicModel.Skill { Number = 40, Name = "Nova", SkillType = SkillType.AreaSkillExplicitTarget };
        var cc = new BasicModel.CharacterClass { Number = 0, Name = "Dark Wizard" };
        player.SelectedCharacter!.CharacterClass = cc;
        novaEnd.QualifiedCharacters.Add(cc);
        player.GameContext.Configuration.Skills.Add(novaStart);
        player.GameContext.Configuration.Skills.Add(novaEnd);
        await player.SkillList!.AddLearnedSkillAsync(novaEnd).ConfigureAwait(false);

        var plugin = new NovaSkillStartPlugin();

        // Case 1: Dead (CurrentHealth == 0)
        player.Attributes[Stats.CurrentHealth] = 0;
        await plugin.PerformSkillAsync(player, player, 58).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.CurrentAbility], Is.EqualTo(200));

        // Case 2: Alive, but in Safezone
        player.Attributes[Stats.MaximumHealth] = 1000;
        player.Attributes[Stats.CurrentHealth] = 1000;
        player.Position = new Point(100, 100);
        player.CurrentMap!.Terrain.SafezoneMap[100, 100] = true;
        await plugin.PerformSkillAsync(player, player, 58).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.CurrentAbility], Is.EqualTo(200));

        // Case 3: Outside safezone, but Stunned
        player.CurrentMap.Terrain.SafezoneMap[100, 100] = false;
        player.Attributes[Stats.IsStunned] = 1;
        await plugin.PerformSkillAsync(player, player, 58).ConfigureAwait(false);
        Assert.That(player.Attributes[Stats.CurrentAbility], Is.EqualTo(200));
    }

    /// <summary>QEV-002: DoppelgangerEnterRequestHandlerPlugIn aborts immediately when player.CurrentMiniGame is not null.</summary>
    [Test]
    public async ValueTask DoppelgangerEnter_WhenInMiniGame_DoesNotProceedAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var npcDef = new BasicModel.MonsterDefinition { Number = 540, NpcWindow = NpcWindow.LugardDoppelgangerEntry };
        player.OpenedNpc = new GameLogic.NPC.NonPlayerCharacter(new BasicModel.MonsterSpawnArea(), npcDef, player.CurrentMap!);

        var mapInitMock = new Mock<IMapInitializer>();
        mapInitMock.Setup(m => m.CreateGameMap(It.IsAny<GameMapDefinition>())).Returns(player.CurrentMap!);
        var miniGameDef = new BasicModel.MiniGameDefinition
        {
            Type = MiniGameType.Doppelganger,
            Entrance = new BasicModel.ExitGate { Map = player.CurrentMap!.Definition },
        };
        player.CurrentMiniGame = new TestMiniGameContext(
            new MiniGameMapKey(1, 1, "dg"),
            miniGameDef,
            player.GameContext,
            mapInitMock.Object);

        var packet = new byte[DoppelgangerEnterRequest.Length];
        packet[0] = 0xC1;
        packet[1] = (byte)packet.Length;
        packet[2] = DoppelgangerEnterRequest.Code;
        packet[3] = DoppelgangerEnterRequest.SubCode;
        packet[4] = 0xFF;

        var handler = new DoppelgangerEnterRequestHandlerPlugIn();
        await handler.HandlePacketAsync(player, packet).ConfigureAwait(false);

        // OpenedNpc remains non-null and no ticket/entry action ran because CurrentMiniGame guard returned early.
        Assert.That(player.OpenedNpc, Is.Not.Null);
    }

    /// <summary>QEV-003: S6/S9 event chat commands reject dead players or players in Trade/ChaosMix, Duel, or MiniGame.</summary>
    [Test]
    public async ValueTask S6AndS9EventCommands_WhenDeadOrTrading_RejectWithoutWarpingAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var initialMap = player.CurrentMap;

        var s6 = new S6EventsPlugIn();
        s6.Configuration = new S6EventsConfiguration { Enabled = true, LmsMinLevel = 1 };
        player.Attributes![Stats.Level] = 400;

        // Dead player is rejected from /lms.
        player.Attributes[Stats.CurrentHealth] = 0;
        await s6.HandleLmsCommandAsync(player).ConfigureAwait(false);
        Assert.That(player.CurrentMap, Is.SameAs(initialMap));

        // Alive player with open Trade/ChaosMix (BackupInventory != null) is rejected from S9 events.
        player.Attributes[Stats.MaximumHealth] = 1000;
        player.Attributes[Stats.CurrentHealth] = 1000;
        player.BackupInventory = new BackupItemStorage(player.SelectedCharacter!.Inventory!);
        var s9 = new SeasonNineEventsPlugIn();
        s9.Configuration = new SeasonNineEventsConfiguration { Enabled = true, SeasonNineOnly = false };
        await s9.HandleEventCommandAsync(player, "acheron").ConfigureAwait(false);
        Assert.That(player.CurrentMap, Is.SameAs(initialMap));
    }

    /// <summary>QEV-004: TryAdmitArcaParticipant fails closed when GuildId is missing or 0.</summary>
    [Test]
    public async ValueTask ArcaBattle_GuildlessPlayer_RejectedByTryAdmitArcaParticipantAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var accountMock = new Mock<Account>();
        accountMock.SetupAllProperties();
        accountMock.Object.LoginName = "arca_tester";
        player.Account = accountMock.Object;
        player.GuildStatus = null; // Guildless

        var match = new SeasonNineEventsPlugIn.ActiveEventMatch("arca", player.GameContext, DateTime.UtcNow, DateTime.UtcNow.AddMinutes(30));
        var admitted = match.TryAdmitArcaParticipant(player, 6, 30, out var refusal);

        Assert.That(admitted, Is.False);
        Assert.That(refusal, Is.EqualTo("no_guild"));
    }

    /// <summary>QEV-006 &amp; QEV-008: WorldBossesPlugIn guards ArenaRules.Active and LegacyQuestRewardPlugIn encodes receiver class.</summary>
    [Test]
    public void WorldBossesArenaGuard_AndLegacyQuestRewardReceiverClass_ArePresent()
    {
        var root = FindRepoRoot();
        var wbSource = File.ReadAllText(Path.Combine(root, "server", "src", "GameLogic", "PlugIns", "WorldBosses", "WorldBossesPlugIn.cs"));
        Assert.That(wbSource, Does.Contain("if (Arena.ArenaRules.Active)"));

        var lqrSource = File.ReadAllText(Path.Combine(root, "server", "src", "GameServer", "RemoteView", "Quest", "LegacyQuestRewardPlugIn.cs"));
        Assert.That(lqrSource, Does.Contain("receiver.SelectedCharacter!.CharacterClass!.Number"));
        Assert.That(lqrSource, Does.Not.Contain("this._player.SelectedCharacter!.CharacterClass!.Number"));
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "server", "src", "GameLogic")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repo root.");
    }

    private sealed class TestMiniGameContext(
        MiniGameMapKey key,
        MiniGameDefinition definition,
        IGameContext gameContext,
        IMapInitializer mapInitializer)
        : MiniGameContext(key, definition, gameContext, mapInitializer)
    {
        public override bool AllowPlayerKilling => true;
    }
}
