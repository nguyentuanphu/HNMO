// <copyright file="ArenaRulesTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Arena;
using HNMO.GameLogic.Views;
using HNMO.Network.Packets.ClientToServer;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;
using HNMO.GameServer.MessageHandler;
using Microsoft.Extensions.Logging;
using Moq;

/// <summary>
/// The HNMO Arena's rules apply only in the Arena program; its default arena characters cover every class.
/// </summary>
[TestFixture]
public sealed class ArenaRulesTest
{
    /// <summary>Outside the Arena (this test program is Season 6.3) nothing is refused and every HNMO message is handled.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task NothingIsRefusedOutsideTheArenaAsync()
    {
        Assert.That(ArenaRules.Active, Is.False);
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        foreach (var action in Enum.GetValues<ArenaRules.Action>())
        {
            Assert.That(await ArenaRules.RefuseAsync(player, action).ConfigureAwait(false), Is.False, action.ToString());
        }

        Assert.That(ArenaRules.AllowsHnmoMessage(0x38), Is.True, "the market outside the Arena");
        Assert.That(ArenaRules.AllowsHnmoMessage(ArenaRules.ArenaTravelSubCode), Is.True);
    }

    /// <summary>In the Arena only the ticket login, the device id, the travel request and the bug report get through; every other HNMO message is dropped.</summary>
    [Test]
    public void ArenaLetsThroughOnlyLoginTravelAndBugReport()
    {
        Assert.That(ArenaRules.TicketLoginSubCode, Is.EqualTo(HNMO.Network.Packets.ClientToServer.HnmoTicketLogin.SubCode));
        Assert.That(ArenaRules.AccountLanguageSubCode, Is.EqualTo((byte)0x70));
        Assert.That(ArenaRules.AccountLanguageSubCode, Is.EqualTo(HNMO.Network.Packets.ClientToServer.HnmoAccountLanguage.SubCode));
        Assert.That(ArenaRules.ClientDeviceSubCode, Is.EqualTo((byte)0x71));
        Assert.That(ArenaRules.ClientDeviceSubCode, Is.EqualTo(HNMO.Network.Packets.ClientToServer.HnmoClientDevice.SubCode));
        var allowed = new[] { ArenaRules.TicketLoginSubCode, ArenaRules.ClientDeviceSubCode, ArenaRules.ArenaTravelSubCode, ArenaRules.BugReportSubCode, ArenaRules.AccountLanguageSubCode };
        for (var code = 2; code <= 0xFF; code++)
        {
            Assert.That(ArenaRules.AllowsHnmoMessage((byte)code, true), Is.EqualTo(allowed.Contains((byte)code)), $"F5 {code:X2} in the Arena");
            Assert.That(ArenaRules.AllowsHnmoMessage((byte)code, false), Is.True, $"F5 {code:X2} outside the Arena");
        }

        Assert.That(ArenaRules.AllowsHnmoMessage(0x38, true), Is.False, "the market");
    }

    /// <summary>A message the Arena drops is logged at Debug level (not silent); one it lets through isn't.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DroppedMessageIsLoggedAtDebugAsync()
    {
        var entries = new List<(LogLevel Level, string Message)>();
        var logger = new Mock<ILogger>();
        logger.Setup(l => l.IsEnabled(It.IsAny<LogLevel>())).Returns(true);
        logger.Setup(l => l.Log(It.IsAny<LogLevel>(), It.IsAny<EventId>(), It.IsAny<It.IsAnyType>(), It.IsAny<Exception?>(), It.IsAny<Func<It.IsAnyType, Exception?, string>>()))
            .Callback(new InvocationAction(i => entries.Add(((LogLevel)i.Arguments[0], i.Arguments[2].ToString()!))));
        var loggerFactory = new Mock<ILoggerFactory>();
        loggerFactory.Setup(f => f.CreateLogger(It.IsAny<string>())).Returns(logger.Object);
        var gameConfiguration = PlayerTestHelper.CreateGameConfiguration();
        var mapInitializer = new MapInitializer(gameConfiguration, NullLogger<MapInitializer>.Instance, NullDropGenerator.Instance, null);
        var gameContext = new GameContext(gameConfiguration, new InMemoryPersistenceContextProvider(), mapInitializer, loggerFactory.Object, new PlugInManager(null, new NullLoggerFactory(), null, null), NullDropGenerator.Instance, new ConfigurationChangeMediator());
        mapInitializer.PlugInManager = gameContext.PlugInManager;
        mapInitializer.PathFinderPool = gameContext.PathFinderPool;
        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        entries.Clear();

        Assert.That(ChatCommandGroupHandlerPlugIn.IsDroppedByArena(player, 0x38, true), Is.True);
        Assert.That(entries, Has.Count.EqualTo(1));
        Assert.That(entries[0].Level, Is.EqualTo(LogLevel.Debug));
        Assert.That(entries[0].Message, Does.Contain("38"));

        Assert.That(ChatCommandGroupHandlerPlugIn.IsDroppedByArena(player, ArenaRules.TicketLoginSubCode, true), Is.False);
        Assert.That(ChatCommandGroupHandlerPlugIn.IsDroppedByArena(player, 0x38, false), Is.False);
        Assert.That(entries, Has.Count.EqualTo(1));
    }

