// <copyright file="ItemHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.MessageHandler;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlayerActions.Craftings;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameServer.MessageHandler.Items;
using HNMO.GameServer.RemoteView.Inventory;
using HNMO.Network.Packets;
using HNMO.Pathfinding;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests the packets about items and those for NPCs.</summary>
[TestFixture]
internal class ItemHandlerTests : HandlerTestBase
{
    private const string Item12 = "00 00 00 00 00 00 00 00 00 00 00 00";
    private const string Item4 = "00 00 00 00";

    private ItemStorage Bag => this.Character.Inventory!;

    /// <summary>The number of bytes which the item takes in the packet depends on the version.</summary>
    /// <param name="version">The version of the client.</param>
    /// <param name="packet">The packet.</param>
    /// <param name="slot">Where the item is afterwards.</param>
    [TestCase("6.3", "C3 24 00 14 " + Item12 + " 00 16", 22)]
    [TestCase("6.3", "C3 24 00 14 " + Item12 + " 00", 20)]
    [TestCase("6.3", "C3 24 00", 20)]
    [TestCase("6.3", "C1 24 00 14 " + Item12 + " 00 16", 20)]
    [TestCase("6.3", "C3 24 00 14 " + Item12 + " 11 16", 20)]
    [TestCase("6.3", "C3 24 11 14 " + Item12 + " 00 16", 20)]
    [TestCase("6.3", "C3 24 02 14 " + Item12 + " 00 16", 20)]
    [TestCase("0.97", "C3 24 00 14 " + Item4 + " 00 16", 22)]
    [TestCase("106.3", "C3 24 00 14 00 16", 22)]
    [TestCase("106.3", "C3 24 00 14 00", 20)]
    [TestCase("106.3", "C3 24 00 14 11 16", 20)]
    [TestCase("106.3", "C3 24 11 14 00 16", 20)]
    public async Task MoveAsync(string version, string packet, int slot)
    {
        var item = this.Jewel(20, this.Bag);
        await this.EnterAsync(Version(version)).ConfigureAwait(false);
        await this.SendAsync(packet).ConfigureAwait(false);
        Assert.That((int)item.ItemSlot, Is.EqualTo(slot));
        this.Problems.Clear();
    }

    /// <summary>The windows for combining share their items, but only the one of the NPC is open.</summary>
    /// <param name="kind">The storage of the client.</param>
    /// <param name="window">The window of the NPC.</param>
    /// <param name="isMoved">Whether the item goes there.</param>
    [TestCase(3, NpcWindow.ChaosMachine, true)]
    [TestCase(3, NpcWindow.PetTrainer, true)]
    [TestCase(5, NpcWindow.ChaosMachine, false)]
    [TestCase(5, NpcWindow.PetTrainer, true)]
    [TestCase(6, NpcWindow.ElphisRefinery, true)]
    [TestCase(7, NpcWindow.RefineStoneMaking, true)]
    [TestCase(8, NpcWindow.RemoveJohOption, true)]
    [TestCase(9, NpcWindow.ChaosCardCombination, true)]
    [TestCase(10, NpcWindow.CherryBlossomBranchesAssembly, true)]
    [TestCase(11, NpcWindow.SeedMaster, true)]
    [TestCase(12, NpcWindow.SeedMaster, true)]
    [TestCase(12, NpcWindow.SeedResearcher, false)]
    [TestCase(13, NpcWindow.SeedResearcher, true)]
    [TestCase(14, NpcWindow.SeedResearcher, true)]
    [TestCase(15, NpcWindow.CombineLuckyItem, true)]
    [TestCase(16, NpcWindow.CombineLuckyItem, true)]
    public async Task OpenStorageAsync(int kind, NpcWindow window, bool isMoved)
    {
        this.Jewel(20, this.Bag);
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.TalkAsync(window, 7).ConfigureAwait(false);
        var packets = await this.SendAsync($"C3 24 00 14 {Item12} {kind:X2} 00").ConfigureAwait(false);
        Assert.That(this.Player.TemporaryStorage!.Items.Count(), Is.EqualTo(isMoved ? 1 : 0));
        Assert.That(packets.Single(x => CodeOf(x) == "24")[3] == 0xFF, Is.EqualTo(!isMoved));

        await this.SendAsync($"C3 24 {kind:X2} 00 {Item12} 00 16").ConfigureAwait(false);
        Assert.That(this.Player.TemporaryStorage.Items, Is.Empty);
    }

