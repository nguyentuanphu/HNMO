// <copyright file="ItemCommandTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.ChatCommands;

using HNMO.Core.PlugIns;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Social;
using HNMO.Interfaces;
using HNMO.Persistence;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Tests for the commands which make, show and destroy items, and which open the windows of NPCs.</summary>
[TestFixture]
internal sealed class ItemCommandTests : ChatCommandTestBase
{
    private Model.ItemDefinition _sword = null!;

    /// <summary>A usual item, and one with everything.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CreateItemAsync()
    {
        this.Add<ItemChatCommandPlugIn>();
        Assert.That(await this.WriteAsync(this.Admin, "/item 0 3").ConfigureAwait(false), Does.EndWith("BlueNormal: /item: Created: Sword").And.Contain("|"));
        var usual = this.Admin.Inventory!.Items.Single();
        Assert.That((usual.ItemSlot, usual.Level, usual.HasSkill, usual.ItemOptions.Count, usual.ItemSetGroups.Count, usual.Durability), Is.EqualTo(((byte)12, (byte)0, false, 0, 0, 20d)));
        Assert.That(this.World.FirstMap.GetObjects().OfType<DroppedItem>(), Is.Empty);

        Assert.That(await this.WriteAsync(this.Admin, "/item 0 3 11 5 1 1 4 2 2").ConfigureAwait(false), Does.EndWith("BlueNormal: /item: Created: Excellent Set 2 Sword+11+Skill+Luck"));
        var item = this.Admin.Inventory.Items.Last();
        Assert.That((item.Level, item.HasSkill), Is.EqualTo(((byte)11, true)));
        Assert.That(item.ItemOptions.Select(x => (x.ItemOption!.OptionType!.Id, x.ItemOption.Number, x.Level)), Is.EqualTo(new[]
        {
            (ItemOptionTypes.Luck.Id, 0, 0), (ItemOptionTypes.Option.Id, 0, 4), (ItemOptionTypes.Excellent.Id, 1, 0), (ItemOptionTypes.Excellent.Id, 3, 0), (ItemOptionTypes.AncientBonus.Id, 0, 2),
        }));
        Assert.That(item.ItemSetGroups.Single().AncientSetDiscriminator, Is.EqualTo(2));
    }

    /// <summary>Only one piece of a stack is made.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CreateStackAsync()
    {
        this.Add<ItemChatCommandPlugIn>();
        var jewel = ModelBuilder.Definition();
        (jewel.Group, jewel.Number, jewel.Name, jewel.Width, jewel.Height, jewel.Durability) = (14, 13, "Jewel", 1, 1, 30);
        this.World.Configuration.Items.Add(jewel);
        await this.WriteAsync(this.Admin, "/item 14 13").ConfigureAwait(false);
        Assert.That(this.Admin.Inventory!.Items.Single().Durability, Is.EqualTo(1));
    }

    /// <summary>The bonus of an ancient set has level 1 or 2, if there is one.</summary>
    /// <param name="values">The values.</param>
    /// <param name="levels">The levels.</param>
    /// <returns>The task.</returns>
    [TestCase("2 1 A gift", new[] { 1 })]
    [TestCase("2 2", new[] { 2 })]
    [TestCase("2 3", new[] { 1 })]
    [TestCase("2", new[] { 1 })]
    [TestCase("1 2", new int[0])]
    [TestCase("0 2", new int[0])]
    public async Task AncientBonusAsync(string values, int[] levels)
    {
        this.Add<ItemChatCommandPlugIn>();
        await this.WriteAsync(this.Admin, "/item 0 3 0 0 0 0 0 " + values).ConfigureAwait(false);
        Assert.That(this.Admin.Inventory!.Items.Single().ItemOptions.Select(x => x.Level), Is.EqualTo(levels));
    }

