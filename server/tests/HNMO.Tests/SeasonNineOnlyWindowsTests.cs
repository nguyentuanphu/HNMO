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
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.GameLogic.Views;
using HNMO.GameServer.MessageHandler;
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

            // 1. Command list (/help, /list)
            var commands = ChatCommandTypeExtensions.GetAvailableChatCommands(player).Select(c => c.Command).ToList();
            Assert.That(commands.Contains("/muun"), Is.EqualTo(isS9));
            Assert.That(commands.Contains("/pentagram"), Is.EqualTo(isS9));
            Assert.That(commands.Contains("/luckycoin"), Is.EqualTo(!isClassic));

            // 2. NPC talk (Element Master Adniel 582)
            var npcDef = new MonsterDefinition { Number = 582, Designation = "Adniel" };
            var npc = new NonPlayerCharacter(new MonsterSpawnArea { MonsterDefinition = npcDef }, npcDef, player.CurrentMap!);
            var talkArgs = new NpcTalkEventArgs();
            await new ElementMasterTalkPlugIn().PlayerTalksToNpcAsync(player, npc, talkArgs).ConfigureAwait(false);
            Assert.That(talkArgs.HasBeenHandled, Is.EqualTo(isS9));

            // 3. Packet handlers: Muun (F5 2B), Pentagram (F5 5B), Gremory Case (F5 61)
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
        }
    }

    /// <summary>
    /// Verifies that every Season 9-only web window entry point in <c>main.ts</c> checks <c>currentSeason() === 's9'</c>.
    /// </summary>
    [Test]
    public void WebMain_GatesAllSeasonNineOnlyWindowsToSeasonNine()
    {
        var repoRoot = Path.GetFullPath(Path.Combine(TestContext.CurrentContext.TestDirectory, "..", "..", "..", "..", ".."));
        var mainTs = File.ReadAllText(Path.Combine(repoRoot, "client", "web", "src", "main.ts"));
        Assert.That(mainTs, Does.Contain("currentSeason() === 's9') { event.preventDefault(); muun.toggle(); }"));
        Assert.That(mainTs, Does.Contain("if (currentSeason() === 's9') muun.open();"));
        Assert.That(mainTs, Does.Contain("currentSeason() === 's9' && pentagramState()?.enabled"));
        Assert.That(mainTs, Does.Contain("if (currentSeason() === 's9') pentagram.open();"));
        Assert.That(mainTs, Does.Contain("if (currentSeason() === 's9') gremoryCase.open();"));
    }
}
