// <copyright file="EmptyItemCleanupTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using Moq;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Services;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests for <see cref="EmptyItemCleanup"/>.
/// </summary>
[TestFixture]
public class EmptyItemCleanupTests
{
    /// <summary>
    /// Items without a definition are removed from the vault and the inventories of an account and deleted;
    /// items with a definition stay.
    /// </summary>
    [Test]
    public async Task RemovesItemsWithoutDefinitionFromAccountAsync()
    {
        var vault = new BasicModel.ItemStorage();
        var inventory = new BasicModel.ItemStorage();
        var character = new BasicModel.Character { Inventory = inventory };
        var account = new BasicModel.Account { Vault = vault };
        account.Characters.Add(character);

        var realItem = new BasicModel.Item { Id = Guid.NewGuid(), Definition = new BasicModel.ItemDefinition(), ItemSlot = 12 };
        var emptyInVault = new BasicModel.Item { Id = Guid.NewGuid(), ItemSlot = 0 };
        var emptyInInventory = new BasicModel.Item { Id = Guid.NewGuid(), ItemSlot = 13 };
        vault.Items.Add(emptyInVault);
        inventory.Items.Add(realItem);
        inventory.Items.Add(emptyInInventory);

        var context = new Mock<IContext>();
        context.Setup(c => c.DeleteAsync(It.IsAny<DataModel.Entities.Item>())).ReturnsAsync(true);

        var removed = await EmptyItemCleanup.RemoveAsync(account, context.Object).ConfigureAwait(false);

        Assert.That(removed, Is.EqualTo(2));
        Assert.That(vault.Items, Is.Empty);
        Assert.That(inventory.Items, Is.EquivalentTo(new[] { realItem }));
        context.Verify(c => c.DeleteAsync<DataModel.Entities.Item>(emptyInVault), Times.Once);
        context.Verify(c => c.DeleteAsync<DataModel.Entities.Item>(emptyInInventory), Times.Once);
        context.Verify(c => c.DeleteAsync<DataModel.Entities.Item>(realItem), Times.Never);
    }

    /// <summary>
    /// An item whose definition is saved, but isn't in the loaded configuration, is a real item of a player and stays.
    /// </summary>
    [Test]
    public async Task KeepsItemWhoseDefinitionCouldNotBeLoadedAsync()
    {
        var context = new Mock<IContext>();
        var inventory = new BasicModel.ItemStorage();
        inventory.Items.Add(new SavedItem { DefinitionId = Guid.NewGuid() });

        Assert.That(await EmptyItemCleanup.RemoveAsync(inventory, context.Object).ConfigureAwait(false), Is.Zero);
        Assert.That(inventory.Items, Has.Count.EqualTo(1));
        context.Verify(c => c.DeleteAsync(It.IsAny<DataModel.Entities.Item>()), Times.Never);
    }

    /// <summary>
    /// Nothing happens for a model without item storages or without empty items.
    /// </summary>
    [Test]
    public async Task KeepsEverythingElseAsync()
    {
        var context = new Mock<IContext>();
        var inventory = new BasicModel.ItemStorage();
        inventory.Items.Add(new BasicModel.Item { Definition = new BasicModel.ItemDefinition() });

        Assert.That(await EmptyItemCleanup.RemoveAsync(new object(), context.Object).ConfigureAwait(false), Is.Zero);
        Assert.That(await EmptyItemCleanup.RemoveAsync(null, context.Object).ConfigureAwait(false), Is.Zero);
        Assert.That(await EmptyItemCleanup.RemoveAsync(new BasicModel.Character { Inventory = inventory }, context.Object).ConfigureAwait(false), Is.Zero);
        Assert.That(inventory.Items, Has.Count.EqualTo(1));
        context.Verify(c => c.DeleteAsync(It.IsAny<DataModel.Entities.Item>()), Times.Never);
    }

    private sealed class SavedItem : BasicModel.Item
    {
        public Guid? DefinitionId { get; set; }
    }
}