    /// <summary>Only items which can exist are made.</summary>
    /// <param name="values">The values.</param>
    /// <param name="expected">What the game master is told.</param>
    /// <returns>The task.</returns>
    [TestCase("0 4", "There is no item with group 0 and number 4.")]
    [TestCase("1 3", "There is no item with group 1 and number 3.")]
    [TestCase("0 5", "There is no item with group 0 and number 5.")]
    [TestCase("0 3 16", "The level of this item can be 15 at most.")]
    [TestCase("0 3 0 0 0 0 5", "This item can't have this value for opt.")]
    [TestCase("0 6 0 0 0 0 0 1", "This item can't have this value for anc.")]
    [TestCase("0 3 0 0 0 0 0 3", "The value of anc has the wrong form. It needs: 0-2")]
    [TestCase("group=0 number=6 sk=1", "This item can't have this value for sk.")]
    [TestCase("group=0 number=6 lu=1", "This item can't have this value for lu.")]
    [TestCase("group=0 NUMBER=6 opt=1", "This item can't have this value for opt.")]
    public async Task ImpossibleItemAsync(string values, string expected)
    {
        this.Add<ItemChatCommandPlugIn>();
        Assert.That(await this.WriteAsync(this.Admin, "/item " + values).ConfigureAwait(false), Is.EqualTo("BlueNormal: " + expected));
        Assert.That(this.Admin.Inventory!.Items, Is.Empty);
    }

    /// <summary>Each bit is an option of the item. Others are ignored. With one of them it has its skill.</summary>
    /// <param name="bits">The bits.</param>
    /// <param name="numbers">The numbers of the options.</param>
    /// <returns>The task.</returns>
    [TestCase(8, new int[0])]
    [TestCase(9, new[] { 1 })]
    [TestCase(255, new[] { 1, 2, 3 })]
    public async Task ExcellentAsync(int bits, int[] numbers)
    {
        this.Add<ItemChatCommandPlugIn>();
        await this.WriteAsync(this.Admin, $"/item 0 3 0 {bits}").ConfigureAwait(false);
        var item = this.Admin.Inventory!.Items.Single();
        Assert.That(item.ItemOptions.Select(x => x.ItemOption!.Number), Is.EqualTo(numbers));
        Assert.That(item.HasSkill, Is.EqualTo(numbers.Length > 0));
        await this.WriteAsync(this.Admin, "/item 0 7 0 1").ConfigureAwait(false);
        Assert.That(this.Admin.Inventory.Items.Last().HasSkill, Is.False);
    }

    /// <summary>The rules are asked first and told afterwards. Without room there is no item, and they aren't asked.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ItemRulesAsync()
    {
        this.Add<ItemChatCommandPlugIn>();
        var rules = new ItemRules();
        this.World.ChatRules = rules;
        Assert.That(await this.WriteAsync(this.Admin, "/item group=0 number=3 reason=Lost").ConfigureAwait(false), Is.Empty);
        rules.MayCreate = true;
        for (var i = 0; i < 64; i++)
        {
            await this.WriteAsync(this.Admin, "/item group=0 number=3 reason=Lost").ConfigureAwait(false);
        }

        Assert.That(await this.WriteAsync(this.Admin, "/item group=0 number=3 reason=Lost").ConfigureAwait(false), Is.EqualTo("BlueNormal: /item: the bag has no room for this item, so nothing was made. Free space first."));
        Assert.That((this.Admin.Inventory!.Items.Count(), rules.Log.Count(x => x == "create Lost"), rules.Log.Count(x => x == "created Lost")), Is.EqualTo((64, 65, 64)));
        Assert.That(this.World.FirstMap.GetObjects().OfType<DroppedItem>(), Is.Empty);
    }