    /// <summary>All windows in which items are combined are the same storage.</summary>
    [Test]
    public void Storages()
    {
        Storages?[] expected = [GameLogic.Storages.Inventory, GameLogic.Storages.Trade, GameLogic.Storages.Vault, GameLogic.Storages.ChaosMachine, GameLogic.Storages.PersonalStore];
        Assert.That(Enumerable.Range(0, 5).Select(x => ((ItemStorageKind)x).Convert()), Is.EqualTo(expected));
        Assert.That(Enumerable.Range(5, 12).Select(x => ((ItemStorageKind)x).Convert()), Is.All.EqualTo(GameLogic.Storages.ChaosMachine));
        Assert.That(((ItemStorageKind)17).Convert(), Is.Null);
    }

    /// <summary>An item is dropped where the client says, and picked up again. Old clients ask with another packet.</summary>
    /// <param name="version">The version of the client.</param>
    /// <param name="header">The header with which it picks something up.</param>
    [TestCase("6.3", "C3")]
    [TestCase("0.75", "C1")]
    public async Task DropAndPickUpAsync(string version, string header)
    {
        this.World.Configuration.ItemDropDuration = TimeSpan.FromMinutes(1);
        this.Jewel(20, this.Bag).Definition!.IsDroppable = true;
        await this.EnterAsync(Version(version)).ConfigureAwait(false);
        await this.SendAsync("C3 23 64 6F").ConfigureAwait(false);
        Assert.That(this.Player.Inventory!.Items.Count(), Is.EqualTo(1));
        await this.SendAsync("C3 23 64 6F 14").ConfigureAwait(false);
        var drop = this.World.FirstMap.GetObjects().OfType<DroppedItem>().Single();
        Assert.That((drop.Position, this.Player.Inventory.Items.Count()), Is.EqualTo((new Point(100, 111), 0)));

        await this.SendAsync($"{header} 22 {drop.Id >> 8:X2}").ConfigureAwait(false);
        Assert.That(this.Player.Inventory.Items, Is.Empty);
        await this.SendAsync($"{header} 22 {drop.Id:X4}").ConfigureAwait(false);
        Assert.That(this.Player.Inventory.Items.Count(), Is.EqualTo(1));
    }

    /// <summary>The slots, and what a fruit has to do.</summary>
    /// <param name="version">The version of the client.</param>
    /// <param name="packet">The packet.</param>
    /// <param name="expected">How the item is used; <c>null</c> if it isn't.</param>
    [TestCase("6.3", "C3 26 14 15 00", FruitUsage.AddPoints)]
    [TestCase("6.3", "C3 26 14 15 01", FruitUsage.RemovePoints)]
    [TestCase("6.3", "C3 26 14 15 02", FruitUsage.Undefined)]
    [TestCase("6.3", "C3 26 14 15", null)]
    [TestCase("0.97", "C1 26 14 15", FruitUsage.Undefined)]
    [TestCase("0.97", "C1 26 14", null)]
    public async Task ConsumeAsync(string version, string packet, FruitUsage? expected)
    {
        var handler = new ConsumeHandler();
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IItemConsumeHandlerPlugIn>(handler);
        var (item, target) = (this.Jewel(20, this.Bag), this.Sword(21, this.Bag));
        await this.EnterAsync(Version(version)).ConfigureAwait(false);
        await this.SendAsync(packet).ConfigureAwait(false);
        Assert.That(handler.Used, Is.EqualTo(expected is { } usage ? new[] { (item, (Item?)target, usage) } : []));
    }