    /// <summary>Every class family (0-6) has one default arena character with a weapon and armour, level 300.</summary>
    [Test]
    public void EveryClassHasADefaultArenaCharacter()
    {
        var templates = ArenaConfiguration.DefaultTemplates();
        Assert.That(templates.Select(t => t.ClassFamily), Is.EquivalentTo(Enumerable.Range(0, 7)));
        foreach (var template in templates)
        {
            Assert.That(template.Level, Is.EqualTo(300), template.Name);
            Assert.That(template.Items.Any(i => i.Slot <= 1), Is.True, $"{template.Name} has a weapon");
            Assert.That(template.Items.Any(i => i.Slot == 3), Is.True, $"{template.Name} has armour");
            Assert.That(template.Items.Select(i => i.Slot).Distinct().Count(), Is.EqualTo(template.Items.Count), $"{template.Name}: one item per slot");
        }

        var plugIn = new ArenaPlugIn();
        Assert.That(plugIn.TemplateOf(5)?.Name, Is.EqualTo("Dark Knight"), "class 5 (Blade Knight) plays the Dark Knight's");
        Assert.That(plugIn.TemplateOf(24)?.Name, Is.EqualTo("Rage Fighter"));
    }

    /// <summary>When the Arena drops a gift box request (F5 27), it answers immediately with ArenaUnavailable so the client does not hang.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DroppedGiftBoxRequestInArenaRepliesWithArenaUnavailableAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { LoginName = "arena1" };
        var giftBoxView = Mock.Get(player.ViewPlugIns.GetPlugIn<IHnmoGiftBoxViewPlugIn>()!);

        var packet = new byte[12];
        packet[0] = 0xC1;
        packet[1] = (byte)packet.Length;
        packet[2] = 0xF5;
        packet[3] = HnmoGiftBoxRequest.SubCode;
        packet[4] = 42; // requestId = 42 (little-endian)
        packet[8] = (byte)'{';
        packet[9] = (byte)'}';

        var replied = await ChatCommandGroupHandlerPlugIn.TryReplyGiftBoxUnavailableAsync(player, packet).ConfigureAwait(false);

        Assert.That(replied, Is.True);
        giftBoxView.Verify(
            v => v.ShowGiftBoxAsync(42, It.Is<string>(j => j.Contains("\"status\":\"ArenaUnavailable\"", StringComparison.Ordinal) && j.Contains("\"letters\":[]", StringComparison.Ordinal))),
            Times.Once);

        packet[4] = 0; // requestId = 0 is ignored
        Assert.That(await ChatCommandGroupHandlerPlugIn.TryReplyGiftBoxUnavailableAsync(player, packet).ConfigureAwait(false), Is.False);
        giftBoxView.VerifyNoOtherCalls();
    }

    /// <summary>Season 6.3 publishes a player's guild membership to the shared lookup table on change and skips duplicate writes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task GuildsPlugInPublishesGuildMemberOnlyOnChangeAsync()
    {
        var previous = HNMO.Persistence.ArenaShared.Current;
        var calls = new List<(string Login, Guid? GuildId, string? GuildName)>();
        var shared = new Mock<HNMO.Persistence.IArenaShared>();
        shared.Setup(s => s.PublishGuildMember(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string?>()))
            .Callback<string, Guid?, string?>((l, id, name) => calls.Add((l, id, name)));
        HNMO.Persistence.ArenaShared.Current = shared.Object;
        try
        {
            var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
            player.Account = new HNMO.Persistence.BasicModel.Account { LoginName = "Alice" };
            var plugIn = new HNMO.GameLogic.PlugIns.Guilds.GuildsPlugIn();
            var guildA = Guid.NewGuid();

            plugIn.PublishArenaGuildMember(player, new HNMO.GameLogic.PlugIns.Guilds.GuildKey(guildA, "Legends"));
            plugIn.PublishArenaGuildMember(player, new HNMO.GameLogic.PlugIns.Guilds.GuildKey(guildA, "Legends"));
            plugIn.PublishArenaGuildMember(player, null);

            Assert.That(calls, Is.EqualTo(new (string, Guid?, string?)[]
            {
                ("Alice", guildA, "Legends"),
                ("Alice", null, null),
            }));
        }
        finally
        {
            HNMO.Persistence.ArenaShared.Current = previous;
        }
    }
}
