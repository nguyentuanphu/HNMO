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
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Tests.Bridge;
using HNMO.GameLogic.Tests.Social;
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
        Assert.That(await this.WriteAsync(this.Admin, "/item 0 3").ConfigureAwait(false), Is.EqualTo("BlueNormal: /item: Created: Sword"));
        var drop = this.World.FirstMap.GetObjects().OfType<DroppedItem>().Single();
        Assert.That((drop.Item.Level, drop.Item.HasSkill, drop.Item.ItemOptions.Count, drop.Item.ItemSetGroups.Count, drop.Item.Durability), Is.EqualTo(((byte)0, false, 0, 0, 20d)));
        Assert.That((Math.Abs(drop.Position.X - 100) <= 1, Math.Abs(drop.Position.Y - 100) <= 1), Is.EqualTo((true, true)));
        await this.World.FirstMap.RemoveAsync(drop).ConfigureAwait(false);

        Assert.That(await this.WriteAsync(this.Admin, "/item 0 3 11 5 1 1 4 2 2").ConfigureAwait(false), Is.EqualTo("BlueNormal: /item: Created: Excellent Set 2 Sword+11+Skill+Luck"));
        var item = this.World.FirstMap.GetObjects().OfType<DroppedItem>().Single().Item;
        Assert.That((item.Level, item.HasSkill), Is.EqualTo(((byte)11, true)));
        Assert.That(item.ItemOptions.Select(x => (x.ItemOption!.OptionType!.Id, x.ItemOption.Number, x.Level)), Is.EqualTo(new[]
        {
            (ItemOptionTypes.Luck.Id, 0, 0), (ItemOptionTypes.Option.Id, 0, 4), (ItemOptionTypes.Excellent.Id, 1, 0), (ItemOptionTypes.Excellent.Id, 3, 0), (ItemOptionTypes.AncientBonus.Id, 0, 2),
        }));
        Assert.That(item.ItemSetGroups.Single().AncientSetDiscriminator, Is.EqualTo(2));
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
        Assert.That(this.World.FirstMap.GetObjects().OfType<DroppedItem>().Single().Item.ItemOptions.Select(x => x.Level), Is.EqualTo(levels));
    }

    /// <summary>Only items which can exist are made.</summary>
    /// <param name="values">The values.</param>
    /// <param name="expected">What the game master is told.</param>
    /// <returns>The task.</returns>
    [TestCase("0 4", "There is no item with group 0 and number 4.")]
    [TestCase("1 3", "There is no item with group 1 and number 3.")]
    [TestCase("0 5", "There is no item with group 0 and number 5.")]
    [TestCase("0 3 16", "The level of this item can be 15 at most.")]
    [TestCase("0 3 0 8", "This item can't have this value for ex.")]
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
        var plugIn = this.Register(new ClearInventoryChatCommandPlugIn { Configuration = new() { MoneyCost = 100, MinimumLevel = 50 } });
        const string question = "BlueNormal: All items in your bag will be destroyed. Write the command again to go on.";
        await this.GiveAsync(this.Bob, 0).ConfigureAwait(false);
        await this.GiveAsync(this.Bob, 12).ConfigureAwait(false);
        await this.GiveAsync(this.Bob, 20).ConfigureAwait(false);
        Log(this.Bob);
        Assert.That(await this.WriteAsync(this.Bob, "/clearinv Admin").ConfigureAwait(false), Is.EqualTo("BlueNormal: You can only clear your own bag."));
        Assert.That(await this.WriteAsync(this.Bob, "/clearinv").ConfigureAwait(false), Is.EqualTo(question));
        this.World.Clock.Advance(30_001);
        Assert.That(await this.WriteAsync(this.Bob, "/clearinv bob").ConfigureAwait(false), Is.EqualTo(question));
        this.World.Clock.Advance(30_000);
        Assert.That(await this.WriteAsync(this.Bob, "/clearinv").ConfigureAwait(false), Is.EqualTo("BlueNormal: You don't have enough Zen for this command."));
        this.Bob.TryAddMoney(150);
        plugIn.Configuration!.RequireConfirmation = false;
        Log(this.Bob);
        Assert.That(await this.WriteAsync(this.Bob, "/clearinv").ConfigureAwait(false), Is.EqualTo("money 50|removed 12|removed 20|BlueNormal: All items in your bag have been destroyed."));
        Assert.That((this.Bob.Inventory!.Items.Single().ItemSlot, this.Bob.Money), Is.EqualTo(((byte)0, 50)));
        plugIn.Configuration.MinimumLevel = 51;
        Assert.That(await this.WriteAsync(this.Bob, "/clearinv").ConfigureAwait(false), Is.EqualTo("BlueNormal: You need at least level 51 for this command."));
        var settings = (ClearInventoryConfiguration)plugIn.CreateDefaultConfig();
        Assert.That((settings.MinimumLevel, settings.MoneyCost, settings.RequireConfirmation), Is.EqualTo((1, 0, true)));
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
        Assert.That(Log(this.Bob), Is.EqualTo("removed 12|BlueNormal: All items in your bag have been destroyed."));
        Assert.That((this.Bob.Inventory.Items.Count(), this.Admin.Inventory!.Items.Count()), Is.EqualTo((0, 1)));
        await this.WriteAsync(this.Admin, "/clearinv").ConfigureAwait(false);
        Assert.That(this.Admin.Inventory.Items, Is.Empty);
    }

    /// <summary>A store opens from afar.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OpenStoreAsync()
    {
        var plugIn = this.Register(new NpcChatCommandPlugIn());
        this.AddNpc(250, NpcWindow.Merchant).MerchantStore = new Model.ItemStorage { Id = Guid.NewGuid() };
        var other = this.AddNpc(251, NpcWindow.Merchant);
        other.MerchantStore = new Model.ItemStorage { Id = Guid.NewGuid() };
        this.AddNpc(252, NpcWindow.GuildMaster);
        Assert.That(await this.WriteAsync(this.Bob, "/npc").ConfigureAwait(false), Is.EqualTo("BlueNormal: You can use this command only in a safe zone."));
        plugIn.Configuration!.AllowOutsideSafezone = true;
        Assert.That(await this.WriteAsync(this.Bob, "/npc 251").ConfigureAwait(false), Is.EqualTo("window Merchant|store Normal 0"));
        Assert.That((this.Bob.OpenedNpc!.Definition.Number, this.Bob.PlayerState.CurrentState), Is.EqualTo(((short)250, PlayerState.NpcDialogOpened)));

        Assert.That(await this.WriteAsync(this.Admin, "/npc 252").ConfigureAwait(false), Is.EqualTo("BlueNormal: This NPC is not a merchant."));
        Assert.That(await this.WriteAsync(this.Admin, "/npc 253").ConfigureAwait(false), Is.EqualTo("BlueNormal: 253 isn't a valid number of a merchant."));
        plugIn.Configuration.AllowOutsideSafezone = false;
        var rules = new TestChatRules { Answer = false };
        this.World.ChatRules = rules;
        await this.WriteAsync(this.Admin, "/npc 251").ConfigureAwait(false);
        Assert.That(this.Admin.OpenedNpc, Is.Null);
        rules.Answer = true;
        await this.WriteAsync(this.Admin, "/npc 251").ConfigureAwait(false);
        Assert.That(this.Admin.OpenedNpc?.Definition.Number, Is.EqualTo(251));
    }

    /// <summary>The settings choose the merchant and who can use the command.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task StoreSettingsAsync()
    {
        var plugIn = this.Register(new NpcChatCommandPlugIn());
        var defaults = (NpcChatCommandConfiguration)plugIn.CreateDefaultConfig();
        Assert.That((defaults.MinimumLevel, defaults.NpcNumber, defaults.AllowOutsideSafezone, defaults.MinimumVipLevel, defaults.OpenMerchantNpc), Is.EqualTo((1, (short)250, false, 0, (MonsterDefinition?)null)));
        var merchant = this.AddNpc(251, NpcWindow.Merchant);
        merchant.MerchantStore = new Model.ItemStorage { Id = Guid.NewGuid() };
        plugIn.Configuration = new() { AllowOutsideSafezone = true, OpenMerchantNpc = merchant, MinimumLevel = 51 };
        Assert.That(await this.WriteAsync(this.Bob, "/npc").ConfigureAwait(false), Is.EqualTo("BlueNormal: You need at least level 51 for this command."));
        plugIn.Configuration.MinimumLevel = 50;
        plugIn.Configuration.MinimumVipLevel = 1;
        Assert.That(await this.WriteAsync(this.Bob, "/npc").ConfigureAwait(false), Is.EqualTo("BlueNormal: Your VIP level is too low for this command."));
        plugIn.Configuration.MinimumVipLevel = 0;
        await this.WriteAsync(this.Bob, "/npc").ConfigureAwait(false);
        Assert.That(this.Bob.OpenedNpc?.Definition.Number, Is.EqualTo(251));
    }

    /// <summary>The vault opens from afar.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OpenVaultAsync()
    {
        var plugIn = this.Register(new OpenWarehouseChatCommandPlugIn());
        Assert.That(await this.WriteAsync(this.Bob, "/openware").ConfigureAwait(false), Is.EqualTo("BlueNormal: You can use this command only in a safe zone."));
        plugIn.Configuration!.AllowOutsideSafezone = true;
        Assert.That(await this.WriteAsync(this.Bob, "/openware").ConfigureAwait(false), Is.EqualTo("BlueNormal: The vault keeper is missing in the configuration."));
        this.AddNpc(240, NpcWindow.VaultStorage);
        Assert.That(await this.WriteAsync(this.Bob, "/openware").ConfigureAwait(false), Is.EqualTo("vault"));
        Assert.That(this.Bob.Vault, Is.Not.Null);
    }

    /// <summary>In a safe zone nothing has to be allowed.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SafezoneAsync()
    {
        this.Register(new OpenWarehouseChatCommandPlugIn());
        this.AddNpc(240, NpcWindow.VaultStorage);
        await this.Bob.MoveAsync(new(5, 5)).ConfigureAwait(false);
        Log(this.Bob);
        Assert.That(await this.WriteAsync(this.Bob, "/openware").ConfigureAwait(false), Is.EqualTo("vault"));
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
}
