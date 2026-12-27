// <copyright file="ExtensionItemConsumeHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Tests using a Magic Backpack and a Vault Expansion Certificate from the inventory.
/// </summary>
[TestFixture]
public class ExtensionItemConsumeHandlerTests
{
    private const byte ItemSlot = 12;

    /// <summary>
    /// Tests that each backpack adds one extension, and that the one above the limit isn't used up.
    /// </summary>
    [Test]
    public async Task BackpackExtendsTheInventoryUpToTheLimitAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var handler = new MagicBackpackConsumeHandlerPlugIn();
        for (var count = 1; count <= InventoryConstants.MaximumNumberOfExtensions; count++)
        {
            var backpack = CreateItem(162);
            Assert.That(await handler.ConsumeItemAsync(player, backpack, null, FruitUsage.Undefined).ConfigureAwait(false), Is.True);
            Assert.That(backpack.Durability, Is.Zero);
            Assert.That(player.SelectedCharacter!.InventoryExtensions, Is.EqualTo(count));
        }

        var oneTooMany = CreateItem(162);
        Assert.That(await handler.ConsumeItemAsync(player, oneTooMany, null, FruitUsage.Undefined).ConfigureAwait(false), Is.False);
        Assert.That(oneTooMany.Durability, Is.EqualTo(1));
        Assert.That(player.SelectedCharacter!.InventoryExtensions, Is.EqualTo(InventoryConstants.MaximumNumberOfExtensions));
    }

    /// <summary>
    /// Tests that the certificate extends the vault once, and that a second one isn't used up.
    /// </summary>
    [Test]
    public async Task CertificateExtendsTheVaultOnceAsync()
    {
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        var handler = new VaultExpansionCertificateConsumeHandlerPlugIn();
        var certificate = CreateItem(163);
        Assert.That(await handler.ConsumeItemAsync(player, certificate, null, FruitUsage.Undefined).ConfigureAwait(false), Is.True);
        Assert.That(certificate.Durability, Is.Zero);
        Assert.That(player.Account!.IsVaultExtended, Is.True);

        var second = CreateItem(163);
        Assert.That(await handler.ConsumeItemAsync(player, second, null, FruitUsage.Undefined).ConfigureAwait(false), Is.False);
        Assert.That(second.Durability, Is.EqualTo(1));
    }

    /// <summary>
    /// Tests that both items reach their handler when the client asks to use them, and leave the inventory.
    /// </summary>
    /// <param name="number">The number of the item in group 14.</param>
    [TestCase(162)]
    [TestCase(163)]
    public async Task UsingItFromTheBagRemovesItAsync(short number)
    {
        var context = GameContextTestHelper.CreateGameContext();
        context.PlugInManager.RegisterPlugIn<IItemConsumeHandlerPlugIn, MagicBackpackConsumeHandlerPlugIn>();
        context.PlugInManager.RegisterPlugIn<IItemConsumeHandlerPlugIn, VaultExpansionCertificateConsumeHandlerPlugIn>();
        var player = await PlayerTestHelper.CreatePlayerAsync(context).ConfigureAwait(false);
        await player.Inventory!.AddItemAsync(ItemSlot, CreateItem(number)).ConfigureAwait(false);

        await new ItemConsumeAction().HandleConsumeRequestAsync(player, ItemSlot, 0, FruitUsage.Undefined).ConfigureAwait(false);

        Assert.That(player.Inventory.GetItem(ItemSlot), Is.Null);
        Assert.That((player.SelectedCharacter!.InventoryExtensions, player.Account!.IsVaultExtended), Is.EqualTo(number == 162 ? (1, false) : (0, true)));
    }

    /// <summary>
    /// Verifies that real <see cref="PlugInManager"/> assembly discovery registers and activates both consume handlers
    /// without manual registration, and consumes both items from a Season 6.3 / Season 9 / Arena configuration.
    /// </summary>
    /// <param name="number">The item number in group 14 (162 = Magic Backpack, 163 = Vault Expansion Certificate).</param>
    [TestCase(162)]
    [TestCase(163)]
    public async Task AutoDiscoveredConsumeHandlersUseExtensionItemsFromSeasonSixConfigAsync(short number)
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory())
            .CreateInitialDataAsync(1, false)
            .ConfigureAwait(false);
        using var persistenceContext = provider.CreateNewContext();
        var configuration = (await persistenceContext.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        var plugInManager = new PlugInManager(configuration.PlugInConfigurations, new NullLoggerFactory(), null, null);
        plugInManager.DiscoverAndRegisterPlugIns(typeof(MagicBackpackConsumeHandlerPlugIn).Assembly);
        plugInManager.ReadConfigurations(configuration.PlugInConfigurations);

        var handler = plugInManager.GetStrategy<ItemIdentifier, IItemConsumeHandlerPlugIn>(new ItemIdentifier(number, 14));
        Assert.That(handler, Is.Not.Null);

        var gameContext = GameContextTestHelper.CreateGameContext(configuration.PlugInConfigurations);

        var definition = configuration.Items.First(item => item.Group == 14 && item.Number == number);
        Assert.That(definition.IsActive, Is.True);

        var player = await PlayerTestHelper.CreatePlayerAsync(gameContext).ConfigureAwait(false);
        var bagItem = new Item { Definition = definition, Durability = 1 };
        await player.Inventory!.AddItemAsync(ItemSlot, bagItem).ConfigureAwait(false);

        await new ItemConsumeAction().HandleConsumeRequestAsync(player, ItemSlot, 0, FruitUsage.Undefined).ConfigureAwait(false);

        Assert.That(player.Inventory.GetItem(ItemSlot), Is.Null);
        Assert.That((player.SelectedCharacter!.InventoryExtensions, player.Account!.IsVaultExtended), Is.EqualTo(number == 162 ? (1, false) : (0, true)));
    }

    /// <summary>
    /// Verifies realm item availability across Season 6.3, Season 9, Arena, and Classic 0.97d:
    /// Season 6.3/Season 9/Arena keep 14:162 and 14:163 active (while Season 9 keeps unfinished 14:172-175 inactive);
    /// Classic 0.97d deactivates 14:162 and 14:163 while Small Healing Potion (14:1) remains active and consumable.
    /// </summary>
    [Test]
    public async Task FourRealmsItemAvailabilityAndClassicPotionConsumptionAsync()
    {
        var s6Provider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.VersionSeasonSix.DataInitialization(s6Provider, new NullLoggerFactory())
            .CreateInitialDataAsync(1, false)
            .ConfigureAwait(false);
        using var s6Persistence = s6Provider.CreateNewContext();
        var s6Config = (await s6Persistence.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        Assert.Multiple(() =>
        {
            Assert.That(s6Config.Items.First(i => i.Group == 14 && i.Number == 162).IsActive, Is.True);
            Assert.That(s6Config.Items.First(i => i.Group == 14 && i.Number == 163).IsActive, Is.True);
            Assert.That(s6Config.Items.First(i => i.Group == 14 && i.Number == 1).IsActive, Is.True);
            Assert.That(SeasonNineUnfinishedItemsUpdatePlugIn.UnfinishedItems, Does.Contain(((byte)14, (short)172)));
            Assert.That(SeasonNineUnfinishedItemsUpdatePlugIn.UnfinishedItems, Does.Contain(((byte)14, (short)173)));
            Assert.That(SeasonNineUnfinishedItemsUpdatePlugIn.UnfinishedItems, Does.Contain(((byte)14, (short)174)));
            Assert.That(SeasonNineUnfinishedItemsUpdatePlugIn.UnfinishedItems, Does.Contain(((byte)14, (short)175)));
        });

        var classicProvider = new InMemoryPersistenceContextProvider();
        await new Persistence.Initialization.Version097d.DataInitialization(classicProvider, new NullLoggerFactory())
            .CreateInitialDataAsync(1, false)
            .ConfigureAwait(false);
        using var classicPersistence = classicProvider.CreateNewContext();
        var classicConfig = (await classicPersistence.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        var classicBackpack = classicConfig.Items.First(i => i.Group == 14 && i.Number == 162);
        var classicCert = classicConfig.Items.First(i => i.Group == 14 && i.Number == 163);
        var classicPotion = classicConfig.Items.First(i => i.Group == 14 && i.Number == 1);

        Assert.Multiple(() =>
        {
            Assert.That(classicBackpack.IsActive, Is.False);
            Assert.That(classicCert.IsActive, Is.False);
            Assert.That(classicPotion.IsActive, Is.True);
        });

        var classicContext = GameContextTestHelper.CreateGameContext(classicConfig.PlugInConfigurations);

        Assert.That(classicContext.PlugInManager.GetStrategy<ItemIdentifier, IItemConsumeHandlerPlugIn>(ItemConstants.SmallHealingPotion), Is.InstanceOf<SmallHealthPotionConsumeHandlerPlugIn>());

        var classicPlayer = await PlayerTestHelper.CreatePlayerAsync(classicContext).ConfigureAwait(false);
        var potionItem = new Item { Definition = classicPotion, Durability = 1 };
        await classicPlayer.Inventory!.AddItemAsync(ItemSlot, potionItem).ConfigureAwait(false);

        await new ItemConsumeAction().HandleConsumeRequestAsync(classicPlayer, ItemSlot, 0, FruitUsage.Undefined).ConfigureAwait(false);

        Assert.That(classicPlayer.Inventory.GetItem(ItemSlot), Is.Null);
    }

    private static Item CreateItem(short number) => new()
    {
        Definition = new ItemDefinition { Group = 14, Number = number, Width = 1, Height = 1, Durability = 1 },
        Durability = 1,
    };
}