    /// <summary>A merchant sells and buys. Whoever is too fast is refused.</summary>
    [Test]
    public async Task MerchantAsync()
    {
        var offer = this.Jewel(3);
        (offer.Definition!.Value, offer.Definition.IsSellableToNpc) = (10, true);
        this.World.Configuration.MaximumInventoryMoney = int.MaxValue;
        this.Bag.Money = 1_000_000_000;
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        var npc = await this.NpcAsync().ConfigureAwait(false);
        npc.Definition.MerchantStore!.Items.Add(offer);

        // An NPC which isn't there, or a packet which is too short, changes nothing.
        await this.SendAsync($"C3 30 {npc.Id + 7:X4}").ConfigureAwait(false);
        await this.SendAsync($"C3 30 {this.Player.Id:X4}").ConfigureAwait(false);
        await this.SendAsync($"C3 30 {npc.Id >> 8:X2}").ConfigureAwait(false);
        Assert.That(this.Player.OpenedNpc, Is.Null);
        await this.SendAsync($"C3 30 {npc.Id:X4}").ConfigureAwait(false);
        Assert.That(this.Player.OpenedNpc, Is.SameAs(npc));

        await this.SendAsync("C3 32").ConfigureAwait(false);
        await this.SendAsync("C3 32 04").ConfigureAwait(false);
        Assert.That(this.Player.Inventory!.Items, Is.Empty);
        await this.SendAsync("C3 32 03").ConfigureAwait(false);
        var bought = this.Player.Inventory.Items.Single();
        await this.SendAsync("C3 33").ConfigureAwait(false);
        Assert.That(this.Player.Inventory.Items, Is.Not.Empty);
        await this.SendAsync($"C3 33 {bought.ItemSlot:X2}").ConfigureAwait(false);
        Assert.That(this.Player.Inventory.Items, Is.Empty);

        this.World.Clock.Advance(10_000);
        Assert.That((await this.SendTooOftenAsync("C3 32 04", 10).ConfigureAwait(false))[^1], Is.EqualTo(Hex("C1 04 32 FF")));
        await this.SendAsync("C3 32 03").ConfigureAwait(false);
        Assert.That(this.Player.Inventory.Items, Is.Empty);
        this.World.Clock.Advance(10_000);
        await this.SendAsync("C3 32 03").ConfigureAwait(false);
        Assert.That((await this.SendTooOftenAsync("C3 33 60", 10).ConfigureAwait(false))[^1][..4], Is.EqualTo(Hex("C3 08 33 00")));
        await this.SendAsync($"C3 33 {this.Player.Inventory.Items.Single().ItemSlot:X2}").ConfigureAwait(false);
        Assert.That(this.Player.Inventory.Items, Is.Not.Empty);
    }

    /// <summary>VP-REPAIR-01 and 02: one item or all of them.</summary>
    /// <param name="version">The version of the client.</param>
    /// <param name="packet">The packet.</param>
    /// <param name="expected">Which items are whole afterwards.</param>
    [TestCase("6.3", "C3 34 01 00", "1")]
    [TestCase("6.3", "C3 34 FF 00", "0,1")]
    [TestCase("6.3", "C3 34 FF", "")]
    [TestCase("6.3", "C1 34 FF 00", "")]
    [TestCase("0.97", "C1 34 00 00", "0")]
    [TestCase("0.97", "C1 34 FF 00", "0,1")]
    [TestCase("0.97", "C1 34 FF", "")]
    public async Task RepairAsync(string version, string packet, string expected)
    {
        this.World.Configuration.MaximumInventoryMoney = int.MaxValue;
        this.Bag.Money = 100_000_000;
        Item[] items = [this.Sword(0, this.Bag), this.Sword(1, this.Bag)];
        foreach (var item in items)
        {
            var slots = new Model.ItemSlotType { Id = Guid.NewGuid() };
            slots.ItemSlots.Add(0);
            slots.ItemSlots.Add(1);
            (item.Definition!.Durability, item.Definition.IsRepairable, item.Definition.DropLevel, item.Definition.ItemSlot) = (40, true, 20, slots);
            item.Definition.QualifiedCharacters.Add(this.World.Class);
        }

        await this.EnterAsync(Version(version)).ConfigureAwait(false);
        await this.TalkToMerchantAsync().ConfigureAwait(false);
        await this.SendAsync(packet).ConfigureAwait(false);
        Assert.That(string.Join(',', Enumerable.Range(0, 2).Where(x => items[x].Durability > 20)), Is.EqualTo(expected));
        this.Problems.Clear();
    }

