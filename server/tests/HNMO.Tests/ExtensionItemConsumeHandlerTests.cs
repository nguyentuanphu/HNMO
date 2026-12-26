// <copyright file="ExtensionItemConsumeHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;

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

    private static Item CreateItem(short number) => new()
    {
        Definition = new ItemDefinition { Group = 14, Number = number, Width = 1, Height = 1, Durability = 1 },
        Durability = 1,
    };
}
