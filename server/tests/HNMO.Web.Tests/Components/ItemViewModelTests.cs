// <copyright file="ItemViewModelTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Components;

using HNMO.DataModel;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.Shared.Components.ItemEdit;
using Moq;

/// <summary>
/// Regression tests for F-16: keeps compatible item options when changing definition and removes obsolete options asynchronously without sync-over-async.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ItemViewModelTests
{
    /// <summary>Changing <see cref="ItemViewModel.Definition"/> keeps options valid on the new definition and asynchronously deletes only incompatible or null options.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task SetDefinitionAsyncKeepsValidOptionsAndDeletesIncompatibleOptionsAsync()
    {
        var memoryProvider = new InMemoryPersistenceContextProvider();
        using var dataContext = memoryProvider.CreateNewContext();

        var sharedOption = dataContext.CreateNew<IncreasableItemOption>();
        sharedOption.OptionType = ItemOptionTypes.Excellent;
        sharedOption.Number = 1;

        var luckOption = dataContext.CreateNew<IncreasableItemOption>();
        luckOption.OptionType = ItemOptionTypes.Luck;
        luckOption.Number = 0;

        var incompatibleOption = dataContext.CreateNew<IncreasableItemOption>();
        incompatibleOption.OptionType = ItemOptionTypes.Excellent;
        incompatibleOption.Number = 99;

        var oldOptionDef = dataContext.CreateNew<ItemOptionDefinition>();
        oldOptionDef.PossibleOptions.Add(sharedOption);
        oldOptionDef.PossibleOptions.Add(luckOption);
        oldOptionDef.PossibleOptions.Add(incompatibleOption);

        var oldDef = dataContext.CreateNew<ItemDefinition>();
        oldDef.Name = "Old Sword";
        oldDef.MaximumItemLevel = 15;
        oldDef.Durability = 40;
        oldDef.PossibleItemOptions.Add(oldOptionDef);

        var newOptionDef = dataContext.CreateNew<ItemOptionDefinition>();
        newOptionDef.PossibleOptions.Add(sharedOption);
        newOptionDef.PossibleOptions.Add(luckOption);

        var newDef = dataContext.CreateNew<ItemDefinition>();
        newDef.Name = "New Sword";
        newDef.MaximumItemLevel = 15;
        newDef.Durability = 50;
        newDef.PossibleItemOptions.Add(newOptionDef);

        var keptLink = dataContext.CreateNew<ItemOptionLink>();
        keptLink.ItemOption = sharedOption;
        var keptLuckLink = dataContext.CreateNew<ItemOptionLink>();
        keptLuckLink.ItemOption = luckOption;
        var removedLink = dataContext.CreateNew<ItemOptionLink>();
        removedLink.ItemOption = incompatibleOption;

        var item = dataContext.CreateNew<Item>();
        item.Definition = oldDef;
        item.Level = 9;
        item.Durability = 30;
        item.ItemOptions.Add(keptLink);
        item.ItemOptions.Add(keptLuckLink);
        item.ItemOptions.Add(removedLink);

        var deleted = new List<ItemOptionLink>();
        var context = new Mock<IContext>();
        context.Setup(c => c.DeleteAsync(It.IsAny<ItemOptionLink>()))
            .Returns<ItemOptionLink>(async link =>
            {
                await Task.Yield();
                deleted.Add(link);
                return true;
            });

        var vm = new ItemViewModel(item, context.Object);
        await vm.SetDefinitionAsync(newDef).ConfigureAwait(false);

        Assert.That(item.ItemOptions, Contains.Item(keptLink), "Valid excellent option should be kept.");
        Assert.That(item.ItemOptions, Contains.Item(keptLuckLink), "Valid luck option should be kept.");
        Assert.That(item.ItemOptions, Does.Not.Contain(removedLink), "Incompatible option should be removed.");
        Assert.That(deleted, Is.EqualTo(new[] { removedLink }));
    }

    /// <summary>The amount goes up to the size which the stack rules allow, also when the item itself doesn't stack.</summary>
    [Test]
    public void TheAmountFollowsTheStackRules()
    {
        using var dataContext = new InMemoryPersistenceContextProvider().CreateNewContext();
        var definition = dataContext.CreateNew<ItemDefinition>();
        definition.Name = "Jewel";
        definition.Durability = 1;
        var item = dataContext.CreateNew<Item>();
        item.Definition = definition;
        item.Durability = 1;
        var vm = new ItemViewModel(item, dataContext);
        var former = ItemExtensions.StackLimit;
        try
        {
            ItemExtensions.StackLimit = _ => 20;
            vm.Amount = 15;
            Assert.That(item.Durability, Is.EqualTo(15));
            vm.Amount = 30;
            Assert.That(item.Durability, Is.EqualTo(20));

            // Without a rule a stack which exists can get smaller, but never bigger, and a single piece stays single.
            ItemExtensions.StackLimit = null;
            vm.Amount = 10;
            Assert.That(item.Durability, Is.EqualTo(10));
            vm.Amount = 30;
            Assert.That(item.Durability, Is.EqualTo(10));
            vm.Amount = 1;
            vm.Amount = 10;
            Assert.That(item.Durability, Is.EqualTo(1));
        }
        finally
        {
            ItemExtensions.StackLimit = former;
        }
    }

    /// <summary>Option removal paths (<see cref="ItemViewModel.SetHasLuckAsync"/>, <see cref="ItemOptionList.RemoveAsync"/>, and <see cref="SocketViewModel.SetOptionAsync"/>) execute asynchronously without blocking threads.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task AsyncOptionRemovalDeletesWithoutBlockingAsync()
    {
        var memoryProvider = new InMemoryPersistenceContextProvider();
        using var dataContext = memoryProvider.CreateNewContext();

        var luckOption = dataContext.CreateNew<IncreasableItemOption>();
        luckOption.OptionType = ItemOptionTypes.Luck;
        var excOption = dataContext.CreateNew<IncreasableItemOption>();
        excOption.OptionType = ItemOptionTypes.Excellent;
        excOption.Number = 2;
        var socketOption = dataContext.CreateNew<IncreasableItemOption>();
        socketOption.OptionType = ItemOptionTypes.SocketOption;
        socketOption.Number = 1;

        var socketOptionDef = dataContext.CreateNew<ItemOptionDefinition>();
        socketOptionDef.PossibleOptions.Add(socketOption);

        var luckDef = dataContext.CreateNew<ItemOptionDefinition>();
        luckDef.PossibleOptions.Add(luckOption);
        var excDef = dataContext.CreateNew<ItemOptionDefinition>();
        excDef.PossibleOptions.Add(excOption);

        var itemDef = dataContext.CreateNew<ItemDefinition>();
        itemDef.Name = "Socket Shield";
        itemDef.MaximumSockets = 1;
        itemDef.Durability = 20;
        itemDef.PossibleItemOptions.Add(luckDef);
        itemDef.PossibleItemOptions.Add(excDef);
        itemDef.PossibleItemOptions.Add(socketOptionDef);

        var luckLink = dataContext.CreateNew<ItemOptionLink>();
        luckLink.ItemOption = luckOption;
        var excLink = dataContext.CreateNew<ItemOptionLink>();
        excLink.ItemOption = excOption;
        var socketLink = dataContext.CreateNew<ItemOptionLink>();
        socketLink.ItemOption = socketOption;
        socketLink.Index = 0;
        socketLink.Level = 1;

        var item = dataContext.CreateNew<Item>();
        item.Definition = itemDef;
        item.SocketCount = 1;
        item.ItemOptions.Add(luckLink);
        item.ItemOptions.Add(excLink);
        item.ItemOptions.Add(socketLink);

        var deleted = new List<ItemOptionLink>();
        var context = new Mock<IContext>();
        context.Setup(c => c.DeleteAsync(It.IsAny<ItemOptionLink>()))
            .Returns<ItemOptionLink>(async link =>
            {
                await Task.Yield();
                deleted.Add(link);
                return true;
            });

        var vm = new ItemViewModel(item, context.Object);
        await vm.SetHasLuckAsync(false).ConfigureAwait(false);
        await ((ItemOptionList)vm.ExcellentOptions).RemoveAsync(excOption).ConfigureAwait(false);
        await vm.Sockets[0].SetOptionAsync(null).ConfigureAwait(false);

        Assert.That(item.ItemOptions, Is.Empty);
        Assert.That(deleted, Is.EqualTo(new[] { luckLink, excLink, socketLink }));
    }

    /// <summary>Lowering the number of sockets removes the options of the sockets which are gone, and only those.</summary>
    /// <param name="newCount">The new number of sockets.</param>
    /// <param name="expectedCount">The number of sockets the item has afterwards.</param>
    /// <returns>A task.</returns>
    [TestCase(1, 1)]
    [TestCase(0, 0)]
    [TestCase(-1, 0)]
    public async Task LoweringTheSocketCountRemovesTheOptionsOfTheGoneSocketsAsync(int newCount, int expectedCount)
    {
        using var dataContext = new InMemoryPersistenceContextProvider().CreateNewContext();
        var luckOption = dataContext.CreateNew<IncreasableItemOption>();
        luckOption.OptionType = ItemOptionTypes.Luck;
        var socketOption = dataContext.CreateNew<IncreasableItemOption>();
        socketOption.OptionType = ItemOptionTypes.SocketOption;

        // An option which the item definition doesn't offer (anymore) still works in the game, so it must go, too.
        var foreignOption = dataContext.CreateNew<IncreasableItemOption>();
        foreignOption.OptionType = ItemOptionTypes.SocketOption;

        var socketOptions = dataContext.CreateNew<ItemOptionDefinition>();
        socketOptions.PossibleOptions.Add(socketOption);
        var definition = dataContext.CreateNew<ItemDefinition>();
        definition.Name = "Socket Shield";
        definition.MaximumSockets = 3;
        definition.PossibleItemOptions.Add(socketOptions);

        var item = dataContext.CreateNew<Item>();
        item.Definition = definition;
        item.SocketCount = 3;
        var luckLink = dataContext.CreateNew<ItemOptionLink>();
        luckLink.ItemOption = luckOption;
        luckLink.Index = 2;
        item.ItemOptions.Add(luckLink);
        var socketLinks = new List<ItemOptionLink>();
        foreach (var option in new[] { socketOption, socketOption, foreignOption })
        {
            var link = dataContext.CreateNew<ItemOptionLink>();
            link.ItemOption = option;
            link.Index = socketLinks.Count;
            link.Level = 1;
            socketLinks.Add(link);
            item.ItemOptions.Add(link);
        }

        var deleted = new List<ItemOptionLink>();
        var context = new Mock<IContext>();
        context.Setup(c => c.DeleteAsync(It.IsAny<ItemOptionLink>()))
            .Returns<ItemOptionLink>(link =>
            {
                deleted.Add(link);
                return ValueTask.FromResult(true);
            });
        var viewModel = new ItemViewModel(item, context.Object);

        await viewModel.SetSocketCountAsync(newCount).ConfigureAwait(false);

        Assert.That(item.SocketCount, Is.EqualTo(expectedCount));
        Assert.That(deleted, Is.EqualTo(socketLinks.Skip(expectedCount)));
        Assert.That(item.ItemOptions, Is.EquivalentTo(socketLinks.Take(expectedCount).Prepend(luckLink)));
        Assert.That(viewModel.Sockets, Has.Count.EqualTo(3), "The view model keeps one entry per possible socket.");

        // Raising the number again offers empty sockets.
        await viewModel.SetSocketCountAsync(3).ConfigureAwait(false);
        Assert.That(viewModel.Sockets.Count(socket => socket.OptionLink is not null), Is.EqualTo(expectedCount));
    }
}