    /// <summary>A game master sees everything a player has.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task InspectAsync()
    {
        this.Add<InspectInventoryChatCommandPlugIn>();
        this.Bob.TryAddMoney(77);
        await this.GiveAsync(this.Bob, 20).ConfigureAwait(false);
        await this.GiveAsync(this.Bob, 0).ConfigureAwait(false);
        await this.GiveAsync(this.Bob, 12).ConfigureAwait(false);
        Log(this.Admin);
        Assert.That(
            await this.WriteAsync(this.Admin, "/inspectinv bob").ConfigureAwait(false),
            Is.EqualTo("BlueNormal: Bob has 77 Zen, 1 equipped items and 2 items in the bag.|BlueNormal: Slot 0: Sword|BlueNormal: Slot 12: Sword|BlueNormal: Slot 20: Sword"));
        Assert.That(await this.WriteAsync(this.Admin, "/inspectinv Nobody").ConfigureAwait(false), Is.EqualTo("BlueNormal: There is no character Nobody."));
    }

    /// <summary>A player clears the own bag for a price, after a second request in time.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClearAsync()
    {
        var plugIn = this.Register(new ClearInventoryChatCommandPlugIn { Configuration = new() { MoneyCost = 100 } });
        const string question = "BlueNormal: Confirmation: run again within 10 seconds to confirm inventory clearing";
        await this.GiveAsync(this.Bob, 0).ConfigureAwait(false);
        await this.GiveAsync(this.Admin, 12).ConfigureAwait(false);
        this.Bob.TryAddMoney(50);
        Log(this.Bob);
        plugIn.Configuration!.RequireConfirmation = false;
        Assert.That(await this.WriteAsync(this.Bob, "/clearinv").ConfigureAwait(false), Is.Empty);
        await this.GiveAsync(this.Bob, 12).ConfigureAwait(false);
        await this.GiveAsync(this.Bob, 20).ConfigureAwait(false);
        Log(this.Bob);
        plugIn.Configuration.RequireConfirmation = true;
        Assert.That(await this.WriteAsync(this.Bob, "/clearinv Admin").ConfigureAwait(false), Is.EqualTo(question));
        this.World.Clock.Advance(10_001);
        Assert.That(await this.WriteAsync(this.Bob, "/clearinv Nobody").ConfigureAwait(false), Is.EqualTo(question));
        this.World.Clock.Advance(10_000);
        Assert.That(await this.WriteAsync(this.Bob, "/clearinv Admin").ConfigureAwait(false), Is.EqualTo("BlueNormal: Not enough money to run command"));
        this.Bob.TryAddMoney(100);
        plugIn.Configuration.RequireConfirmation = false;
        Log(this.Bob);
        Assert.That(await this.WriteAsync(this.Bob, "/clearinv Admin").ConfigureAwait(false), Is.EqualTo("money 50|removed 12|removed 20|BlueNormal: Inventory cleared"));
        Assert.That((this.Bob.Inventory!.Items.Single().ItemSlot, this.Bob.Money, this.Admin.Inventory!.Items.Count()), Is.EqualTo(((byte)0, 50, 1)));
        var settings = (ClearInventoryConfiguration)plugIn.CreateDefaultConfig();
        Assert.That((settings.MoneyCost, settings.RequireConfirmation), Is.EqualTo((0, true)));
    }

    /// <summary>An empty text isn't shown. With an open store or window nothing is destroyed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClearQuietlyAsync()
    {
        this.Register(new ClearInventoryChatCommandPlugIn { Configuration = new() { ConfirmationMessage = string.Empty, InventoryClearedMessage = string.Empty } });
        await this.GiveAsync(this.Bob, 12).ConfigureAwait(false);
        Log(this.Bob);
        Assert.That(await this.WriteAsync(this.Bob, "/clearinv").ConfigureAwait(false), Is.Empty);
        this.Bob.ShopStorage!.StoreOpen = true;
        Assert.That(await this.WriteAsync(this.Bob, "/clearinv").ConfigureAwait(false), Is.EqualTo("BlueNormal: The bag of Bob can't be cleared now."));
        this.Bob.ShopStorage.StoreOpen = false;
        Assert.That(await this.WriteAsync(this.Bob, "/clearinv").ConfigureAwait(false), Is.Empty);
        Assert.That(await this.WriteAsync(this.Bob, "/clearinv").ConfigureAwait(false), Is.EqualTo("removed 12"));
    }

