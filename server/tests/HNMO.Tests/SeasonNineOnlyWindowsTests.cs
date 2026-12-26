// <copyright file="SeasonNineOnlyWindowsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.GremoryCase;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.GameLogic.PlugIns.S9StoreSearch;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.GameLogic.Views;
using HNMO.GameServer.MessageHandler;
using HNMO.Interfaces;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Persistence;
using HNMO.PlugIns;
using Moq;

/// <summary>
/// Verifies across all four seasons (Season 6.3, Season 9, Arena, Classic) that Season 9 windows,
/// commands, NPC talks, and packet handlers (Pentagram/Errtel, Muun, Gremory Case) are gated to Season 9
/// (while an existing Gremory Case item in another season stays reachable), and <c>/luckycoin</c> is blocked in Classic.
/// </summary>
[TestFixture]
public class SeasonNineOnlyWindowsTests
{
    /// <summary>
    /// Verifies commands, NPC talk, and packet handlers across all four seasons (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>),
    /// plus the Web <c>main.ts</c> open-event/hotkey guards.
    /// </summary>
    /// <param name="season">The season key.</param>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task SeasonNineWindows_AndLuckyCoin_RespectSeasonAcrossAllFourSeasonsAsync(string season)
    {
        var isS9 = season == "s9";
        var isClassic = season == "classic";

        var gameContext = GameContextTestHelper.CreateGameContext(
        [
            new PlugInConfiguration
            {
                TypeId = typeof(SeasonNineSystemsPlugIn).GUID,
                IsActive = true,
            },
            new PlugInConfiguration
            {
                TypeId = typeof(S6EventsPlugIn).GUID,
                IsActive = true,
            },
        ]);
        gameContext.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, MuunChatCommandPlugIn>();
        gameContext.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, PentagramChatCommandPlugIn>();
        gameContext.PlugInManager.RegisterPlugIn<IChatCommandPlugIn, LuckyCoinChatCommandPlugIn>();

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var muunView = Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoMuunViewPlugIn>()!);
        var pentagramView = Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoPentagramViewPlugIn>()!);
        var s9FeaturesView = Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoS9ServerFeaturesViewPlugIn>()!);

        var prevCmdS9 = ChatCommandTypeExtensions.IsSeasonNineRealm;
        var prevCmdClassic = ChatCommandTypeExtensions.IsClassicRealm;
        var prevSysS9 = SeasonNineSystemsPlugIn.IsSeasonNineRealmDefault;
        var prevTalkS9 = ElementMasterTalkPlugIn.IsSeasonNineRealm;
        var prevLuckyClassic = LuckyCoinChatCommandPlugIn.IsClassicRealm;
        var prevPentagramPktS9 = HnmoPentagramCommandHandlerPlugIn.IsSeasonNineRealm;
        var prevMuunPktS9 = HnmoMuunCommandHandlerPlugIn.IsSeasonNineRealm;
        var prevGremoryPktS9 = HnmoGremoryCaseRequestHandlerPlugIn.IsSeasonNineRealm;
        var prevMatchingPktS9 = HnmoMatchingCommandHandlerPlugIn.IsSeasonNineRealm;
        var prevBoardTalkS9 = BulletinBoardTalkPlugIn.IsSeasonNineRealm;

        try
        {
            ChatCommandTypeExtensions.IsSeasonNineRealm = () => isS9;
            ChatCommandTypeExtensions.IsClassicRealm = () => isClassic;
            SeasonNineSystemsPlugIn.IsSeasonNineRealmDefault = () => isS9;
            ElementMasterTalkPlugIn.IsSeasonNineRealm = () => isS9;
            LuckyCoinChatCommandPlugIn.IsClassicRealm = () => isClassic;
            HnmoPentagramCommandHandlerPlugIn.IsSeasonNineRealm = () => isS9;
            HnmoMuunCommandHandlerPlugIn.IsSeasonNineRealm = () => isS9;
            HnmoGremoryCaseRequestHandlerPlugIn.IsSeasonNineRealm = () => isS9;
            HnmoMatchingCommandHandlerPlugIn.IsSeasonNineRealm = () => isS9;
            BulletinBoardTalkPlugIn.IsSeasonNineRealm = () => isS9;

            // 1. Command list (/help, /list) and non-season command replies
            var commands = ChatCommandTypeExtensions.GetAvailableChatCommands(player).Select(c => c.Command).ToList();
            Assert.That(commands.Contains("/muun"), Is.EqualTo(isS9));
            Assert.That(commands.Contains("/pentagram"), Is.EqualTo(isS9));
            Assert.That(commands.Contains("/luckycoin"), Is.EqualTo(!isClassic));

            if (!isS9)
            {
                var showMsg = Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);
                showMsg.Invocations.Clear();
                await new MuunChatCommandPlugIn().HandleCommandAsync(player, "/muun").ConfigureAwait(false);
                showMsg.Verify(v => v.ShowMessageAsync(It.Is<string>(s => s.Contains("Season 9")), MessageType.BlueNormal), Times.Once());
                showMsg.Invocations.Clear();
                await new PentagramChatCommandPlugIn().HandleCommandAsync(player, "/pentagram").ConfigureAwait(false);
                showMsg.Verify(v => v.ShowMessageAsync(It.Is<string>(s => s.Contains("Season 9")), MessageType.BlueNormal), Times.Once());
            }

            if (isClassic)
            {
                var showMsg = Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!);
                showMsg.Invocations.Clear();
                await new LuckyCoinChatCommandPlugIn().HandleCommandAsync(player, "/luckycoin").ConfigureAwait(false);
                showMsg.Verify(v => v.ShowMessageAsync(It.Is<string>(s => s.Contains("Classic")), MessageType.BlueNormal), Times.Once());
            }

            // 2. NPC talk (Element Master Adniel 582)
            var npcDef = new MonsterDefinition { Number = 582, Designation = "Adniel" };
            var npc = new NonPlayerCharacter(new MonsterSpawnArea { MonsterDefinition = npcDef }, npcDef, player.CurrentMap!);
            var talkArgs = new NpcTalkEventArgs();
            await new ElementMasterTalkPlugIn().PlayerTalksToNpcAsync(player, npc, talkArgs).ConfigureAwait(false);
            Assert.That(talkArgs.HasBeenHandled, Is.EqualTo(isS9));

            var boardDef = new MonsterDefinition { Number = 651, Designation = "BulletinBoard" };
            var boardNpc = new NonPlayerCharacter(new MonsterSpawnArea { MonsterDefinition = boardDef }, boardDef, player.CurrentMap!);
            var boardTalkArgs = new NpcTalkEventArgs();
            await new BulletinBoardTalkPlugIn().PlayerTalksToNpcAsync(player, boardNpc, boardTalkArgs).ConfigureAwait(false);
            Assert.That(boardTalkArgs.HasBeenHandled, Is.EqualTo(isS9));

            // 3. Packet handlers: Muun (F5 2B), Pentagram (F5 5B), Gremory Case (F5 61), Matching (F5 67), Store Search (F5 6A)
            var muunHandler = new HnmoMuunCommandHandlerPlugIn();
            var muunPacket = new byte[HnmoMuunCommand.Length];
            muunPacket[0] = 0xC1;
            muunPacket[1] = (byte)muunPacket.Length;
            muunPacket[2] = 0xF5;
            muunPacket[3] = HnmoMuunCommand.SubCode;
            muunPacket[4] = 1; // state
            await muunHandler.HandlePacketAsync(player, muunPacket).ConfigureAwait(false);
            muunView.Verify(v => v.ShowMuunAsync(It.IsAny<string>(), It.IsAny<bool>()), isS9 ? Times.Once() : Times.Never());

            var pentagramHandler = new HnmoPentagramCommandHandlerPlugIn();
            var pentagramPacket = new byte[HnmoPentagramCommand.Length];
            pentagramPacket[0] = 0xC1;
            pentagramPacket[1] = (byte)pentagramPacket.Length;
            pentagramPacket[2] = 0xF5;
            pentagramPacket[3] = HnmoPentagramCommand.SubCode;
            pentagramPacket[4] = 1; // state
            await pentagramHandler.HandlePacketAsync(player, pentagramPacket).ConfigureAwait(false);
            pentagramView.Verify(v => v.ShowPentagramAsync(It.IsAny<string>()), isS9 ? Times.Once() : Times.Never());

            var gremoryHandler = new HnmoGremoryCaseRequestHandlerPlugIn();
            var gremoryPacket = new byte[HnmoGremoryCaseRequest.Length];
            gremoryPacket[0] = 0xC1;
            gremoryPacket[1] = (byte)gremoryPacket.Length;
            gremoryPacket[2] = 0xF5;
            gremoryPacket[3] = HnmoGremoryCaseRequest.SubCode;
            await gremoryHandler.HandlePacketAsync(player, gremoryPacket).ConfigureAwait(false);
            s9FeaturesView.Verify(v => v.ShowGremoryCaseListAsync(It.IsAny<string>()), isS9 ? Times.Once() : Times.Never());

            var matchingHandler = new HnmoMatchingCommandHandlerPlugIn();
            var matchingPacket = new byte[8];
            matchingPacket[0] = 0xC1;
            matchingPacket[1] = (byte)matchingPacket.Length;
            matchingPacket[2] = 0xF5;
            matchingPacket[3] = HnmoMatchingCommand.SubCode;
            await matchingHandler.HandlePacketAsync(player, matchingPacket).ConfigureAwait(false);
            s9FeaturesView.Verify(v => v.ShowMatchingStateAsync(It.IsAny<string>()), isS9 ? Times.Once() : Times.Never());

            var storeSearchHandler = new HnmoStoreSearchRequestHandlerPlugIn();
            var storeSearchPacket = new byte[8];
            storeSearchPacket[0] = 0xC1;
            storeSearchPacket[1] = (byte)storeSearchPacket.Length;
            storeSearchPacket[2] = 0xF5;
            storeSearchPacket[3] = HnmoStoreSearchRequest.SubCode;
            await storeSearchHandler.HandlePacketAsync(player, storeSearchPacket).ConfigureAwait(false);
            s9FeaturesView.Verify(v => v.ShowStoreSearchResultAsync(It.IsAny<string>()), isS9 ? Times.Exactly(2) : Times.Never());
        }
        finally
        {
            ChatCommandTypeExtensions.IsSeasonNineRealm = prevCmdS9;
            ChatCommandTypeExtensions.IsClassicRealm = prevCmdClassic;
            SeasonNineSystemsPlugIn.IsSeasonNineRealmDefault = prevSysS9;
            ElementMasterTalkPlugIn.IsSeasonNineRealm = prevTalkS9;
            LuckyCoinChatCommandPlugIn.IsClassicRealm = prevLuckyClassic;
            HnmoPentagramCommandHandlerPlugIn.IsSeasonNineRealm = prevPentagramPktS9;
            HnmoMuunCommandHandlerPlugIn.IsSeasonNineRealm = prevMuunPktS9;
            HnmoGremoryCaseRequestHandlerPlugIn.IsSeasonNineRealm = prevGremoryPktS9;
            HnmoMatchingCommandHandlerPlugIn.IsSeasonNineRealm = prevMatchingPktS9;
            BulletinBoardTalkPlugIn.IsSeasonNineRealm = prevBoardTalkS9;
        }
    }

    /// <summary>
    /// Verifies that every Season 9-only web window entry point in <c>main.ts</c> checks <c>currentSeason() === 's9'</c>,
    /// and that the shared list of shortcuts marks these windows as Season 9-only.
    /// </summary>
    [Test]
    public void WebMain_GatesAllSeasonNineOnlyWindowsToSeasonNine()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var mainTs = File.ReadAllText(Path.Combine(repoRoot, "client", "web", "src", "main.ts"));
        var windowKeys = File.ReadAllText(Path.Combine(repoRoot, "client", "web", "src", "game", "windowKeys.ts"));
        foreach (var name in new[] { "muun", "gremoryCase", "matching", "storeSearch", "eventInventory", "pentagram" })
        {
            Assert.That(windowKeys, Does.Match($@"\{{ name: '{name}',[^\r\n]*season9: true"), name);
        }

        Assert.That(mainTs, Does.Contain("&& (!season9 || currentSeason() === 's9');"));
        Assert.That(mainTs, Does.Contain("if (currentSeason() === 's9') muun.open();"));
        Assert.That(mainTs, Does.Contain("if (name === 'pentagram' && !pentagramState()?.enabled) return false;"));
        Assert.That(mainTs, Does.Contain("if (currentSeason() === 's9') pentagram.open();"));
        Assert.That(mainTs, Does.Contain("if (currentSeason() === 's9' || gremoryCase.hasItems()) gremoryCase.open();"));
        Assert.That(mainTs, Does.Contain("if (currentSeason() === 's9') matchingWindow.open();"));
        Assert.That(mainTs, Does.Contain("if (currentSeason() === 's9') storeSearch.open();"));
    }
}
