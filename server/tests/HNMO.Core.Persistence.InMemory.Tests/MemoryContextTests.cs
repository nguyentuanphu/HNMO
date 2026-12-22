// <copyright file="MemoryContextTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>Tests the contexts in memory with the vectors INM-01 to INM-08.</summary>
[TestFixture]
internal class MemoryContextTests
{
    private static readonly Guid FirstId = new("01950000-0000-7000-8000-000000000001");

    private InMemoryPersistenceContextProvider _provider = null!;
    private IContext _context = null!;

    /// <summary>Creates an empty provider.</summary>
    [SetUp]
    public void SetUp()
    {
        this._provider = new InMemoryPersistenceContextProvider();
        this._context = this._provider.CreateNewContext();
    }

    /// <summary>Removes the context.</summary>
    [TearDown]
    public void TearDown() => this._context.Dispose();

    /// <summary>INM-01: contexts share their objects before a save, and an old context keeps its objects when the data is made anew.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Inm01ContextsShareTheirObjectsAsync()
    {
        var account = this._context.CreateNew<Account>();
        account.LoginName = "hero1";
        using var second = this._provider.CreateNewContext();
        Assert.That((await second.GetAsync<Account>().ConfigureAwait(false)).Single(), Is.SameAs(account));

        var oldRepositories = this._provider.RepositoryProvider;
        await this._provider.ReCreateDatabaseAsync().ConfigureAwait(false);
        using var third = this._provider.CreateNewContext();
        Assert.That(await third.GetAsync<Account>().ConfigureAwait(false), Is.Empty);
        Assert.That(this._provider.RepositoryProvider, Is.Not.SameAs(oldRepositories));
        Assert.That((await second.GetAsync<Account>().ConfigureAwait(false)).Single(), Is.SameAs(account));
    }