    /// <summary>If the items can't be destroyed, they stay, and the player gets its money back.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClearNotSavedAsync()
    {
        var proxy = System.Reflection.DispatchProxy.Create<IPersistenceContextProvider, FailingProvider>();
        var provider = (FailingProvider)(object)proxy;
        (provider.Root, provider.Inner) = (provider, this.World.PersistenceContextProvider);
        this.World.PersistenceContextProvider = proxy;
        var plugIn = this.Register(new ClearInventoryChatCommandPlugIn { Configuration = new() { MoneyCost = 100, RequireConfirmation = false } });
        var carl = await this.EnterAsync("Carl").ConfigureAwait(false);
        await using var leaving = carl.ConfigureAwait(false);
        await this.GiveAsync(carl, 12).ConfigureAwait(false);
        carl.TryAddMoney(150);
        Log(carl);
        provider.IsFailing = true;
        Assert.That(await this.WriteAsync(carl, "/clearinv").ConfigureAwait(false), Does.StartWith("money 50|").And.EndWith("money 150|BlueNormal: The bag of Carl can't be cleared now."));
        Assert.That((carl.Money, carl.Inventory!.Items.Count()), Is.EqualTo((150, 1)));
        plugIn.Configuration!.MoneyCost = 0;
        Assert.That(await this.WriteAsync(carl, "/clearinv").ConfigureAwait(false), Does.Not.Contain("money").And.EndWith("BlueNormal: The bag of Carl can't be cleared now."));
        provider.IsFailing = false;
        this.World.Logger.Errors.Clear();
    }

    /// <summary>A game master clears the bag of somebody else at once, if it's allowed and the bag isn't in use.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClearOtherAsync()
    {
        this.Register(new ClearInventoryChatCommandPlugIn { Configuration = new() { MoneyCost = 100 } });
        await this.GiveAsync(this.Bob, 12).ConfigureAwait(false);
        await this.GiveAsync(this.Admin, 12).ConfigureAwait(false);
        Log(this.Bob);
        Log(this.Admin);
        var rules = new TestChatRules { Answer = false };
        this.World.ChatRules = rules;
        await this.WriteAsync(this.Admin, "/clearinv Bob").ConfigureAwait(false);
        Assert.That(this.Bob.Inventory!.Items.Count(), Is.EqualTo(1));
        rules.Answer = true;
        await this.Bob.PlayerState.TryAdvanceToAsync(PlayerState.NpcDialogOpened).ConfigureAwait(false);
        Assert.That(await this.WriteAsync(this.Admin, "/clearinv Bob").ConfigureAwait(false), Is.EqualTo("BlueNormal: The bag of Bob can't be cleared now."));
        await this.Bob.PlayerState.TryAdvanceToAsync(PlayerState.EnteredWorld).ConfigureAwait(false);
        Assert.That(await this.WriteAsync(this.Admin, "/clearinv Bob").ConfigureAwait(false), Is.EqualTo("BlueNormal: The bag of Bob has been cleared."));
        Assert.That(Log(this.Bob), Is.EqualTo("removed 12|BlueNormal: Inventory cleared"));
        Assert.That((this.Bob.Inventory.Items.Count(), this.Admin.Inventory!.Items.Count()), Is.EqualTo((0, 1)));
        await this.WriteAsync(this.Admin, "/clearinv").ConfigureAwait(false);
        Assert.That(this.Admin.Inventory.Items, Is.Empty);
    }