    /// <summary>VP-CMIX-01 and 02: old clients don't say which recipe they want.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="hasRecipe">Whether the NPC has a recipe for the items.</param>
    /// <param name="expected">The result: 2 stands for too little money, 7 for wrong items.</param>
    [TestCase("C1 86", true, 2)]
    [TestCase("C1 86", false, 7)]
    [TestCase("C1 86 05", true, 2)]
    [TestCase("C1 86 05 02", true, 2)]
    [TestCase("C1 86 06 02", true, 7)]
    public async Task CraftAsync(string packet, bool hasRecipe, int expected)
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.TalkAsync(NpcWindow.ChaosMachine, 7).ConfigureAwait(false);
        if (hasRecipe)
        {
            var jewel = this.Jewel(13, this.Bag);
            var settings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid(), SuccessPercent = 100, Money = 100 };
            var req = new Model.ItemCraftingRequiredItem { Id = Guid.NewGuid(), MinimumAmount = 1, MaximumAmount = 1, SuccessResult = MixResult.Disappear };
            req.PossibleItems.Add(jewel.Definition!);
            settings.RequiredItems.Add(req);
            this.Player.OpenedNpc!.Definition.ItemCraftings.Add(new Model.ItemCrafting { Id = Guid.NewGuid(), Number = 5, ItemCraftingHandlerClassName = typeof(SimpleItemCraftingHandler).FullName!, SimpleCraftingSettings = settings });
            Assert.That(await this.Player.TemporaryStorage!.AddItemAsync(0, jewel).ConfigureAwait(false), Is.True);
        }

        var packets = await this.SendAsync(packet).ConfigureAwait(false);
        Assert.That(packets.Where(x => CodeOf(x) == "86").Select(x => (int)x[3]), Is.EqualTo(new[] { expected }));
        Assert.That(await this.SendTooOftenAsync(packet, 16).ConfigureAwait(false), Is.Empty);
    }

    /// <summary>The recipes which work on a socket get its number. Without one it's the first.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="socket">The socket with a sphere, the only one from which it can be taken.</param>
    /// <param name="expected">The result: 2 stands for too little money, 7 for the wrong socket.</param>
    [TestCase("C1 86 05", 0, 2)]
    [TestCase("C1 86 05", 2, 7)]
    [TestCase("C1 86 05 02", 2, 2)]
    [TestCase("C1 86 05 02", 0, 7)]
    [TestCase("C1 86 05 02 00", 2, 2)]
    public async Task SocketOfRecipeAsync(string packet, int socket, int expected)
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.TalkAsync(NpcWindow.ChaosMachine, 7).ConfigureAwait(false);
        var settings = new Model.SimpleCraftingSettings { Id = Guid.NewGuid(), SuccessPercent = 100, Money = 100 };
        settings.RequiredItems.Add(new Model.ItemCraftingRequiredItem
        {
            Id = Guid.NewGuid(), MinimumAmount = 1, MaximumAmount = 1, MaximumItemLevel = 15, Reference = RemoveSeedSphereCrafting.SocketItemReference, SuccessResult = MixResult.StaysAsIs,
        });
        this.Player.OpenedNpc!.Definition.ItemCraftings.Add(new Model.ItemCrafting { Id = Guid.NewGuid(), Number = 5, ItemCraftingHandlerClassName = typeof(RemoveSeedSphereCrafting).FullName!, SimpleCraftingSettings = settings });
        var item = this.Jewel(20, this.Bag);
        item.SocketCount = 3;
        item.ItemOptions.Add(new Model.ItemOptionLink { Id = Guid.NewGuid(), ItemOption = ModelBuilder.Option(ItemOptionTypes.SocketOption), Index = socket, Level = 1 });
        Assert.That(await this.Player.TemporaryStorage!.AddItemAsync(0, item).ConfigureAwait(false), Is.True);
        var packets = await this.SendAsync(packet).ConfigureAwait(false);
        Assert.That(packets.Where(x => CodeOf(x) == "86").Select(x => (int)x[3]), Is.EqualTo(new[] { expected }));
    }

    /// <summary>Whoever has no client moves items as with the usual length of an item.</summary>
    /// <param name="length">The length of the item in the packet.</param>
    /// <param name="slot">Where the item is afterwards.</param>
    [TestCase(12, 22)]
    [TestCase(11, 20)]
    public async Task MoveWithoutClientAsync(int length, int slot)
    {
        var item = this.Jewel(20, this.Bag);
        var (player, _) = await this.World.EnterAsync(this.Character).ConfigureAwait(false);
        await new ItemMoveHandlerPlugIn().HandlePacketAsync(player, new byte[] { 0xC3, (byte)(length + 7), 0x24, 0, 20 }.Concat(new byte[length + 1]).Append((byte)22).ToArray()).ConfigureAwait(false);
        Assert.That((int)item.ItemSlot, Is.EqualTo(slot));
    }

    /// <summary>VP-DISC-09 and 10: jewels are put together or taken apart at their NPC. Only who takes them apart elsewhere has to go.</summary>
    /// <param name="packet">The packet.</param>
    /// <param name="isAtNpc">Whether the player is at the NPC.</param>
    /// <param name="jewels">The number of jewels afterwards; there were 30 and a bundle of 10.</param>
    /// <param name="isConnected">Whether the player stays.</param>
    [TestCase("C1 BC 00 01 00", true, "20 + 2", true)]
    [TestCase("C1 BC 00 01 01", true, "10 + 2", true)]
    [TestCase("C1 BC 00 01 02 00", true, "0 + 2", true)]
    [TestCase("C1 BC 00 01 03", true, "30 + 1", true)]
    [TestCase("C1 BC 00 01", true, "30 + 1", true)]
    [TestCase("C1 BC 00 01 00", false, "30 + 1", true)]
    [TestCase("C1 BC 01 01 00 0C", true, "40 + 0", true)]
    [TestCase("C1 BC 01 01 00", true, "30 + 1", true)]
    [TestCase("C1 BC 01 01 00 0C", false, "30 + 1", false)]
    [TestCase("C1 BC 02 01 00 0C", true, "30 + 1", true)]
    public async Task JewelsAsync(string packet, bool isAtNpc, string jewels, bool isConnected)
    {
        var (single, mixed) = (this.Items.Define(14, 13), this.Items.Define(12, 30));
        this.World.Configuration.JewelMixes.Add(new Model.JewelMix { Id = Guid.NewGuid(), Number = 1, SingleJewel = single, MixedJewel = mixed });
        this.World.Configuration.MaximumInventoryMoney = int.MaxValue;
        this.Bag.Money = 100_000_000;
        this.Make(12, 12, 30, 1, this.Bag);
        for (byte slot = 13; slot < 43; slot++)
        {
            this.Jewel(slot, this.Bag);
        }

        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        if (isAtNpc)
        {
            await this.TalkAsync(NpcWindow.Lahap, 7).ConfigureAwait(false);
        }

        await this.SendAsync(packet).ConfigureAwait(false);
        Assert.That(this.Connection.Connected, Is.EqualTo(isConnected));
        if (isConnected)
        {
            var kinds = this.Player.Inventory!.Items.ToLookup(x => x.Definition);
            Assert.That($"{kinds[single].Count()} + {kinds[mixed].Count()}", Is.EqualTo(jewels));
        }

        this.Problems.Clear();
    }

    /// <summary>An NPC which doesn't register items answers that nothing is there.</summary>
    [Test]
    public async Task RegisterAsync()
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        Assert.That(await this.SendAsync("C1 95 00 00").ConfigureAwait(false), Is.Empty);
        await this.TalkToMerchantAsync().ConfigureAwait(false);
        var packets = await this.SendAsync("C1 95").ConfigureAwait(false);
        Assert.That(packets.Single()[..4], Is.EqualTo(Hex("C1 0E 94 01")));
    }

    /// <summary>There are four packets with which the talk ends.</summary>
    /// <param name="packet">The packet.</param>
    [TestCase("C1 31")]
    [TestCase("C1 82")]
    [TestCase("C1 87")]
    [TestCase("C1 97")]
    public async Task CloseAsync(string packet)
    {
        await this.EnterAsync(SeasonSix).ConfigureAwait(false);
        await this.TalkToMerchantAsync().ConfigureAwait(false);
        await this.SendAsync(packet).ConfigureAwait(false);
        Assert.That((this.Player.OpenedNpc, this.Player.PlayerState.CurrentState), Is.EqualTo(((NonPlayerCharacter?)null, PlayerState.EnteredWorld)));
    }

    /// <summary>Old clients talk without encryption.</summary>
    [Test]
    public async Task OldTalkAsync()
    {
        await this.EnterAsync(Classic).ConfigureAwait(false);
        var npc = await this.NpcAsync().ConfigureAwait(false);
        await this.SendAsync($"C1 30 {npc.Id >> 8:X2}").ConfigureAwait(false);
        Assert.That(this.Player.OpenedNpc, Is.Null);
        await this.SendAsync($"C1 30 {npc.Id:X4}").ConfigureAwait(false);
        Assert.That(this.Player.OpenedNpc, Is.SameAs(npc));
    }

    private async Task TalkToMerchantAsync()
    {
        await new GameLogic.PlayerActions.TalkNpcAction().TalkToNpcAsync(this.Player, await this.NpcAsync().ConfigureAwait(false)).ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
        this.Connection.TakePackets();
        Assert.That(this.Player.OpenedNpc, Is.Not.Null);
    }

    private async Task<NonPlayerCharacter> NpcAsync()
    {
        var store = new Model.ItemStorage { Id = Guid.NewGuid() };
        var definition = new Model.MonsterDefinition { Id = Guid.NewGuid(), NpcWindow = NpcWindow.Merchant, Number = 7, Designation = "Smith", MerchantStore = store };
        var npc = new NonPlayerCharacter(new Model.MonsterSpawnArea(), definition, this.World.FirstMap) { Position = new Point(101, 110) };
        await this.World.FirstMap.AddAsync(npc).ConfigureAwait(false);
        await this.WaitAsync().ConfigureAwait(false);
        this.Connection.TakePackets();
        return npc;
    }

    [Guid("0A1E5D43-2C53-4C1E-9D6A-6C1F4B7C2E11")]
    private sealed class ConsumeHandler : IItemConsumeHandlerPlugIn
    {
        public ItemIdentifier Key => new(13, 14);

        public List<(Item Item, Item? Target, FruitUsage Usage)> Used { get; } = [];

        public ValueTask<bool> ConsumeItemAsync(Player player, Item item, Item? targetItem, FruitUsage fruitUsage)
        {
            this.Used.Add((item, targetItem, fruitUsage));
            return new(false);
        }
    }
}
