// <copyright file="OutdatedInteractionsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Party;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.NPC;
using HNMO.GameLogic.Views.Party;
using Moq;

/// <summary>
/// Tests that what is left to do for an earlier dialog or party request has no effect on a newer one, nor on a player
/// who died in the meantime.
/// </summary>
[TestFixture]
public class OutdatedInteractionsTest
{
    /// <summary>A merchant which is closed and opened again at once shows its window one time only.</summary>
    [Test]
    public async ValueTask ReopenedMerchantIsShownOnceAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var npc = CreateNpc(NpcWindow.Merchant, isMerchant: true);
        var action = new TalkNpcAction();

        var first = action.TalkToNpcAsync(player, npc).AsTask();
        await new CloseNpcDialogAction().CloseNpcDialogAsync(player).ConfigureAwait(false);
        var second = action.TalkToNpcAsync(player, npc).AsTask();
        await Task.WhenAll(first, second).ConfigureAwait(false);

        ViewOf<IOpenNpcWindowPlugIn>(player).Verify(p => p.OpenNpcWindowAsync(NpcWindow.Merchant), Times.Once);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.NpcDialogOpened));
    }

    /// <summary>A death in the middle of the talk stays a death.</summary>
    /// <param name="window">The window of the NPC.</param>
    [TestCase(NpcWindow.LegacyQuest)]
    [TestCase(NpcWindow.GuildMaster)]
    public async ValueTask DeathDuringTheTalkStaysAsync(NpcWindow window)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        ViewOf<IShowMessageOfObjectPlugIn>(player)
            .Setup(p => p.ShowMessageOfObjectAsync(It.IsAny<string>(), It.IsAny<IIdentifiable>()))
            .Returns(() => player.KillInstantlyAsync());

        await new TalkNpcAction().TalkToNpcAsync(player, CreateNpc(window)).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.IsAlive, Is.False, "test setup");
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Dead));
            Assert.That(player.OpenedNpc, Is.Null);
        });
    }

    /// <summary>After a death while a crafting dialog opens, no backup is left which would undo later gains.</summary>
    [Test]
    public async ValueTask DeathWhileCraftingDialogOpensLeavesNoBackupAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        ViewOf<IOpenNpcWindowPlugIn>(player)
            .Setup(p => p.OpenNpcWindowAsync(It.IsAny<NpcWindow>()))
            .Returns(() => player.KillInstantlyAsync());

        await new TalkNpcAction().TalkToNpcAsync(player, CreateNpc(NpcWindow.ChaosMachine, hasCrafting: true)).ConfigureAwait(false);

        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.Dead), "test setup");
        Assert.That(player.BackupInventory, Is.Null);
    }

    /// <summary>An item which was left in the crafting dialog isn't lost by a disconnect after it is opened again.</summary>
    /// <param name="isInventoryFull">If set to <c>true</c>, the inventory has no space for it.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async ValueTask LeftItemSurvivesReopeningAndDisconnectAsync(bool isInventoryFull)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var npc = CreateNpc(NpcWindow.ChaosMachine, hasCrafting: true);
        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);
        var item = CreateItem();
        var filling = new List<Item>();
        var storage = player.TemporaryStorage!;
        Assert.That(await storage.AddItemAsync(item).ConfigureAwait(false), Is.True, "test setup");
        for (var filler = CreateItem(); isInventoryFull && await player.Inventory!.AddItemAsync(filler).ConfigureAwait(false); filler = CreateItem())
        {
            filling.Add(filler);
        }

        await new CloseNpcDialogAction().CloseNpcDialogAsync(player).ConfigureAwait(false);
        await new TalkNpcAction().TalkToNpcAsync(player, npc).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.NpcDialogOpened), "test setup");
        if (filling.Count > 0)
        {
            await player.Inventory!.RemoveItemAsync(filling[0]).ConfigureAwait(false);
        }

        var inventory = player.Inventory!.ItemStorage;
        await player.RemoveFromGameAsync().ConfigureAwait(false);

        Assert.That(inventory.Items.Count(i => ReferenceEquals(i, item)), Is.EqualTo(1));
    }

    /// <summary>A map change ends an open invitation, so that the player can be invited again.</summary>
    [Test]
    public async ValueTask MapChangeEndsInvitationAsync()
    {
        var (player, requester) = await CreatePlayersAsync().ConfigureAwait(false);
        await new PartyRequestAction().HandlePartyRequestAsync(requester, player).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.PartyRequest), "test setup");

        await player.WarpToAsync(new ExitGate { Map = player.CurrentMap!.Definition, X1 = 100, X2 = 100, Y1 = 100, Y2 = 100 }).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.ChangingMap));
        await player.ClientReadyAfterMapChangeAsync().ConfigureAwait(false);

        Assert.That(player.LastPartyRequester, Is.Null);
        await new PartyRequestAction().HandlePartyRequestAsync(requester, player).ConfigureAwait(false);
        Assert.That(player.LastPartyRequester, Is.SameAs(requester));
    }

    /// <summary>The dialog of an older client, which doesn't change the state of the player, ends with the death, too.</summary>
    [Test]
    public async ValueTask DialogOfOlderClientEndsAtDeathAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        await new TalkNpcAction075().TalkToNpcAsync(player, CreateNpc(NpcWindow.Merchant, isMerchant: true)).ConfigureAwait(false);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld), "test setup");
        Assert.That(player.OpenedNpc, Is.Not.Null, "test setup");

        await player.KillInstantlyAsync().ConfigureAwait(false);

        Assert.That(player.OpenedNpc, Is.Null);
        await new TalkNpcAction075().TalkToNpcAsync(player, CreateNpc(NpcWindow.Merchant, isMerchant: true)).ConfigureAwait(false);
        Assert.That(player.OpenedNpc, Is.Null, "a dead player can't open one");
    }

    /// <summary>A player who died after the invitation doesn't get into a party by the answer.</summary>
    [Test]
    public async ValueTask InvitationOfDeadPlayerIsVoidAsync()
    {
        var (player, requester) = await CreatePlayersAsync().ConfigureAwait(false);
        await new PartyRequestAction().HandlePartyRequestAsync(requester, player).ConfigureAwait(false);
        await requester.KillInstantlyAsync().ConfigureAwait(false);

        await new PartyResponseAction().HandleResponseAsync(player, player.LastPartyRequestDetails.RequesterId, true).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(player.Party, Is.Null);
            Assert.That(player.LastPartyRequester, Is.Null);
            Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.EnteredWorld));
        });
    }

    /// <summary>A second invitation doesn't replace the open one, and the end of an earlier one doesn't end it.</summary>
    [Test]
    public async ValueTask EarlierInvitationDoesNotEndTheOpenOneAsync()
    {
        var (player, requester) = await CreatePlayersAsync().ConfigureAwait(false);
        var earlier = await PlayerTestHelper.CreatePlayerAsync(player.GameContext).ConfigureAwait(false);
        await new PartyRequestAction().HandlePartyRequestAsync(requester, player).ConfigureAwait(false);

        Assert.That(await player.TryBeginPartyRequestAsync(earlier).ConfigureAwait(false), Is.False);
        Assert.That(await player.TryEndPartyRequestAsync(earlier).ConfigureAwait(false), Is.Null);
        Assert.That(player.PlayerState.CurrentState, Is.EqualTo(PlayerState.PartyRequest));

        await new PartyResponseAction().HandleResponseAsync(player, player.LastPartyRequestDetails.RequesterId, true).ConfigureAwait(false);
        Assert.That(player.Party?.PartyMaster, Is.SameAs(requester));
        ViewOf<IShowPartyRequestPlugIn>(player).Verify(p => p.ShowPartyRequestAsync(It.IsAny<IPartyMember>()), Times.Once);
    }

    /// <summary>
    /// A player who doesn't answer an invitation can be invited by someone else after a minute. The late answer to the
    /// first invitation then doesn't count for the second one.
    /// </summary>
    [Test]
    public async ValueTask UnansweredInvitationIsReplacedAfterAWhileAsync()
    {
        var (player, first) = await CreatePlayersAsync().ConfigureAwait(false);
        var second = await PlayerTestHelper.CreatePlayerAsync(player.GameContext).ConfigureAwait(false);
        (first.Id, second.Id) = (0x201, 0x202);
        var action = new PartyRequestAction();
        await action.HandlePartyRequestAsync(first, player).ConfigureAwait(false);
        await action.HandlePartyRequestAsync(second, player).ConfigureAwait(false);
        Assert.That(player.LastPartyRequester, Is.SameAs(first), "The first one still waits for the answer.");

        player.LastPartyRequestDetails = (DateTime.UtcNow - PartyRequestAction.AnswerTimeLimit, first.Id);
        await action.HandlePartyRequestAsync(second, player).ConfigureAwait(false);
        Assert.That(player.LastPartyRequester, Is.SameAs(second));
        ViewOf<IShowPartyRequestPlugIn>(player).Verify(p => p.ShowPartyRequestAsync(second), Times.Once);

        await new PartyResponseAction().HandleResponseAsync(player, first.Id, true).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(player.Party, Is.Null, "The late answer was for the first invitation.");
            Assert.That(player.LastPartyRequester, Is.SameAs(second));
        });

        await new PartyResponseAction().HandleResponseAsync(player, second.Id, true).ConfigureAwait(false);
        Assert.That(player.Party?.PartyMaster, Is.SameAs(second));
    }

    private static async ValueTask<(Player Player, Player Requester)> CreatePlayersAsync()
    {
        var gameContext = GameContextTestHelper.CreateGameContext();
        return (await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false),
            await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false));
    }

    private static Mock<T> ViewOf<T>(Player player)
        where T : class, IViewPlugIn => Mock.Get(player.ViewPlugIns.GetPlugIn<T>()!);

    private static Item CreateItem() => new() { Definition = new ItemDefinition { Width = 1, Height = 1, IsActive = true } };

    private static NonPlayerCharacter CreateNpc(NpcWindow window, bool hasCrafting = false, bool isMerchant = false)
    {
        var definition = new Mock<MonsterDefinition>();
        definition.SetupAllProperties();
        definition.Setup(d => d.ItemCraftings).Returns(hasCrafting ? new List<ItemCrafting> { new() } : new List<ItemCrafting>());
        definition.Setup(d => d.Quests).Returns(new List<QuestDefinition>());
        definition.Object.NpcWindow = window;
        if (isMerchant)
        {
            var store = new Mock<ItemStorage>();
            store.SetupAllProperties();
            store.Setup(s => s.Items).Returns(new List<Item> { CreateItem() });
            definition.Setup(d => d.MerchantStore).Returns(store.Object);
        }

        return new NonPlayerCharacter(null!, definition.Object, null!);
    }
}
