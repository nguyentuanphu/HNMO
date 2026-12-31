// <copyright file="NpcDialogTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Actions;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Tests.Players;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for talking to NPCs.</summary>
[TestFixture]
internal class NpcDialogTests : ActionTestBase
{
    /// <summary>Forgets the plug-ins.</summary>
    [SetUp]
    public void SetUp() => TalkPlugIn.OnTalk = null;

    /// <summary>A merchant shows what it sells.</summary>
    /// <param name="window">Its window.</param>
    [TestCase(NpcWindow.Merchant)]
    [TestCase(NpcWindow.Merchant1)]
    public async Task MerchantAsync(NpcWindow window)
    {
        var npc = this.Npc(window);
        npc.Definition.MerchantStore = new Model.ItemStorage();
        npc.Definition.MerchantStore.Items.Add(new Model.Item());
        await this.TalkToAsync(npc).ConfigureAwait(false);
        this.AssertOpen(npc);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { $"window {window}", "store Normal 1" }));
        await this.CloseAsync().ConfigureAwait(false);
        this.AssertClosed();
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "closed 7" }));
        await this.CloseAsync().ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.Empty);
    }

    /// <summary>Without anything to sell or to say, the dialog ends at once.</summary>
    /// <param name="window">The window.</param>
    [TestCase(NpcWindow.Merchant)]
    [TestCase(NpcWindow.Undefined)]
    public async Task NothingToShowAsync(NpcWindow window)
    {
        var npc = this.Npc(window);
        await this.TalkToAsync(npc).ConfigureAwait(false);
        this.AssertClosed();
        var text = window == NpcWindow.Merchant ? PlayerMessage.NpcIsNotMerchant : string.Format(null, PlayerMessage.TalkingNotImplementedFormat, npc.Definition.Number, "Smith");
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { $"BlueNormal: {text}" }));
    }

    /// <summary>The vault is only there while the player talks to its keeper.</summary>
    [Test]
    public async Task VaultAsync()
    {
        await this.TalkToAsync(this.Npc(NpcWindow.VaultStorage)).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "vault" }));
        Assert.That(this.Player.Vault, Is.Not.Null);
        await this.CloseAsync().ConfigureAwait(false);
        Assert.That(this.Player.Vault, Is.Null);
    }

    /// <summary>The realm refuses opening the vault; a locked session still opens the vault NPC so the PIN prompt can be shown.</summary>
    /// <param name="isLocked">Whether it's the lock.</param>
    [Test]
    public async Task RefusedVaultAsync([Values] bool isLocked)
    {
        (isLocked ? this.Restrictions.Locked : this.Restrictions.Refused).Add(RestrictedAction.Vault);
        await this.TalkToAsync(this.Npc(NpcWindow.VaultStorage)).ConfigureAwait(false);
        if (isLocked)
        {
            Assert.That(this.Player.Vault, Is.Not.Null);
            Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "vault" }));
            await this.CloseAsync().ConfigureAwait(false);
            Assert.That(this.Player.Vault, Is.Null);
        }
        else
        {
            this.AssertClosed();
            Assert.That(this.Player.Vault, Is.Null);
            Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "BlueNormal: realm" }));
        }
    }

    /// <summary>Whoever works on items could lose them, so the state before is kept while the window is open.</summary>
    /// <param name="window">The window.</param>
    /// <param name="hasBackup">Whether items are put into it.</param>
    [TestCase(NpcWindow.ChaosMachine, true)]
    [TestCase(NpcWindow.PetTrainer, true)]
    [TestCase(NpcWindow.ElphisRefinery, true)]
    [TestCase(NpcWindow.RefineStoneMaking, true)]
    [TestCase(NpcWindow.RemoveJohOption, true)]
    [TestCase(NpcWindow.Lahap, false)]
    [TestCase(NpcWindow.NpcDialog, false)]
    public async Task BackupAsync(NpcWindow window, bool hasBackup)
    {
        await this.TalkToAsync(this.Npc(window)).ConfigureAwait(false);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { $"window {window}" }));
        Assert.That(this.Player.BackupInventory is not null, Is.EqualTo(hasBackup));
        await this.CloseDialogWithClockAsync().ConfigureAwait(false);
        Assert.That(this.Player.BackupInventory, Is.Null);
    }

    /// <summary>Two windows have their own views.</summary>
    /// <param name="window">The window.</param>
    /// <param name="view">What is shown.</param>
    [TestCase(NpcWindow.LegacyQuest, "legacy quest")]
    [TestCase(NpcWindow.GuildMaster, "guild master")]
    public async Task OwnViewAsync(NpcWindow window, string view)
    {
        var npc = this.Npc(window);
        await this.TalkToAsync(npc).ConfigureAwait(false);
        this.AssertOpen(npc);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { view }));
    }

    /// <summary>Items which were left with an NPC return to the bag immediately when the dialog closes.</summary>
    [Test]
    public async Task ItemsLeftBehindAsync()
    {
        await this.TalkAsync(NpcWindow.ChaosMachine).ConfigureAwait(false);
        var item = await this.AddAsync(3, storage: this.Player.TemporaryStorage).ConfigureAwait(false);
        var stored = this.Player.SelectedCharacter!.Inventory!;
        await this.CloseDialogWithClockAsync().ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(this.Player.TemporaryStorage!.Items, Is.Empty);
            Assert.That((stored.Items.Single(), item.ItemSlot), Is.EqualTo(((Item)item, Bag)));
        });
    }

    /// <summary>First class outlaws and worse aren't served by those who sell, store or craft.</summary>
    /// <param name="state">The state of the character.</param>
    /// <param name="window">The window.</param>
    /// <param name="isServed">Whether it's served.</param>
    [TestCase(HeroState.PlayerKiller1stStage, NpcWindow.Merchant, false)]
    [TestCase(HeroState.PlayerKiller2ndStage, NpcWindow.VaultStorage, false)]
    [TestCase(HeroState.PlayerKiller1stStage, NpcWindow.ChaosMachine, false)]
    [TestCase(HeroState.PlayerKiller2ndStage, NpcWindow.NpcDialog, true)]
    [TestCase(HeroState.PlayerKillWarning, NpcWindow.VaultStorage, true)]
    public async Task OutlawAsync(HeroState state, NpcWindow window, bool isServed)
    {
        this.Player.SelectedCharacter!.State = state;
        await this.TalkToAsync(this.Npc(window)).ConfigureAwait(false);
        Assert.That(this.Player.OpenedNpc is not null, Is.EqualTo(isServed));
        if (!isServed)
        {
            this.AssertClosed();
            Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { $"BlueNormal: {PlayerMessage.PlayerKillersCantUseNpcShops}" }));
        }
    }

    /// <summary>Nothing happens if the player can't talk to the NPC now.</summary>
    /// <param name="reason">Why not.</param>
    [TestCase("far")]
    [TestCase("map")]
    [TestCase("busy")]
    [TestCase("dead")]
    [TestCase("window")]
    public async Task ImpossibleAsync(string reason)
    {
        var npc = this.Npc(NpcWindow.NpcDialog, x: reason == "far" ? (byte)113 : (byte)112);
        switch (reason)
        {
            case "map":
                npc = new(new Model.MonsterSpawnArea(), npc.Definition, this.World.SecondMap) { Position = npc.Position };
                break;
            case "busy":
                await this.Player.PlayerState.TryAdvanceToAsync(PlayerState.PartyRequest).ConfigureAwait(false);
                break;
            case "dead":
                await this.Player.TakeHitAsync(new(new HitInfo(500, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
                break;
            case "window":
                this.Restrictions.MissingWindows.Add(NpcWindow.NpcDialog);
                break;
        }

        this.Views.TakeLog();
        await this.TalkToAsync(npc).ConfigureAwait(false);
        Assert.That((this.Player.OpenedNpc, this.Views.TakeLog().Count(x => x.StartsWith("window", StringComparison.Ordinal))), Is.EqualTo(((NonPlayerCharacter?)null, 0)));
        Assert.That(this.Player.PlayerState.CurrentState, Is.Not.EqualTo(PlayerState.NpcDialogOpened));
    }

    /// <summary>Talking to a second NPC auto-closes the previously opened dialog and opens the new one.</summary>
    [Test]
    public async Task OneAfterTheOtherAsync()
    {
        await this.TalkAsync(NpcWindow.NpcDialog).ConfigureAwait(false);
        var second = this.Npc(NpcWindow.ChaosMachine);
        await this.TalkToAsync(second).ConfigureAwait(false);
        this.AssertOpen(second);
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { $"window {NpcWindow.ChaosMachine}" }));
    }

    /// <summary>Plug-ins hear of the talk first. One of them can answer, and then decides whether the dialog stays.</summary>
    /// <param name="isHandled">Whether it answers.</param>
    /// <param name="staysOpen">Whether the dialog stays open.</param>
    [Test]
    public async Task PlugInsAsync([Values] bool isHandled, [Values] bool staysOpen)
    {
        var order = new List<string>();
        this.World.PlugInManager.RegisterPlugIn<INpcTalkStartedPlugIn, TalkPlugIn>();
        this.World.PlugInManager.RegisterPlugIn<IPlayerTalkToNpcPlugIn, TalkPlugIn>();
        var npc = this.Npc(NpcWindow.NpcDialog);
        TalkPlugIn.OnTalk = (talking, args) =>
        {
            this.AssertOpen(npc);
            Assert.That(talking, Is.SameAs(npc));
            order.Add(args is null ? "started" : "talk");
            if (args is not null)
            {
                (args.HasBeenHandled, args.LeavesDialogOpen) = (isHandled, staysOpen);
            }
        };
        await this.TalkToAsync(npc).ConfigureAwait(false);
        Assert.That(order, Is.EqualTo(new[] { "started", "talk" }));
        Assert.That(this.Views.TakeLog(), Has.Length.EqualTo(isHandled ? 0 : 1));
        if (isHandled && !staysOpen)
        {
            this.AssertClosed();
        }
        else
        {
            this.AssertOpen(npc);
        }
    }

    /// <summary>If a plug-in closes the dialog, no window opens.</summary>
    [Test]
    public async Task ClosedByPlugInAsync()
    {
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<INpcTalkStartedPlugIn>(new ClosingPlugIn());
        await this.TalkToAsync(this.Npc(NpcWindow.NpcDialog)).ConfigureAwait(false);
        this.AssertClosed();
        Assert.That(this.Views.TakeLog(), Is.EqualTo(new[] { "closed 7" }));
    }

    /// <summary>After any crafting NPC dialog closes, the player is saved a second later, if it's still there.</summary>
    /// <param name="number">The number of the NPC.</param>
    /// <param name="hasLeft">Whether the player leaves meanwhile.</param>
    /// <param name="isSaved">Whether it's saved because of the NPC.</param>
    [TestCase(238, false, true)]
    [TestCase(238, true, false)]
    [TestCase(237, false, true)]
    public async Task SaveAfterCraftingAsync(short number, bool hasLeft, bool isSaved)
    {
        await this.TalkToAsync(this.Npc(NpcWindow.ChaosMachine, number)).ConfigureAwait(false);
        var character = this.Player.SelectedCharacter!;
        var closing = this.CloseAsync();
        this.AssertClosed();
        Assert.That(closing.IsCompleted, Is.False);
        if (hasLeft)
        {
            await this.Player.RemoveFromGameAsync().ConfigureAwait(false);
        }

        character.PositionX = 1;
        this.World.Clock.Advance(999);
        Assert.That(character.PositionX, Is.EqualTo(1));
        this.World.Clock.Advance(1);
        await closing.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        Assert.That(character.PositionX, Is.EqualTo(isSaved ? 100 : 1));
    }

    /// <summary>Whoever is brought away or dies doesn't talk any more.</summary>
    /// <param name="how">What happens.</param>
    [TestCase("warp")]
    [TestCase("die")]
    [TestCase("leave")]
    public async Task InterruptedAsync(string how)
    {
        await this.TalkAsync(NpcWindow.VaultStorage).ConfigureAwait(false);
        switch (how)
        {
            case "warp":
                Assert.That(await this.Player.WarpToAsync(PlayerWorld.Gate(this.World.SecondMap, 20, 20, 20, 20)).ConfigureAwait(false), Is.True);
                break;
            case "die":
                await this.Player.TakeHitAsync(new(new HitInfo(500, 0, default)), TestCombatant.Monster()).ConfigureAwait(false);
                break;
            default:
                await this.Player.RemoveFromGameAsync().ConfigureAwait(false);
                break;
        }

        Assert.That(() => (this.Player.OpenedNpc, this.Player.Vault), Is.EqualTo(((NonPlayerCharacter?)null, (IStorage?)null)).After(2000, 5));
    }

    private Task TalkToAsync(NonPlayerCharacter npc) => new TalkNpcAction().TalkToNpcAsync(this.Player, npc).AsTask();

    private Task CloseAsync() => new CloseNpcDialogAction().CloseNpcDialogAsync(this.Player).AsTask();

    private void AssertOpen(NonPlayerCharacter npc)
        => Assert.That((this.Player.OpenedNpc, this.Player.PlayerState.CurrentState), Is.EqualTo((npc, PlayerState.NpcDialogOpened)));

    private void AssertClosed()
        => Assert.That((this.Player.OpenedNpc, this.Player.PlayerState.CurrentState), Is.EqualTo(((NonPlayerCharacter?)null, PlayerState.EnteredWorld)));

    [Guid("4E1F9C1B-7C0E-4C5B-8C53-0B2E5B8F6F11")]
    [PlugIn]
    private sealed class TalkPlugIn : INpcTalkStartedPlugIn, IPlayerTalkToNpcPlugIn
    {
        public static Action<NonPlayerCharacter, NpcTalkEventArgs?>? OnTalk { get; set; }

        public ValueTask NpcTalkStartedAsync(Player player, NonPlayerCharacter npc)
        {
            OnTalk?.Invoke(npc, null);
            return default;
        }

        public ValueTask PlayerTalksToNpcAsync(Player player, NonPlayerCharacter npc, NpcTalkEventArgs eventArgs)
        {
            OnTalk?.Invoke(npc, eventArgs);
            return default;
        }
    }

    [Guid("4E1F9C1B-7C0E-4C5B-8C53-0B2E5B8F6F12")]
    [PlugIn]
    private sealed class ClosingPlugIn : INpcTalkStartedPlugIn
    {
        public ValueTask NpcTalkStartedAsync(Player player, NonPlayerCharacter npc) => new CloseNpcDialogAction().CloseNpcDialogAsync(player);
    }
}
