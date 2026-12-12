// <copyright file="EditAccountGiftDetectionK3Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.Web.AdminPanel.Pages;

/// <summary>
/// K3 review #2: the account editor treats any increase as a host-only gift, including changes to items that were
/// already there (a +0 item turned into +15 excellent), not only new items.
/// </summary>
[TestFixture]
public class EditAccountGiftDetectionK3Tests
{
    /// <summary>A +0 item turned into +15 with an excellent option is an improved item.</summary>
    [Test]
    public void APlusZeroItemTurnedIntoPlusFifteenExcellentIsCaught()
    {
        var (account, item) = NewAccountWithItem();
        var before = EditAccount.AccountSnapshot.Take(account);

        item.Level = 15;
        item.ItemOptions.Add(NewOption());

        var gifts = before.GiftsIn(account);
        Assert.That(gifts.NewItems, Is.Empty);
        Assert.That(gifts.ImprovedItems, Is.EqualTo(new[] { item }));
    }

    /// <summary>Each single increase is caught on its own: level, option, skill, sockets, durability, another item.</summary>
    /// <param name="change">The change.</param>
    [TestCase("level")]
    [TestCase("option")]
    [TestCase("skill")]
    [TestCase("socket")]
    [TestCase("durability")]
    [TestCase("definition")]
    public void EachIncreaseIsCaught(string change)
    {
        var (account, item) = NewAccountWithItem();
        var before = EditAccount.AccountSnapshot.Take(account);
        switch (change)
        {
            case "level": item.Level = 1; break;
            case "option": item.ItemOptions.Add(NewOption()); break;
            case "skill": item.HasSkill = true; break;
            case "socket": item.SocketCount = 1; break;
            case "durability": item.Durability = 255; break;
            default: item.Definition = new ItemDefinition { Name = "Other" }; break;
        }

        Assert.That(before.GiftsIn(account).ImprovedItems, Has.Count.EqualTo(1));
    }

    /// <summary>Negative control: no change, or a lower level, is not a gift.</summary>
    [Test]
    public void NoChangeOrALowerLevelIsNotAGift()
    {
        var (account, item) = NewAccountWithItem(level: 5);
        var before = EditAccount.AccountSnapshot.Take(account);
        Assert.That(before.GiftsIn(account).ImprovedItems, Is.Empty);

        item.Level = 3;
        var gifts = before.GiftsIn(account);
        Assert.That(gifts.ImprovedItems, Is.Empty);
        Assert.That(gifts.NewItems, Is.Empty);
    }

    /// <summary>A new item is a new item, not an improved one.</summary>
    [Test]
    public void ANewItemIsCaught()
    {
        var (account, _) = NewAccountWithItem();
        var before = EditAccount.AccountSnapshot.Take(account);
        var added = NewItem("Added");
        account.Vault!.Items.Add(added);

        Assert.That(before.GiftsIn(account).NewItems, Is.EqualTo(new[] { added }));
    }

    private static ItemOptionLink NewOption()
    {
        using var context = new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider().CreateNewContext();
        var link = context.CreateNew<ItemOptionLink>();
        link.ItemOption = context.CreateNew<IncreasableItemOption>();
        link.Level = 1;
        return link;
    }

    private static Item NewItem(string name)
    {
        using var context = new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider().CreateNewContext();
        var item = context.CreateNew<Item>();
        item.Definition = new ItemDefinition { Name = name };
        item.ItemSlot = 13;
        return item;
    }

    private static (Account Account, Item Item) NewAccountWithItem(byte level = 0)
    {
        using var context = new HNMO.Persistence.InMemory.InMemoryPersistenceContextProvider().CreateNewContext();
        var item = context.CreateNew<Item>();
        item.Definition = new ItemDefinition { Name = "Sword" };
        item.Level = level;
        item.Durability = 20;
        item.ItemSlot = 12;
        var account = context.CreateNew<Account>();
        account.LoginName = "k3-editor-test";
        account.Vault = context.CreateNew<ItemStorage>();
        account.Vault.Items.Add(item);
        return (account, item);
    }
}
