// <copyright file="MemoryRepositoryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory.Tests;

using HNMO.DataModel.Entities;

/// <summary>Tests the repositories in memory and their provider.</summary>
[TestFixture]
internal class MemoryRepositoryTests
{
    /// <summary>The model type and its stored class have one repository, which is made only once, also by many threads.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EachTypeHasOneRepositoryAsync()
    {
        var provider = new InMemoryRepositoryProvider();
        var found = await Task.WhenAll(Enumerable.Range(0, 64).Select(i => Task.Run(() => provider.GetRepository(i % 2 == 0 ? typeof(Item) : typeof(BasicModel.Item))))).ConfigureAwait(false);
        Assert.That(found[0], Is.InstanceOf<MemoryRepository<BasicModel.Item>>());
        Assert.That(found, Has.All.SameAs(found[0]));
        Assert.That(provider.GetRepository(typeof(Account)), Is.Not.SameAs(found[0]));
        Assert.That(provider.GetRepository(typeof(MemoryRepositoryTests)), Is.Null);
    }

    /// <summary>A lookup by the type gives an adapter which changes the same objects.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AdapterUsesTheSameObjectsAsync()
    {
        var provider = new InMemoryRepositoryProvider();
        var adapter = (InMemoryRepositoryAdapter<Item>)provider.GetRepository<Item>()!;
        var item = new BasicModel.Item { Id = Guid.NewGuid() };
        adapter.Add(item.Id, item);
        var repository = provider.GetRepository(typeof(Item))!;
        Assert.That(await repository.GetByIdAsync(item.Id).ConfigureAwait(false), Is.SameAs(item));
        Assert.That(await adapter.GetByIdAsync(item.Id).ConfigureAwait(false), Is.SameAs(item));
        Assert.That((await adapter.GetAllAsync().ConfigureAwait(false)).Single(), Is.SameAs(item));

        var oldId = item.Id;
        item.Id = Guid.NewGuid();
        adapter.OnSaveChanges();
        Assert.That(await adapter.GetByIdAsync(oldId).ConfigureAwait(false), Is.Null);
        Assert.That(await adapter.DeleteAsync(item.Id).ConfigureAwait(false), Is.True);
        Assert.That(await adapter.DeleteAsync(item.Id).ConfigureAwait(false), Is.False);
        Assert.That(await repository.GetAllAsync().ConfigureAwait(false), Is.Empty);
        Assert.That(provider.GetRepository<MemoryRepositoryTests>(), Is.Null);
    }

    /// <summary>A refused object still counts as new (section 5.3), so the save after it moves the first one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RefusedObjectStillCountsAsNewAsync()
    {
        var repository = new MemoryRepository<BasicModel.Item>();
        var first = new BasicModel.Item();
        repository.Add(Guid.Empty, first);
        repository.OnSaveChanges();
        var newId = Guid.NewGuid();
        first.Id = newId;
        repository.OnSaveChanges();
        Assert.That(await repository.GetByIdAsync(Guid.Empty).ConfigureAwait(false), Is.SameAs(first), "Nothing is new.");

        repository.Add(Guid.Empty, new BasicModel.Item());
        repository.OnSaveChanges();
        Assert.That(await repository.GetByIdAsync(newId).ConfigureAwait(false), Is.SameAs(first));
        Assert.That(await repository.GetByIdAsync(Guid.Empty).ConfigureAwait(false), Is.Null);
    }

    /// <summary>An object which was deleted before the save isn't added again.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeletedObjectIsNotSavedAsync()
    {
        var repository = new MemoryRepository<BasicModel.Item>();
        var item = new BasicModel.Item { Id = Guid.NewGuid() };
        repository.Add(item.Id, item);
        Assert.That(await repository.DeleteAsync(item.Id).ConfigureAwait(false), Is.True);
        item.Id = Guid.NewGuid();
        repository.OnSaveChanges();
        Assert.That(await repository.GetAllAsync().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>Threads may add, read, save and delete at the same time; the list which one reads doesn't change under it.</summary>
    /// <remarks>A save of another thread can come before the new identifier. Then the object stays under its first one, which the spec wants.</remarks>
    /// <returns>The task.</returns>
    [Test]
    public async Task ThreadsCanWorkAtTheSameTimeAsync()
    {
        var repository = new MemoryRepository<BasicModel.Item>();
        await Task.WhenAll(Enumerable.Range(0, 8).Select(worker => Task.Run(async () =>
        {
            for (var i = 0; i < 300; i++)
            {
                var item = new BasicModel.Item { Id = Guid.NewGuid() };
                repository.Add(item.Id, item);
                item.Id = Guid.NewGuid();
                _ = (await repository.GetAllAsync().ConfigureAwait(false)).Count(x => x.Id == item.Id);
                repository.OnSaveChanges();
                if (i % 3 == 0)
                {
                    Assert.That(await repository.DeleteAsync(item).ConfigureAwait(false), Is.True);
                }
            }
        }))).ConfigureAwait(false);
        repository.OnSaveChanges();
        var all = (await repository.GetAllAsync().ConfigureAwait(false)).ToList();
        Assert.That(all, Has.Count.EqualTo(8 * 200));
        Assert.That(all, Is.Unique);
    }
}