    /// <summary>INM-02: a new object has an identifier at once, and a save takes over another one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Inm02SaveTakesOverAChangedIdentifierAsync()
    {
        var id = new Guid("01950000-aaaa-7bbb-8ccc-ddddeeeeffff");
        var account = this._context.CreateNew<Account>();
        var initialId = account.GetId();
        Assert.That(initialId, Is.Not.EqualTo(Guid.Empty));
        Assert.That(await this._context.GetByIdAsync<Account>(initialId).ConfigureAwait(false), Is.SameAs(account));

        SetId(account, id);
        Assert.That(await this._context.GetByIdAsync<Account>(id).ConfigureAwait(false), Is.Null, "Before the save it stands under its first identifier.");
        Assert.That(await this._context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        Assert.That(await this._context.GetByIdAsync<Account>(id).ConfigureAwait(false), Is.SameAs(account));
        Assert.That(await this._context.GetByIdAsync<Account>(initialId).ConfigureAwait(false), Is.Null);
    }

    /// <summary>Only the first save looks for another identifier.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LaterChangeOfTheIdentifierIsNotSeenAsync()
    {
        var account = this._context.CreateNew<Account>();
        var initialId = account.GetId();
        await this._context.SaveChangesAsync().ConfigureAwait(false);
        SetId(account, FirstId);
        await this._context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(await this._context.GetByIdAsync<Account>(initialId).ConfigureAwait(false), Is.SameAs(account));
        Assert.That(await this._context.GetByIdAsync<Account>(FirstId).ConfigureAwait(false), Is.Null);
    }

    /// <summary>INM-03: an object can get its identifier at its creation, but not the empty one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Inm03ObjectGetsTheGivenIdentifierAsync()
    {
        var id = new Guid("01950000-1234-7567-89ab-cdef01234567");
        Assert.That(() => this._context.CreateNewWithId(typeof(Item), Guid.Empty), Throws.ArgumentException);
        Assert.That(await this._context.GetAsync<Item>().ConfigureAwait(false), Is.Empty);

        var item = this._context.CreateNewWithId(typeof(Item), id);
        Assert.That(item.GetId(), Is.EqualTo(id));
        Assert.That(await this._context.GetByIdAsync<Item>(id).ConfigureAwait(false), Is.SameAs(item));
        Assert.That(await this._context.GetByIdAsync(id, typeof(Item)).ConfigureAwait(false), Is.SameAs(item));
    }

    /// <summary>A type without a stored class can't get an identifier.</summary>
    [Test]
    public void TypeWithoutStoredClassGetsNoIdentifier()
        => Assert.That(() => this._context.CreateNewWithId(typeof(MemoryContextTests), FirstId), Throws.ArgumentException);

    /// <summary>INM-04: a save fails when a new object has the identifier of another one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Inm04IdentifierInUseIsRefusedAsync()
    {
        var first = this._context.CreateNew<Account>();
        SetId(first, FirstId);
        first.LoginName = "first";
        await this._context.SaveChangesAsync().ConfigureAwait(false);
        var second = this._context.CreateNew<Account>();
        var secondId = second.GetId();
        SetId(second, FirstId);
        second.LoginName = "second";
        for (var i = 0; i < 2; i++)
        {
            Assert.That(
                async () => await this._context.SaveChangesAsync().ConfigureAwait(false),
                Throws.InvalidOperationException.With.Message.EqualTo($"Duplicate ID {FirstId}. Existing: first, Wanted to add: second"),
                "The object is still new after the error.");
        }

        Assert.That(await this._context.GetByIdAsync<Account>(FirstId).ConfigureAwait(false), Is.SameAs(first));
        Assert.That(await this._context.GetByIdAsync<Account>(secondId).ConfigureAwait(false), Is.SameAs(second));
    }

    /// <summary>A new object with an identifier in use is dropped (section 5.3).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SecondObjectWithTheSameIdentifierIsDroppedAsync()
    {
        var first = this._context.CreateNewWithId(typeof(Item), FirstId);
        Assert.That(this._context.CreateNewWithId(typeof(Item), FirstId), Is.Not.SameAs(first));
        Assert.That((await this._context.GetAsync<Item>().ConfigureAwait(false)).Single(), Is.SameAs(first));
    }

    /// <summary>INM-05: of two attached objects without an identifier only the first is kept.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Inm05SecondObjectWithoutIdentifierIsDroppedAsync()
    {
        var first = new BasicModel.Item();
        this._context.Attach(first);
        this._context.Attach(new BasicModel.Item());
        Assert.That(await this._context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        Assert.That((await this._context.GetAsync<Item>().ConfigureAwait(false)).Single(), Is.SameAs(first));
    }

    /// <summary>INM-06: a known object can be deleted, an unknown one can't.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Inm06OnlyAKnownObjectIsDeletedAsync()
    {
        var account = this._context.CreateNew<Account>();
        await this._context.SaveChangesAsync().ConfigureAwait(false);
        var unknown = new BasicModel.Account { Id = new("01950000-9999-7999-8999-999999999999") };
        Assert.That(await this._context.DeleteAsync(unknown).ConfigureAwait(false), Is.False);
        Assert.That(await this._context.DeleteAsync(account).ConfigureAwait(false), Is.True);
        Assert.That(await this._context.GetByIdAsync<Account>(account.GetId()).ConfigureAwait(false), Is.Null);
        Assert.That(await this._context.DeleteAsync(account).ConfigureAwait(false), Is.False);
    }

    /// <summary>INM-06 and section 5.3: to delete an unknown object removes the one with the empty identifier.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Inm06UnknownObjectDeletesTheOneWithoutIdentifierAsync()
    {
        this._context.Attach(new BasicModel.Account());
        var unknown = new BasicModel.Account { Id = FirstId };
        Assert.That(await this._context.DeleteAsync(unknown).ConfigureAwait(false), Is.True);
        Assert.That(await this._context.GetAsync<Account>().ConfigureAwait(false), Is.Empty);
    }

    /// <summary>INM-07: a detached object is gone, though the result says no, and a context never has changes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Inm07DetachedObjectIsGoneAsync()
    {
        var account = this._context.CreateNew<Account>();
        Assert.That(this._context.HasChanges, Is.False);
        await this._context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(this._context.Detach(account), Is.False);
        Assert.That(await this._context.GetByIdAsync<Account>(account.GetId()).ConfigureAwait(false), Is.Null);
    }

    /// <summary>INM-08: a blocked context doesn't save anymore, and it can't be opened again.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task Inm08BlockedContextDoesNotSaveAsync()
    {
        var context = (InMemoryContext)this._context;
        var saves = 0;
        context.SavedChanges += (_, _) => saves++;
        Assert.That(context.SaveChanges(), Is.True);
        Assert.That((context.SavesBlocked, saves), Is.EqualTo((false, 1)));

        var account = context.CreateNew<Account>();
        SetId(account, FirstId);
        context.BlockSaves();
        context.BlockSaves();
        Assert.That(context.SavesBlocked, Is.True);
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.False);
        Assert.That(context.SaveChanges(), Is.False);
        Assert.That(saves, Is.EqualTo(1));
        Assert.That(await context.GetByIdAsync<Account>(FirstId).ConfigureAwait(false), Is.Null);

        using var other = this._provider.CreateNewContext();
        Assert.That(await other.SaveChangesAsync().ConfigureAwait(false), Is.True, "Only the one context is blocked.");
    }

    /// <summary>The objects come back in the order of their creation, which the ranking of the characters needs (INM-11). After a deletion, the order is open.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ObjectsKeepTheirOrderAsync()
    {
        var items = Enumerable.Range(0, 100).Select(_ => this._context.CreateNew<Item>()).ToList();
        Assert.That(await this._context.GetAsync<Item>().ConfigureAwait(false), Is.EqualTo(items));
        Assert.That(await this._context.GetAsync(typeof(Item)).ConfigureAwait(false), Is.EqualTo(items));
    }

    /// <summary>Each type is supported, and a context can be made for each purpose.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ConfigurationContextFindsTheConfigurationAsync()
    {
        using var context = this._provider.CreateNewConfigurationContext();
        Assert.That(context.IsSupporting(typeof(MemoryContextTests)), Is.True);
        Assert.That(await context.GetDefaultGameConfigurationIdAsync().ConfigureAwait(false), Is.Null);
        var configuration = this._context.CreateNew<GameConfiguration>();
        Assert.That(await context.GetDefaultGameConfigurationIdAsync().ConfigureAwait(false), Is.EqualTo(configuration.GetId()));
        using var ofConfiguration = this._provider.CreateNewContext(configuration);
        using var ofTrade = this._provider.CreateNewTradeContext();
        foreach (var other in new[] { ofConfiguration, ofTrade })
        {
            Assert.That((await other.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single(), Is.SameAs(configuration));
        }
    }

    /// <summary>The database in memory is always there and up to date (section 4.3).</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DatabaseIsAlwaysReadyAsync()
    {
        IMigratableDatabaseContextProvider provider = this._provider;
        this._context.CreateNew<Account>();
        Assert.That(await provider.DatabaseExistsAsync().ConfigureAwait(false), Is.True);
        Assert.That(await provider.IsDatabaseUpToDateAsync().ConfigureAwait(false), Is.True);
        Assert.That(await provider.CanConnectToDatabaseAsync().ConfigureAwait(false), Is.True);
        Assert.That(await provider.ShouldDoAutoSchemaUpdateAsync().ConfigureAwait(false), Is.True);
        await provider.ApplyAllPendingUpdatesAsync().ConfigureAwait(false);
        await provider.WaitForUpdatedDatabaseAsync().ConfigureAwait(false);
        provider.ResetCache();
        Assert.That((await this._context.GetAsync<Account>().ConfigureAwait(false)).Count(), Is.EqualTo(1));
    }

    private static void SetId(object item, Guid id) => ((IIdentifiable)item).Id = id;
}
