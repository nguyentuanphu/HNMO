// <copyright file="GivenItemCompletenessTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.RegularExpressions;
using Moq;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.PlugIns.GremoryCase;
using HNMO.GameLogic.PlugIns.MossMerchant;
using HNMO.Interfaces;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Operations;

/// <summary>
/// An item which the server gives (kit, gift, reward, command, editor) has its skill, sockets and options, and the
/// server itself refuses a second weapon for the classes which can't use two.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class GivenItemCompletenessTests
{
    /// <summary>Asking for excellent options which the item doesn't have must not take away the asked skill.</summary>
    [Test]
    public void TheAskedSkillStaysWithoutAMatchingExcellentOption()
    {
        var definition = CreateBlade(new InMemoryPersistenceContextProvider().CreateNewContext());
        var item = GameMasterItemFactory.CreateItem(definition, new ItemSpecification(0, 5, 3, Skill: true, ExcellentOptions: 0b10));

        Assert.That((item.HasSkill, item.SocketCount), Is.EqualTo((true, 4)));
    }

    /// <summary>The item command leaves out an option the item doesn't have, instead of failing without an item.</summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ItemCommandLeavesOutOnlyTheWrongOptionAsync()
    {
        var settings = Path.Combine(Path.GetTempPath(), $"hnmo-item-{Guid.NewGuid():N}.json");
        HostSettingsStore.Save(settings, new HostSettings { HostLoginName = "owner-admin", HostGameAccounts = ["owner"], GmItemChatCommandEnabled = true });
        var previous = ItemChatCommandPlugIn.HostSettingsPathOverride;
        ItemChatCommandPlugIn.HostSettingsPathOverride = settings;
        GmGiftCommandGate.HostSettingsPathOverride = settings;
        GiftItemRegistry.ResetForTests();
        try
        {
            var context = GameContextTestHelper.CreateGameContext([]);
            var gm = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
            gm.Account!.LoginName = "owner";
            gm.SelectedCharacter!.CharacterStatus = CharacterStatus.GameMaster;
            var definition = CreateBlade(new InMemoryPersistenceContextProvider().CreateNewContext());
            context.Configuration.Items.Add(definition);

            await new ItemChatCommandPlugIn().HandleCommandAsync(gm, "/item 0 5 3 0 1 1 4").ConfigureAwait(false);

            var given = gm.Inventory!.Items.SingleOrDefault(i => i.Definition == definition);
            Assert.That(given, Is.Not.Null, "the item is given");
            Assert.That((given!.HasSkill, given.SocketCount, given.ItemOptions.Count), Is.EqualTo((true, 4, 0)));
        }
        finally
        {
            ItemChatCommandPlugIn.HostSettingsPathOverride = previous;
            GmGiftCommandGate.HostSettingsPathOverride = null;
            GiftItemRegistry.ResetForTests();
            File.Delete(settings);
        }
    }

    /// <summary>A socket item from the gambling merchant has its sockets.</summary>
    [Test]
    public void GambledItemsHaveTheirSockets()
    {
        var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        var configuration = context.CreateNew<GameConfiguration>();
        for (byte group = 0; group < 4; group++)
        {
            for (short number = 0; number < 40; number++)
            {
                var definition = CreateBlade(context);
                definition.Group = group;
                definition.Number = number;
                configuration.Items.Add(definition);
            }
        }

        var randomizer = new Mock<IRandomizer>();
        randomizer.Setup(r => r.NextInt(It.IsAny<int>(), It.IsAny<int>())).Returns<int, int>((min, _) => min);

        Assert.That(MossGambleCatalog.RollReward(configuration, 71, randomizer.Object)?.SocketCount, Is.EqualTo(4));
    }

    /// <summary>
    /// The places which give a reward of any kind of item chosen by the host open its sockets: a socket item without them
    /// could never get a seed sphere.
    /// </summary>
    /// <param name="path">The file below the source folder.</param>
    [TestCase("GameLogic/PlugIns/Guilds/GuildsPlugIn.cs")]
    [TestCase("GameLogic/PlugIns/WorldBosses/WorldBossesPlugIn.cs")]
    [TestCase("GameLogic/PlugIns/Missions/MissionsPlugIn.cs")]
    [TestCase("GameLogic/PlugIns/S6Events/S6EventsEngine.cs")]
    [TestCase("GameLogic/PlugIns/SeasonNineEvents/SeasonNineEventsEngine.cs")]
    [TestCase("GameLogic/PlugIns/Qol/QolPlugIn.cs")]
    [TestCase("GameLogic/CashShop/InventoryProductDelivery.cs")]
    [TestCase("GameLogic/MiniGames/ChaosCastleDropGenerator.cs")]
    [TestCase("Web/AdminPanel.Operations/CharacterWriteOperations.cs")]
    public void RewardsOpenTheSocketsOfTheirItems(string path)
    {
        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "src", "GameLogic")))
        {
            directory = directory.Parent;
        }

        Assert.That(directory, Is.Not.Null);
        var text = File.ReadAllText(Path.Combine([directory!.FullName, "src", .. path.Split('/')]));
        var places = Regex.Matches(text, @"CreateNew<Item>\(\);|new TemporaryItem\b");
        Assert.That(places, Is.Not.Empty);
        foreach (System.Text.RegularExpressions.Match place in places)
        {
            Assert.That(text.Substring(place.Index, Math.Min(400, text.Length - place.Index)), Does.Contain(".OpenAllSockets();"));
        }
    }

    /// <summary>A pentagram or errtel keeps its data in the Gremory Case.</summary>
    [Test]
    public void GremoryCaseKeepsTheErrtels()
    {
        var context = new InMemoryPersistenceContextProvider().CreateNewContext();
        var configuration = context.CreateNew<GameConfiguration>();
        var definition = CreateBlade(context);
        configuration.Items.Add(definition);
        var item = new TemporaryItem { Definition = definition, Durability = 1, PentagramElement = 2, PentagramErrtels = "data" };

        var back = GremoryCaseItem.From(item).CreateItem(configuration, out _);

        Assert.That((back!.PentagramElement, back.PentagramErrtels), Is.EqualTo(((byte)2, "data")));
    }

    /// <summary>The shop editor keeps the element and the errtels, and sees a change of them.</summary>
    [Test]
    public void ShopEditorKeepsThePentagramData()
    {
        var item = new TemporaryItem { Definition = CreateBlade(new InMemoryPersistenceContextProvider().CreateNewContext()), PentagramElement = 2, PentagramErrtels = "data" };

        var copy = ShopItemDraft.Copy(item);
        var signature = copy.Signature();
        copy.PentagramElement = 3;

        Assert.That((copy.PentagramErrtels, item.PentagramElement), Is.EqualTo(("data", (byte)2)));
        Assert.That(ShopItemDraft.Copy(item).Signature(), Is.EqualTo(signature));
        Assert.That(copy.Signature(), Is.Not.EqualTo(signature));
    }

    /// <summary>
    /// The server refuses a second weapon for the classes which can't use two, whichever hand comes first; shields, a
    /// Summoner's book and ammunition are no second weapon.
    /// </summary>
    /// <param name="classNumber">The number of the character class.</param>
    /// <param name="wornGroup">The group of the worn item.</param>
    /// <param name="wornSlot">The hand of the worn item.</param>
    /// <param name="group">The group of the item to wear.</param>
    /// <param name="slot">The hand for it.</param>
    /// <param name="onlySlot">Whether the item to wear fits only into this hand.</param>
    /// <param name="ammunition">Whether the item to wear is ammunition.</param>
    /// <param name="allowed">Whether it's worn.</param>
    /// <returns>The test task.</returns>
    [TestCase(0, 0, 0, 0, 1, false, false, false, TestName = "Dark Wizard, second sword")]
    [TestCase(3, 5, 0, 0, 1, false, false, false, TestName = "Grand Master, staff and sword")]
    [TestCase(8, 0, 1, 0, 0, false, false, false, TestName = "Fairy Elf, right hand first")]
    [TestCase(8, 4, 1, 0, 0, false, false, false, TestName = "Fairy Elf, bow and sword")]
    [TestCase(17, 2, 0, 0, 1, false, false, false, TestName = "Lord Emperor, scepter and sword")]
    [TestCase(20, 5, 0, 0, 1, false, false, false, TestName = "Summoner, stick and sword")]
    [TestCase(20, 5, 0, 5, 1, true, false, true, TestName = "Summoner, stick and book")]
    [TestCase(8, 4, 1, 4, 0, true, true, true, TestName = "Fairy Elf, bow and arrows")]
    [TestCase(0, 5, 0, 6, 1, true, false, true, TestName = "Dark Wizard, staff and shield")]
    [TestCase(4, 0, 0, 0, 1, false, false, true, TestName = "Dark Knight, two swords")]
    [TestCase(13, 5, 0, 0, 1, false, false, true, TestName = "Duel Master, staff and sword")]
    [TestCase(25, 0, 0, 0, 1, false, false, true, TestName = "Fist Master, two gloves")]
    public async Task SecondWeaponNeedsAClassForItAsync(byte classNumber, byte wornGroup, byte wornSlot, byte group, byte slot, bool onlySlot, bool ammunition, bool allowed)
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.SelectedCharacter!.CharacterClass!.Number = classNumber;
        var worn = CreateHandItem(player, wornGroup, 1, [wornSlot]);
        await player.Inventory!.AddItemAsync(wornSlot, worn).ConfigureAwait(false);
        var item = CreateHandItem(player, group, 2, onlySlot ? [slot] : [0, 1]);
        item.Definition!.IsAmmunition = ammunition;
        const byte bagSlot = 12;
        await player.Inventory.AddItemAsync(bagSlot, item).ConfigureAwait(false);

        await new MoveItemAction().MoveItemAsync(player, bagSlot, Storages.Inventory, slot, Storages.Inventory).ConfigureAwait(false);

        Assert.That(player.Inventory.GetItem(slot) == item, Is.EqualTo(allowed));
        Assert.That(player.Inventory.GetItem(bagSlot) == item, Is.EqualTo(!allowed), "a refused item stays in the bag");
    }

    private static ItemDefinition CreateBlade(HNMO.Persistence.IContext context)
    {
        var definition = context.CreateNew<ItemDefinition>();
        definition.Group = 0;
        definition.Number = 5;
        definition.Name = "Blade";
        definition.Width = 1;
        definition.Height = 3;
        definition.Durability = 39;
        definition.MaximumItemLevel = 15;
        definition.MaximumSockets = 4;
        definition.Skill = context.CreateNew<Skill>();
        return definition;
    }

    private static Item CreateHandItem(Player player, byte group, short number, List<int> slots)
    {
        var definitionMock = new Mock<ItemDefinition>();
        definitionMock.SetupAllProperties();
        definitionMock.Setup(d => d.QualifiedCharacters).Returns(new List<CharacterClass> { player.SelectedCharacter!.CharacterClass! });
        definitionMock.Setup(d => d.PossibleItemOptions).Returns(new List<ItemOptionDefinition>());
        definitionMock.Setup(d => d.PossibleItemSetGroups).Returns(new List<ItemSetGroup>());
        definitionMock.Setup(d => d.BasePowerUpAttributes).Returns(new List<ItemBasePowerUpDefinition>());
        definitionMock.Setup(d => d.Requirements).Returns(new List<AttributeRequirement>());
        var slotTypeMock = new Mock<ItemSlotType>();
        slotTypeMock.Setup(s => s.ItemSlots).Returns(slots);
        definitionMock.Setup(d => d.ItemSlot).Returns(slotTypeMock.Object);
        var definition = definitionMock.Object;
        definition.Group = group;
        definition.Number = number;
        definition.Width = 1;
        definition.Height = 2;
        definition.Durability = 100;

        var itemMock = new Mock<Item>();
        itemMock.SetupAllProperties();
        itemMock.Setup(i => i.ItemOptions).Returns(new List<ItemOptionLink>());
        itemMock.Setup(i => i.ItemSetGroups).Returns(new List<ItemOfItemSet>());
        itemMock.Object.Definition = definition;
        itemMock.Object.Durability = 100;
        return itemMock.Object;
    }
}
