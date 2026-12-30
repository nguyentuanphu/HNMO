// <copyright file="Batch53TalkNpcStaleDialogTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.Tests.Actions;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Regression tests for stale NPC dialog auto-close in <see cref="TalkNpcAction"/>.</summary>
[TestFixture]
internal sealed class Batch53TalkNpcStaleDialogTests : ActionTestBase
{
    /// <summary>Every NPC window type auto-closes cleanly when talking to another NPC or the same NPC again.</summary>
    /// <param name="firstWindow">The initially opened window.</param>
    /// <param name="sameNpc">Whether to talk to the same NPC instance again.</param>
    [TestCase(NpcWindow.VaultStorage, false)]
    [TestCase(NpcWindow.VaultStorage, true)]
    [TestCase(NpcWindow.NpcDialog, false)]
    [TestCase(NpcWindow.NpcDialog, true)]
    [TestCase(NpcWindow.LegacyQuest, false)]
    [TestCase(NpcWindow.LegacyQuest, true)]
    [TestCase(NpcWindow.GuildMaster, false)]
    [TestCase(NpcWindow.GuildMaster, true)]
    [TestCase(NpcWindow.Merchant, false)]
    [TestCase(NpcWindow.Merchant, true)]
    [TestCase(NpcWindow.ChaosMachine, false)]
    [TestCase(NpcWindow.ChaosMachine, true)]
    public async Task OpenWindow_ThenTalkToSameOrOtherNpc_SucceedsCleanly(NpcWindow firstWindow, bool sameNpc)
    {
        var first = this.CreateNpc(firstWindow, number: 10);
        var talk = new TalkNpcAction();
        await talk.TalkToNpcAsync(this.Player, first).ConfigureAwait(false);
        Assert.That(this.Player.OpenedNpc, Is.SameAs(first));
        Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.NpcDialogOpened));

        var second = sameNpc ? first : this.CreateNpc(NpcWindow.Merchant, number: 20);
        await talk.TalkToNpcAsync(this.Player, second).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.Player.OpenedNpc, Is.SameAs(second));
            Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.NpcDialogOpened));
            if (second.Definition.NpcWindow != NpcWindow.VaultStorage)
            {
                Assert.That(this.Player.Vault, Is.Null);
            }

            if (!NpcWindows.IsCrafting(second.Definition.NpcWindow))
            {
                Assert.That(this.Player.BackupInventory, Is.Null);
            }
        });
    }

    /// <summary>Talking to a Merchant while an item sits in Chaos Machine returns the item to inventory exactly once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChaosMachineWithItem_ThenTalkToMerchant_ReturnsItemOnce()
    {
        var talk = new TalkNpcAction();
        var chaos = this.CreateNpc(NpcWindow.ChaosMachine, number: 238);
        var merchant = this.CreateNpc(NpcWindow.Merchant, number: 250);
        var item = await this.AddAsync(Bag, this.Kind()).ConfigureAwait(false);

        await talk.TalkToNpcAsync(this.Player, chaos).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(this.Player, Bag, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        Assert.That(this.Player.TemporaryStorage!.Items, Is.EqualTo(new Item[] { item }));
        Assert.That(this.Player.Inventory!.Items, Is.Empty);

        await talk.TalkToNpcAsync(this.Player, merchant).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.Player.OpenedNpc, Is.SameAs(merchant));
            Assert.That(this.Player.TemporaryStorage.Items, Is.Empty);
            Assert.That(this.Player.SelectedCharacter!.Inventory!.Items, Is.EqualTo(new Item[] { item }));
            Assert.That(item.ItemSlot, Is.EqualTo(Bag));
            Assert.That(this.Player.BackupInventory, Is.Null);
        });
    }

    /// <summary>A desynced stale OpenedNpc while already in EnteredWorld is also cleaned up when talking to another NPC.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StaleOpenedNpcInEnteredWorld_ReturnsCraftingItemAndOpensNewDialog()
    {
        var talk = new TalkNpcAction();
        var chaos = this.CreateNpc(NpcWindow.ChaosMachine, number: 238);
        var merchant = this.CreateNpc(NpcWindow.Merchant, number: 250);
        var item = await this.AddAsync(Bag, this.Kind()).ConfigureAwait(false);

        await talk.TalkToNpcAsync(this.Player, chaos).ConfigureAwait(false);
        await new MoveItemAction().MoveItemAsync(this.Player, Bag, Storages.Inventory, 0, Storages.ChaosMachine).ConfigureAwait(false);
        await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(this.Player.OpenedNpc, Is.SameAs(chaos));

        await talk.TalkToNpcAsync(this.Player, merchant).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.Player.OpenedNpc, Is.SameAs(merchant));
            Assert.That(this.Player.TemporaryStorage!.Items, Is.Empty);
            Assert.That(this.Player.SelectedCharacter!.Inventory!.Items, Is.EqualTo(new Item[] { item }));
            Assert.That(this.Player.BackupInventory, Is.Null);
        });
    }

    /// <summary>Talking to an NPC during an active Trade remains strictly refused.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TalkToNpc_DuringActiveTrade_IsStrictlyRefused()
    {
        var merchant = this.CreateNpc(NpcWindow.Merchant, number: 250);
        Assert.That(await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.TradeRequested).ConfigureAwait(false), Is.True);
        Assert.That(await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.TradeOpened).ConfigureAwait(false), Is.True);

        await new TalkNpcAction().TalkToNpcAsync(this.Player, merchant).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.Player.OpenedNpc, Is.Null);
            Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.TradeOpened));
        });
    }

    /// <summary>Rejected talk attempts (out of range, outlaw, wrong realm/window) leave an existing open dialog intact.</summary>
    /// <param name="reason">The rejection reason.</param>
    /// <returns>The task.</returns>
    [TestCase("out of range")]
    [TestCase("outlaw")]
    [TestCase("window")]
    public async Task RejectedTalk_LeavesExistingOpenDialogIntact(string reason)
    {
        var talk = new TalkNpcAction();
        var openNpc = this.CreateNpc(NpcWindow.NpcDialog, number: 10);
        await talk.TalkToNpcAsync(this.Player, openNpc).ConfigureAwait(false);
        Assert.That(this.Player.OpenedNpc, Is.SameAs(openNpc));

        var rejectedNpc = reason == "out of range"
            ? this.CreateNpc(NpcWindow.Merchant, number: 20, x: 130)
            : this.CreateNpc(NpcWindow.Merchant, number: 20);
        if (reason == "outlaw")
        {
            this.Player.SelectedCharacter!.State = HeroState.PlayerKiller1stStage;
        }
        else if (reason == "window")
        {
            this.Restrictions.MissingWindows.Add(NpcWindow.Merchant);
        }

        await talk.TalkToNpcAsync(this.Player, rejectedNpc).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(this.Player.OpenedNpc, Is.SameAs(openNpc));
            Assert.That(this.Player.PlayerState.CurrentState, Is.EqualTo(PlayerState.NpcDialogOpened));
        });
    }

    private NonPlayerCharacter CreateNpc(NpcWindow window, short number, byte x = 101)
    {
        var npc = this.Npc(window, number, x);
        if (NpcWindows.IsStore(window))
        {
            npc.Definition.MerchantStore = new Model.ItemStorage();
            npc.Definition.MerchantStore.Items.Add(new Model.Item());
        }

        return npc;
    }
}
