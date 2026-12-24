// <copyright file="MuItemStorageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.ItemEditor;

using Bunit;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.Web.ItemEditor;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.AspNetCore.Components.Web;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>
/// Tests of the shown item box: which items it shows, and moving them with the keys.
/// </summary>
[TestFixture]
public sealed class MuItemStorageTests
{
    /// <summary>The personal store shows its 32 places; the place after it belongs to something else.</summary>
    [Test]
    public void PersonalStoreShowsOnlyItsOwnPlaces()
    {
        using var context = new BunitContext();
        var storage = CreateStorage(CreateItem(203), CreateItem(204), CreateItem(235), CreateItem(236));

        var cut = Render(context, storage, StorageType.PersonalStore, false, null);

        Assert.That(cut.FindComponents<MuItem>().Select(item => item.Instance.Model.Item.ItemSlot), Is.EquivalentTo(new[] { 204, 235 }));
    }

    /// <summary>The keys move an item, but never onto another one.</summary>
    /// <param name="key">The pressed key.</param>
    /// <param name="expectedSlot">The expected slot.</param>
    [TestCase("ArrowRight", 23)]
    [TestCase("d", 23)]
    [TestCase("ArrowLeft", 20)]
    [TestCase("a", 20)]
    [TestCase("ArrowDown", 29)]
    [TestCase("s", 29)]
    [TestCase("ArrowUp", 13)]
    [TestCase("w", 13)]
    public void KeysNeverPutTwoItemsOnOnePlace(string key, int expectedSlot)
    {
        using var context = new BunitContext();
        var item = CreateItem(21);
        var cut = Render(context, CreateStorage(item, CreateItem(22)), StorageType.Inventory, false, item);

        cut.FindAll(".mu-item-selector")[0].KeyDown(new KeyboardEventArgs { Key = key });

        Assert.That(item.ItemSlot, Is.EqualTo(expectedSlot));
    }

    /// <summary>In a storage which is only shown, the keys don't move anything, as the mouse doesn't.</summary>
    [Test]
    public void KeysDontMoveInAReadOnlyStorage()
    {
        using var context = new BunitContext();
        var item = CreateItem(21);
        var cut = Render(context, CreateStorage(item), StorageType.Inventory, true, item);

        cut.Find(".mu-item-selector").KeyDown(new KeyboardEventArgs { Key = "ArrowRight" });

        Assert.That(item.ItemSlot, Is.EqualTo(21));
    }

    private static IRenderedComponent<CascadingValue<EditContext>> Render(BunitContext context, ItemStorage storage, StorageType storageType, bool isReadOnly, Item? selectedItem) =>
        context.Render<CascadingValue<EditContext>>(parameters => parameters
            .Add(cascade => cascade.Value, new EditContext(storage))
            .AddChildContent<CascadingValue<bool>>(readOnly => readOnly
                .Add(cascade => cascade.Name, "IsReadOnly")
                .Add(cascade => cascade.Value, isReadOnly)
                .AddChildContent<MuItemStorage>(box => box
                    .Add(component => component.Value, storage)
                    .Add(component => component.ValueExpression, () => storage)
                    .Add(component => component.SelectedItem, selectedItem)
                    .Add(component => component.StorageType, storageType))));

    private static BasicModel.ItemStorage CreateStorage(params Item[] items)
    {
        var storage = new BasicModel.ItemStorage();
        foreach (var item in items)
        {
            storage.Items.Add(item);
        }

        return storage;
    }

    private static BasicModel.Item CreateItem(byte slot) => new()
    {
        ItemSlot = slot,
        Definition = new BasicModel.ItemDefinition { Name = "Test", Width = 1, Height = 1 },
    };
}