    /// <summary>A store opens from afar. Only a game master can choose which one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OpenStoreAsync()
    {
        var plugIn = this.Register(new NpcChatCommandPlugIn());
        var merchant = this.AddNpc(250, NpcWindow.Merchant);
        merchant.MerchantStore = new Model.ItemStorage { Id = Guid.NewGuid() };
        this.AddNpc(251, NpcWindow.Merchant).MerchantStore = new Model.ItemStorage { Id = Guid.NewGuid() };
        var other = this.AddNpc(252, NpcWindow.GuildMaster);
        Assert.That(await this.WriteAsync(this.Bob, "/npc 251").ConfigureAwait(false) + await this.WriteAsync(this.Admin, "/npc").ConfigureAwait(false), Is.Empty);
        plugIn.Configuration!.OpenMerchantNpc = other;
        Assert.That(await this.WriteAsync(this.Bob, "/npc").ConfigureAwait(false), Is.Empty);
        Assert.That(await this.WriteAsync(this.Admin, "/npc").ConfigureAwait(false), Is.EqualTo("BlueNormal: This NPC is not a merchant."));
        plugIn.Configuration.OpenMerchantNpc = merchant;
        Assert.That(await this.WriteAsync(this.Bob, "/npc 251").ConfigureAwait(false), Is.EqualTo("window Merchant|store Normal 0"));
        Assert.That((this.Bob.OpenedNpc!.Definition.Number, this.Bob.PlayerState.CurrentState), Is.EqualTo(((short)250, PlayerState.NpcDialogOpened)));

        Assert.That(await this.WriteAsync(this.Admin, "/npc 252").ConfigureAwait(false), Is.EqualTo("BlueNormal: This NPC is not a merchant."));
        Assert.That(await this.WriteAsync(this.Admin, "/npc 253").ConfigureAwait(false), Is.EqualTo("BlueNormal: 253 isn't a valid number of a merchant."));
        var rules = new TestChatRules { Answer = false };
        this.World.ChatRules = rules;
        await this.WriteAsync(this.Admin, "/npc 251").ConfigureAwait(false);
        Assert.That(this.Admin.OpenedNpc, Is.Null);
        rules.Answer = true;
        await this.WriteAsync(this.Admin, "/npc 251").ConfigureAwait(false);
        Assert.That(this.Admin.OpenedNpc?.Definition.Number, Is.EqualTo(251));
    }

    /// <summary>The VIP level counts for everybody, also for game masters.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task VipLevelAsync()
    {
        const string refusal = "BlueNormal: Insufficient VIP level to use this command";
        var store = this.Register(new NpcChatCommandPlugIn());
        var vault = this.Register(new OpenWarehouseChatCommandPlugIn());
        var defaults = (NpcChatCommandConfiguration)store.CreateDefaultConfig();
        Assert.That((defaults.MinimumVipLevel, defaults.OpenMerchantNpc), Is.EqualTo((0, (MonsterDefinition?)null)));
        store.Configuration = new() { MinimumVipLevel = 1 };
        vault.Configuration = new() { MinimumVipLevel = 1 };
        foreach (var command in new[] { "/npc", "/npc 250", "/openware" })
        {
            Assert.That(await this.WriteAsync(this.Bob, command).ConfigureAwait(false), Is.EqualTo(refusal));
            Assert.That(await this.WriteAsync(this.Admin, command).ConfigureAwait(false), Is.EqualTo(refusal));
        }
    }

    /// <summary>The vault opens from afar.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OpenVaultAsync()
    {
        this.Register(new OpenWarehouseChatCommandPlugIn());
        Assert.That(await this.WriteAsync(this.Bob, "/openware").ConfigureAwait(false), Is.Empty);
        Assert.That(await this.WriteAsync(this.Admin, "/openware").ConfigureAwait(false), Is.EqualTo("BlueNormal: The vault keeper is missing in the configuration."));
        this.AddNpc(240, NpcWindow.VaultStorage);
        Assert.That(await this.WriteAsync(this.Bob, "/openware").ConfigureAwait(false), Is.EqualTo("vault"));
        Assert.That(this.Bob.Vault, Is.Not.Null);
    }

