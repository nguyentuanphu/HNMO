// <copyright file="NpcTalkPlugInBaseTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using Moq;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Resets;
using HNMO.GameLogic.Views;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests for the <see cref="NpcTalkPlugInBase"/>.
/// </summary>
[TestFixture]
public class NpcTalkPlugInBaseTest
{
    private const short ConfiguredNpcNumber = 233;

    /// <summary>
    /// Tests that a plugin without a configured NPC doesn't handle its default NPC.
    /// </summary>
    [Test]
    public async ValueTask PlugInWithoutConfiguredNpcHandlesNothingAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var plugIn = new GatekeeperNpcPlugin();
        var eventArgs = new NpcTalkEventArgs();

        await plugIn.PlayerTalksToNpcAsync(player, CreateNpc(player, plugIn.DefaultNpcNumber), eventArgs).ConfigureAwait(false);

        Assert.That(eventArgs.HasBeenHandled, Is.False);
    }

    /// <summary>
    /// Tests that the plugins handle their configured NPC and ignore their default NPC.
    /// </summary>
    /// <param name="plugInType">The type of the plugin.</param>
    [TestCase(typeof(GatekeeperNpcPlugin))]
    [TestCase(typeof(ResetCharacterNpcPlugin))]
    [TestCase(typeof(WerewolfQuarrelNpcPlugin))]
    public async ValueTask PlugInHandlesConfiguredNpcAsync(Type plugInType)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var plugIn = (NpcTalkPlugInBase)Activator.CreateInstance(plugInType)!;
        plugIn.Configuration = new NpcTalkPlugInConfiguration { Npc = new MonsterDefinition { Number = ConfiguredNpcNumber } };
        var defaultArgs = new NpcTalkEventArgs();
        var configuredArgs = new NpcTalkEventArgs();

        await plugIn.PlayerTalksToNpcAsync(player, CreateNpc(player, plugIn.DefaultNpcNumber), defaultArgs).ConfigureAwait(false);
        await plugIn.PlayerTalksToNpcAsync(player, CreateNpc(player, ConfiguredNpcNumber), configuredArgs).ConfigureAwait(false);

        Assert.That(defaultArgs.HasBeenHandled, Is.False);
        Assert.That(configuredArgs.HasBeenHandled, Is.True);
    }

    /// <summary>
    /// Tests that <see cref="NpcTalkPlugInExtensions.IsNpcOf{TPlugIn}"/> recognizes the configured NPC of an active plugin.
    /// </summary>
    [Test]
    public async ValueTask IsNpcOfRecognizesConfiguredNpcOfActivePlugInAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var plugIn = new GatekeeperNpcPlugin
        {
            Configuration = new NpcTalkPlugInConfiguration { Npc = new MonsterDefinition { Number = ConfiguredNpcNumber } },
        };

        Assert.That(CreateNpc(player, ConfiguredNpcNumber).IsNpcOf<GatekeeperNpcPlugin>(player.GameContext), Is.False, "The plugin isn't active yet.");

        player.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerTalkToNpcPlugIn>(plugIn);

        Assert.That(CreateNpc(player, ConfiguredNpcNumber).IsNpcOf<GatekeeperNpcPlugin>(player.GameContext), Is.True);
        Assert.That(CreateNpc(player, plugIn.DefaultNpcNumber).IsNpcOf<GatekeeperNpcPlugin>(player.GameContext), Is.False);
        Assert.That(CreateNpc(player, ConfiguredNpcNumber).IsNpcOf<ResetCharacterNpcPlugin>(player.GameContext), Is.False);
        Assert.That(((NonPlayerCharacter?)null).IsNpcOf<GatekeeperNpcPlugin>(player.GameContext), Is.False);
    }

    /// <summary>
    /// Tests that the default configuration references the monster with the default NPC number of the plugin.
    /// </summary>
    [Test]
    public void DefaultConfigurationReferencesDefaultNpc()
    {
        var plugIn = new GatekeeperNpcPlugin();
        var gatekeeper = new MonsterDefinition { Number = plugIn.DefaultNpcNumber };
        var gameConfiguration = new Mock<GameConfiguration>();
        gameConfiguration.Setup(c => c.Monsters).Returns(new List<MonsterDefinition> { new() { Number = ConfiguredNpcNumber }, gatekeeper });

        var configuration = plugIn.CreateDefaultConfig(gameConfiguration.Object);

        Assert.That(configuration.Npc, Is.SameAs(gatekeeper));
    }

    /// <summary>
    /// Tests that talking to Werewolf Quarrel (407) with <see cref="WerewolfQuarrelNpcPlugin"/> active
    /// suppresses the "not implemented yet" message and keeps dialog open so <see cref="EnterBarracksOfBalgassAction"/>
    /// enters the Barracks and deducts 3,000,000 Zen once.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async ValueTask TalkingToWerewolfQuarrelSuppressesNotImplementedAndAllowsBarracksEntryAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var werewolfDef = new BasicModel.MonsterDefinition { Number = WerewolfQuarrelNpcPlugin.WerewolfQuarrelNumber, Designation = "Werewolf Quarrel", NpcWindow = NpcWindow.Undefined };
        player.GameContext.Configuration.Monsters.Add(werewolfDef);
        var barracks = new BasicModel.GameMapDefinition { Number = 41, Name = "Barracks of Balgass", TerrainData = new byte[ushort.MaxValue + 3] };
        barracks.SafezoneMap = barracks;
        barracks.ExitGates.Add(new BasicModel.ExitGate { Map = barracks, X1 = 29, Y1 = 79, X2 = 31, Y2 = 81, IsSpawnGate = true });
        player.GameContext.Configuration.Maps.Add(barracks);

        var plugIn = new WerewolfQuarrelNpcPlugin();
        plugIn.Configuration = plugIn.CreateDefaultConfig(player.GameContext.Configuration);
        player.GameContext.PlugInManager.RegisterPlugInAtPlugInPoint<IPlayerTalkToNpcPlugIn>(plugIn);

        var questState = new BasicModel.CharacterQuestState
        {
            Group = 0,
            ActiveQuest = new BasicModel.QuestDefinition { Group = 0, Number = 5, Name = "Infiltrate The Barracks of Balgass" },
        };
        player.SelectedCharacter!.QuestStates.Add(questState);
        player.SelectedCharacter.Inventory!.Money = 5_000_000;

        var messages = new List<string>();
        Mock.Get(player.ViewPlugIns.GetPlugIn<IShowMessagePlugIn>()!)
            .Setup(v => v.ShowMessageAsync(It.IsAny<string>(), It.IsAny<HNMO.Interfaces.MessageType>()))
            .Callback((string text, HNMO.Interfaces.MessageType _) => messages.Add(text))
            .Returns(ValueTask.CompletedTask);

        var npc = new NonPlayerCharacter(new MonsterSpawnArea(), werewolfDef, player.CurrentMap!);
        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);

        Assert.That(messages, Is.Empty, "Werewolf Quarrel must not emit 'Talking to this NPC (407, ...) is not implemented yet.'");
        Assert.That(player.OpenedNpc, Is.SameAs(npc));
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.NpcDialogOpened));

        await new EnterBarracksOfBalgassAction().TryEnterQuestMapAsync(player).ConfigureAwait(false);

        Assert.That(player.SelectedCharacter.CurrentMap!.Number, Is.EqualTo(41));
        Assert.That(player.Money, Is.EqualTo(2_000_000));
    }

    /// <summary>
    /// Tests that <see cref="WerewolfQuarrelNpcPlugin"/> creates a null NPC config without failing when Classic 0.97d omits NPC 407.
    /// </summary>
    [Test]
    public async ValueTask WerewolfQuarrelDefaultConfigIsHarmlessWithoutNpc407Async()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var plugIn = new WerewolfQuarrelNpcPlugin();
        plugIn.Configuration = plugIn.CreateDefaultConfig(player.GameContext.Configuration);

        Assert.That(plugIn.Configuration.Npc, Is.Null);
        var args = new NpcTalkEventArgs();
        await plugIn.PlayerTalksToNpcAsync(player, CreateNpc(player, 407), args).ConfigureAwait(false);
        Assert.That(args.HasBeenHandled, Is.False);
    }

    private static NonPlayerCharacter CreateNpc(Player player, short number)
    {
        return new Mock<NonPlayerCharacter>(new MonsterSpawnArea(), new MonsterDefinition { Number = number }, player.CurrentMap!).Object;
    }
}