    /// <inheritdoc />
    protected override void Prepare()
    {
        this._sword = this.AddItem(3);
        this._sword.Skill = new Model.Skill { Id = Guid.NewGuid(), Number = 20, Name = "Lunge" };
        this._sword.QualifiedCharacters.Add(this.World.Class);
        var luck = ModelBuilder.Option(ItemOptionTypes.Luck);
        var usual = ModelBuilder.Option(ItemOptionTypes.Option, null, 0, (1, null), (2, null), (3, null), (4, null));
        var excellent = Enumerable.Range(1, 3).Select(x =>
        {
            var option = ModelBuilder.Option(ItemOptionTypes.Excellent);
            option.Number = x;
            return option;
        }).ToArray();
        this._sword.PossibleItemOptions.Add(ModelBuilder.Options(luck));
        this._sword.PossibleItemOptions.Add(ModelBuilder.Options(usual));
        this._sword.PossibleItemOptions.Add(ModelBuilder.Options(excellent));
        foreach (var number in new[] { 1, 2 })
        {
            var set = new Model.ItemSetGroup { Id = Guid.NewGuid(), Name = $"Set {number}" };
            set.Items.Add(new Model.ItemOfItemSet { Id = Guid.NewGuid(), AncientSetDiscriminator = number, ItemDefinition = this._sword, ItemSetGroup = set, BonusOption = number == 1 ? null : ModelBuilder.Option(ItemOptionTypes.AncientBonus) });
            this._sword.PossibleItemSetGroups.Add(set);
        }

        this.AddItem(5).IsActive = false;
        this.AddItem(6);
        this.AddItem(7).PossibleItemOptions.Add(ModelBuilder.Options(excellent));
    }

    /// <inheritdoc />
    protected override void Prepare(Model.Character character)
        => character.Attributes.Add(new Model.StatAttribute(ModelBuilder.Stored(Stats.Level), 50) { Id = Guid.NewGuid() });

    private Model.ItemDefinition AddItem(short number)
    {
        var result = ModelBuilder.Definition(0, 1);
        (result.Group, result.Number, result.Name, result.Width, result.Height, result.Durability, result.MaximumItemLevel) = (0, number, "Sword", 1, 1, 20, 15);
        this.World.Configuration.Items.Add(result);
        return result;
    }

    private Model.MonsterDefinition AddNpc(short number, NpcWindow window)
    {
        var result = new Model.MonsterDefinition { Id = Guid.NewGuid(), Number = number, Designation = $"NPC {number}", NpcWindow = window };
        this.World.Configuration.Monsters.Add(result);
        return result;
    }

    private async Task GiveAsync(Player player, byte slot)
    {
        var item = player.PersistenceContext.CreateNew<Item>();
        (item.Definition, item.Durability) = (this._sword, 20);
        Assert.That(await player.Inventory!.AddItemAsync(slot, item).ConfigureAwait(false), Is.True);
    }

    private T Register<T>(T plugIn)
        where T : class, IChatCommandPlugIn, ISupportDefaultCustomConfiguration
    {
        this.World.PlugInManager.RegisterPlugInAtPlugInPoint<IChatCommandPlugIn>(plugIn);
        return plugIn;
    }

    private sealed class ItemRules : IChatRules
    {
        public List<string> Log { get; } = [];

        public bool MayCreate { get; set; }

        public ValueTask<bool> IsAllowedAsync(Player sender, string message) => new(true);

        public ValueTask<bool> TryWhisperElsewhereAsync(Player sender, string receiverName, string message) => new(false);

        public ValueTask<bool> MayUseAsync(Player player, IChatCommandPlugIn command, string message) => new(true);

        public ValueTask<bool> MayCreateItemAsync(Player player, Item item, string? reason)
        {
            this.Log.Add($"create {reason}");
            return new(this.MayCreate);
        }

        public ValueTask NoteCreatedItemAsync(Player player, Item item, string? reason)
        {
            this.Log.Add($"created {reason}");
            return default;
        }

        public ValueTask NoteGrantedItemAsync(Player player, Item item, ItemSpecification specification) => default;

        public void NoteRefusal(Player player, IChatCommandPlugIn command, string message)
        {
        }
    }
}
