// <copyright file="SavingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Collections.Generic;
using System.Threading;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests the wrapper around the contexts with a real database.</summary>
[TestFixture]
public class SavingTests
{
    private readonly TestRepositories _repositories = new();
    private readonly List<string> _published = [];
    private readonly List<(object? Parent, string? List)> _owners = [];
    private TestDatabase _database = null!;
    private ItemDefinition _definition = null!;

    /// <summary>Creates the database.</summary>
    /// <returns>The task.</returns>
    [OneTimeSetUp]
    public async Task CreateDatabaseAsync()
    {
        this._database = await TestDatabase.CreateAsync().ConfigureAwait(false);
        await this._database.CreateHnmoTablesAsync().ConfigureAwait(false);
        using var context = this.OpenAll();
        this._definition = (ItemDefinition)context.CreateNew<HNMO.DataModel.Configuration.Items.ItemDefinition>();
        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    /// <summary>Deletes the database.</summary>
    /// <returns>The task.</returns>
    [OneTimeTearDown]
    public async Task DeleteDatabaseAsync()
    {
        if (this._database is { } database)
        {
            await database.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Forgets what the last test published.</summary>
    [SetUp]
    public void Forget()
    {
        this._published.Clear();
        this._owners.Clear();
    }

    /// <summary>Objects are created, with an identifier which is given or generated.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ObjectsAreCreatedAsync()
    {
        using var context = this.OpenAccounts();
        var id = Guid.NewGuid();
        Assert.That(context.HasChanges, Is.False);
        var storage = context.CreateNew<HNMO.DataModel.Entities.ItemStorage>();
        var other = (ItemStorage)context.CreateNewWithId(typeof(HNMO.DataModel.Entities.ItemStorage), id);
        Assert.That((storage.GetId() == Guid.Empty, other.Id, context.HasChanges), Is.EqualTo((false, id, true)));
        Assert.That(() => context.CreateNewWithId(typeof(ItemStorage), Guid.Empty), Throws.ArgumentException);
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        Assert.That(context.HasChanges, Is.False);
        Assert.That(await this.CountAsync<ItemStorage>(x => x.Id == id || x.Id == storage.GetId()).ConfigureAwait(false), Is.EqualTo(2));
        Assert.That(new[] { typeof(HNMO.DataModel.Entities.Item), typeof(Item), typeof(HNMO.DataModel.Configuration.MonsterDefinition), typeof(string) }.Select(context.IsSupporting), Is.EqualTo(new[] { true, true, false, false }));
        Assert.That(await context.DeleteAsync(this._definition).ConfigureAwait(false), Is.False, "The context has no definitions.");
    }

    /// <summary>The repositories load into the context which asks.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RepositoriesKnowTheContextAsync()
    {
        using var context = this.OpenAccounts();
        var item = new Item { Id = Guid.NewGuid() };
        this._repositories.Objects[typeof(HNMO.DataModel.Entities.Item)] = item;
        Assert.That(await context.GetByIdAsync<HNMO.DataModel.Entities.Item>(item.Id).ConfigureAwait(false), Is.SameAs(item));
        Assert.That(await context.GetByIdAsync<HNMO.DataModel.Entities.Item>(Guid.NewGuid()).ConfigureAwait(false), Is.Null);
        Assert.That(await context.GetAsync<HNMO.DataModel.Entities.Item>().ConfigureAwait(false), Is.EqualTo(new[] { item }));
        Assert.That(this._repositories.Contexts, Is.EqualTo(new[] { context, context, context }));
        Assert.That(this._repositories.ContextStack.GetCurrentContext(), Is.Null);
        Assert.That(async () => await context.GetAsync<string>().ConfigureAwait(false), Throws.InstanceOf<RepositoryNotFoundException>());
    }

    /// <summary>CTX-10: a deleted account takes with it what it owns, but not the shared definitions.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task OwnedObjectsAreDeletedAsync()
    {
        using var context = this.OpenAll();
        var characterClass = context.CreateNew<HNMO.DataModel.Configuration.CharacterClass>();
        var skill = context.CreateNew<HNMO.DataModel.Configuration.Skill>();
        var attribute = context.CreateNew<HNMO.AttributeSystem.AttributeDefinition>();
        var option = context.CreateNew<HNMO.DataModel.Configuration.Items.IncreasableItemOption>();
        var account = context.CreateNew<HNMO.DataModel.Entities.Account>();
        account.LoginName = "delete";
        account.Vault = context.CreateNew<HNMO.DataModel.Entities.ItemStorage>();
        var character = context.CreateNew<HNMO.DataModel.Entities.Character>();
        character.Name = "Deleted";
        character.CharacterClass = characterClass;
        character.Inventory = context.CreateNew<HNMO.DataModel.Entities.ItemStorage>();
        var item = this.AddItem(context, character.Inventory);
        var link = context.CreateNew<HNMO.DataModel.Entities.ItemOptionLink>();
        link.ItemOption = option;
        item.ItemOptions.Add(link);
        var entry = context.CreateNew<HNMO.DataModel.Entities.SkillEntry>();
        entry.Skill = skill;
        character.LearnedSkills.Add(entry);
        var stat = (StatAttribute)Activator.CreateInstance(typeof(StatAttribute), attribute, 5f)!;
        character.Attributes.Add(stat);
        account.Characters.Add(character);
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(await this.CountAsync<StatAttribute>(x => x.Id == stat.Id).ConfigureAwait(false), Is.EqualTo(1));

        Assert.That(await context.DeleteAsync(account).ConfigureAwait(false), Is.True);
        object[] owned = [account, account.Vault, character, character.Inventory, item, link, entry, stat];
        object[] shared = [characterClass, skill, attribute, option, this._definition];
        Assert.That(owned.Select(x => context.Context.Entry(x).State), Is.All.EqualTo(EntityState.Deleted));
        Assert.That(shared.Select(x => context.Context.Entry(x).State), Has.None.EqualTo(EntityState.Deleted));
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(await this.CountAsync<Item>(x => x.Id == item.GetId()).ConfigureAwait(false), Is.Zero);
        Assert.That(await this.CountAsync<CharacterClass>(x => x.Id == characterClass.GetId()).ConfigureAwait(false), Is.EqualTo(1));
    }

    /// <summary>A definition which several objects use stays also where an object owns it, and what is new only leaves the context.</summary>
    /// <param name="isStored">Whether it was stored before.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task SharedDefinitionsStayAsync([Values] bool isStored)
    {
        using var context = this.OpenAll();
        var skill = context.CreateNew<HNMO.DataModel.Configuration.Skill>();
        skill.MasterDefinition = context.CreateNew<HNMO.DataModel.Configuration.MasterSkillDefinition>();
        if (isStored)
        {
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        await context.DeleteAsync(skill).ConfigureAwait(false);
        Assert.That(context.Context.Entry(skill).State, Is.EqualTo(isStored ? EntityState.Deleted : EntityState.Detached));
        Assert.That(context.Context.Entry(skill.MasterDefinition).State, Is.EqualTo(isStored ? EntityState.Unchanged : EntityState.Added));
        await context.SaveChangesAsync().ConfigureAwait(false);
    }

    /// <summary>CTX-11: an item which comes back isn't deleted, whether it was stored before or not.</summary>
    /// <param name="isStored">Whether it was stored before.</param>
    /// <param name="withParent">Whether it's attached with its owner.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeletedItemComesBackAsync([Values] bool isStored, [Values] bool withParent)
    {
        using var context = this.OpenAccounts();
        var storage = context.CreateNew<HNMO.DataModel.Entities.ItemStorage>();
        await context.SaveChangesAsync().ConfigureAwait(false);
        var item = this.AddItem(context, storage);
        var link = context.CreateNew<HNMO.DataModel.Entities.ItemOptionLink>();
        item.ItemOptions.Add(link);
        if (isStored)
        {
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        await context.DeleteAsync(item).ConfigureAwait(false);
        Assert.That(context.Context.Entry(item).State, Is.EqualTo(isStored ? EntityState.Deleted : EntityState.Detached));
        if (withParent)
        {
            context.Attach(item);
        }
        else
        {
            context.AttachWithoutParent(item);
        }

        if (!storage.Items.Contains(item))
        {
            storage.Items.Add(item);
        }

        Assert.That(item.ItemOptions, Is.EqualTo(new[] { link }));
        Assert.That(new object[] { item, link }.Select(x => context.Context.Entry(x).State), Is.All.EqualTo(isStored ? EntityState.Modified : EntityState.Added));
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(await this.CountAsync<ItemOptionLink>(x => x.Id == link.GetId()).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(await this.CountAsync<Item>(x => x.Id == item.GetId() && x.ItemStorageId == storage.GetId()).ConfigureAwait(false), Is.EqualTo(1));
    }

    /// <summary>CTX-12: an item goes to another player without the things of its former owner, and with its changes.</summary>
    /// <param name="isStored">Whether it was stored before.</param>
    /// <param name="isMovedFirst">Whether it's in the other storage before the contexts know it.</param>
    /// <param name="knowsOwner">Whether the context knows the owner of an item. Those for accounts and trades don't.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task ItemChangesItsOwnerAsync([Values] bool isStored, [Values] bool isMovedFirst, [Values] bool knowsOwner)
    {
        using var first = knowsOwner ? this.OpenAll() : this.OpenAccounts();
        using var second = knowsOwner ? this.OpenAll() : this.OpenAccounts();
        var (from, to) = (first.CreateNew<HNMO.DataModel.Entities.ItemStorage>(), second.CreateNew<HNMO.DataModel.Entities.ItemStorage>());
        var sibling = this.AddItem(first, from);
        await first.SaveChangesAsync().ConfigureAwait(false);
        await second.SaveChangesAsync().ConfigureAwait(false);
        var item = this.AddItem(first, from);
        if (isStored)
        {
            await first.SaveChangesAsync().ConfigureAwait(false);
        }

        Assert.That(((Item)item).RawItemStorage, Is.SameAs(isStored && knowsOwner ? from : null));
        item.Level = 7;
        from.Items.Remove(item);
        if (isMovedFirst)
        {
            to.Items.Add(item);
        }

        Assert.That(first.Detach(item), Is.True);
        second.AttachWithoutParent(item);
        Assert.That(second.Context.Entry(item).State, Is.EqualTo(isStored ? EntityState.Modified : EntityState.Added));
        if (!isMovedFirst)
        {
            to.Items.Add(item);
        }

        await second.SaveChangesAsync().ConfigureAwait(false);
        await first.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(second.Context.ChangeTracker.Entries().Select(x => x.Entity), Is.EquivalentTo(new object[] { to, item }));
        Assert.That(first.Context.ChangeTracker.Entries().Select(x => x.Entity), Is.EquivalentTo(new object[] { from, sibling }));
        Assert.That(await this.CountAsync<Item>(x => x.Id == item.GetId() && x.ItemStorageId == to.GetId() && x.Level == 7).ConfigureAwait(false), Is.EqualTo(1));
        Assert.That(first.Detach(sibling), Is.False);
    }

    /// <summary>CTX-13.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task BlockedContextDoesNotSaveAsync()
    {
        using var context = this.OpenAccounts();
        var storage = context.CreateNew<HNMO.DataModel.Entities.ItemStorage>();
        Assert.That((context.SavesBlocked, context.SaveChanges()), Is.EqualTo((false, true)));
        storage.Money = 5;
        context.BlockSaves();
        Assert.That((context.SavesBlocked, context.SaveChanges(), await context.SaveChangesAsync().ConfigureAwait(false), context.HasChanges), Is.EqualTo((true, false, false, true)));
        Assert.That(await this.CountAsync<ItemStorage>(x => x.Id == storage.GetId() && x.Money == 0).ConfigureAwait(false), Is.EqualTo(1));
    }

    /// <summary>CTX-14: a save is tried three times, but only once during an edit.</summary>
    /// <param name="failures">The number of errors.</param>
    /// <param name="isEdit">Whether there is an edit.</param>
    /// <param name="expectedAttempts">The number of attempts.</param>
    /// <param name="isSaved">Whether it's saved at the end.</param>
    /// <returns>The task.</returns>
    [TestCase(0, false, 1, true)]
    [TestCase(2, false, 3, true)]
    [TestCase(3, false, 3, false)]
    [TestCase(1, true, 1, false)]
    public async Task SaveIsTriedAgainAsync(int failures, bool isEdit, int expectedAttempts, bool isSaved)
    {
        var interceptor = new FailingInterceptor(failures, () => new DbUpdateConcurrencyException("conflict"));
        using var context = this.OpenAccounts(interceptor);
        if (isEdit)
        {
            await context.BeginConfigurationEditAsync(CancellationToken.None).ConfigureAwait(false);
        }

        context.CreateNew<HNMO.DataModel.Entities.ItemStorage>();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        if (isSaved)
        {
            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }
        else
        {
            Assert.That(async () => await context.SaveChangesAsync().ConfigureAwait(false), Throws.InstanceOf<PersistenceConflictException>().With.InnerException.InstanceOf<DbUpdateConcurrencyException>());
        }

        Assert.That(interceptor.Attempts, Is.EqualTo(expectedAttempts));
        Assert.That(watch.ElapsedMilliseconds, Is.GreaterThanOrEqualTo(expectedAttempts == 3 ? 29 : 0));
    }

    /// <summary>What the database rejects is a conflict, also if a row has disappeared.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RejectedSaveIsAConflictAsync()
    {
        using var context = this.OpenAccounts();
        var id = Guid.NewGuid();
        context.CreateNewWithId(typeof(ItemStorage), id);
        await context.SaveChangesAsync().ConfigureAwait(false);
        using var other = this.OpenAccounts();
        other.CreateNewWithId(typeof(ItemStorage), id);
        Assert.That(async () => await other.SaveChangesAsync().ConfigureAwait(false), Throws.InstanceOf<PersistenceConflictException>().With.InnerException.InstanceOf<DbUpdateException>().And.Message.Contains($"ItemStorage {id}"));

        using var third = this.OpenAccounts();
        third.AttachWithoutParent(new Item { Id = id, DefinitionId = this._definition.Id });
        Assert.That(async () => await third.SaveChangesAsync().ConfigureAwait(false), Throws.InstanceOf<PersistenceConflictException>().With.InnerException.InstanceOf<DbUpdateConcurrencyException>());

        var interceptor = new FailingInterceptor(9, () => new Npgsql.PostgresException("text", "ERROR", "ERROR", "55P03"));
        using var locked = this.OpenAccounts(interceptor);
        locked.CreateNew<HNMO.DataModel.Entities.ItemStorage>();
        Assert.That(async () => await locked.SaveChangesAsync().ConfigureAwait(false), Throws.InstanceOf<Npgsql.PostgresException>());
        Assert.That(interceptor.Attempts, Is.EqualTo(1));
    }

    /// <summary>Two saves of the same context at the same time run one after the other.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SavesWaitForEachOtherAsync()
    {
        var interceptor = new FailingInterceptor(0, () => new InvalidOperationException()) { Delay = 30 };
        using var context = this.OpenAccounts(interceptor);
        context.CreateNew<HNMO.DataModel.Entities.ItemStorage>();
        var saves = Enumerable.Range(0, 4).Select(_ => Task.Run(() => context.SaveChangesAsync().AsTask())).ToList();
        Assert.That(await Task.WhenAll(saves).ConfigureAwait(false), Is.All.True);
        Assert.That((interceptor.Attempts, interceptor.MostAtOnce), Is.EqualTo((4, 1)));
    }

    /// <summary>Changes of the configuration are told after they were stored, those of an edit after its end.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChangesArePublishedAsync()
    {
        using var context = this.OpenAll();
        var skill = context.CreateNew<HNMO.DataModel.Configuration.Skill>();
        context.CreateNew<HNMO.DataModel.Entities.ItemStorage>();
        Assert.That(this._published, Is.Empty);
        await context.SaveChangesAsync().ConfigureAwait(false);
        skill.Number = 4;
        await context.SaveChangesAsync().ConfigureAwait(false);
        await context.SaveChangesAsync().ConfigureAwait(false);
        var id = skill.GetId();
        Assert.That(this._published, Is.EqualTo(new[] { $"added Skill {id} True", $"changed Skill {id} True" }));

        this._published.Clear();
        var pause = context.SuspendChangeNotifications();
        var other = context.SuspendChangeNotifications();
        skill.Number = 5;
        await context.SaveChangesAsync().ConfigureAwait(false);
        pause.Dispose();
        pause.Dispose();
        skill.Number = 7;
        await context.SaveChangesAsync().ConfigureAwait(false);
        other.Dispose();
        Assert.That(this._published, Is.Empty);

        // The save ends the edit, and the servers are told after that.
        await context.BeginConfigurationEditAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(async () => await context.BeginConfigurationEditAsync(CancellationToken.None).ConfigureAwait(false), Throws.InvalidOperationException);
        skill.Number = 6;
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(this._published, Is.EqualTo(new[] { $"changed Skill {id} True" }));
        Assert.That(await this.CountAsync<Skill>(x => x.Id == id && x.Number == 6).ConfigureAwait(false), Is.EqualTo(1));

        this._published.Clear();
        await context.BeginConfigurationEditAsync(CancellationToken.None).ConfigureAwait(false);
        await context.DeleteAsync(skill).ConfigureAwait(false);
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(this._published, Is.EqualTo(new[] { $"removed Skill {id}" }));
        Assert.That(await this.CountAsync<Skill>(x => x.Id == id).ConfigureAwait(false), Is.Zero);

        // A save with origins tells the servers, too.
        this._published.Clear();
        id = context.CreateNew<HNMO.DataModel.Configuration.Skill>().GetId();
        await context.SaveChangesWithItemOriginsAsync([new(Guid.NewGuid(), "drop", "x", null, null, null, null, DateTimeOffset.UtcNow, 1, 2, 3, "Sword")]).ConfigureAwait(false);
        Assert.That(this._published, Is.EqualTo(new[] { $"added Skill {id} True" }));
    }

    /// <summary>An edit which isn't saved leaves nothing, also if the context of the database isn't disposed with it.</summary>
    /// <param name="isOwner">Whether the wrapper owns the context of the database.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task EditIsTakenBackAsync([Values] bool isOwner)
    {
        await using var database = new EntityDataContext(this._database.Options);
        var id = Guid.NewGuid();
        using (var context = new EntityFrameworkContext(database, this._repositories, NullLogger<EntityFrameworkContext>.Instance, new Listener(this), isOwner))
        {
            await context.BeginConfigurationEditAsync(CancellationToken.None).ConfigureAwait(false);
            await database.Database.ExecuteSqlAsync($"INSERT INTO data.\"ItemStorage\" (\"Id\", \"Money\") VALUES ({id}, 1)").ConfigureAwait(false);
        }

        Assert.That(await this.CountAsync<ItemStorage>(x => x.Id == id).ConfigureAwait(false), Is.Zero);
        Assert.That(() => database.Database.CurrentTransaction, isOwner ? Throws.InstanceOf<ObjectDisposedException>() : Is.Null);
    }

    /// <summary>The listener gets the object which has the changed one in a list.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ListenerGetsTheOwnerAsync()
    {
        using var context = this.OpenAll();
        var skill = (Skill)context.CreateNew<HNMO.DataModel.Configuration.Skill>();
        var attribute = context.CreateNew<AttributeDefinition>();
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(this._owners, Is.EqualTo(new (object?, string?)[] { (null, null), (null, null) }));

        this._owners.Clear();
        var requirement = context.CreateNew<AttributeRequirement>();
        requirement.RawAttribute = attribute;
        skill.RawConsumeRequirements.Add(requirement);
        await context.SaveChangesAsync().ConfigureAwait(false);
        requirement.MinimumValue = 2;
        await context.SaveChangesAsync().ConfigureAwait(false);
        skill.RawConsumeRequirements.Remove(requirement);
        await context.DeleteAsync(requirement).ConfigureAwait(false);
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(this._owners, Is.EqualTo(new (object?, string?)[] { (skill, "RawConsumeRequirements"), (skill, null), (skill, "RawConsumeRequirements") }));
    }

    /// <summary>The context of the database is only disposed by its owner.</summary>
    /// <param name="isOwner">Whether the wrapper owns it.</param>
    [Test]
    public void OwnerDisposesTheContext([Values] bool isOwner)
    {
        using var database = new AccountContext(this._database.Options);
        new CachingEntityFrameworkContext(database, this._repositories, NullLogger<CachingEntityFrameworkContext>.Instance, isOwner: isOwner).Dispose();
        Assert.That(() => database.Set<Account>().Local.Count, isOwner ? Throws.InstanceOf<ObjectDisposedException>() : Throws.Nothing);
    }

    private HNMO.DataModel.Entities.Item AddItem(IContext context, HNMO.DataModel.Entities.ItemStorage storage)
    {
        var item = context.CreateNew<HNMO.DataModel.Entities.Item>();
        ((Item)item).DefinitionId = this._definition.Id;
        storage.Items.Add(item);
        return item;
    }

    private async Task<int> CountAsync<T>(System.Linq.Expressions.Expression<Func<T, bool>> condition)
        where T : class
    {
        await using var context = new EntityDataContext(this._database.Options);
        return await context.Set<T>().CountAsync(condition).ConfigureAwait(false);
    }

    private EntityFrameworkContext OpenAll() => new(new EntityDataContext(this._database.Options), this._repositories, NullLogger<EntityFrameworkContext>.Instance, new Listener(this));

    private EntityFrameworkContext OpenAccounts(params IInterceptor[] interceptors)
        => new(new AccountContext(new DbContextOptionsBuilder(this._database.Options).AddInterceptors(interceptors).Options), this._repositories, NullLogger<EntityFrameworkContext>.Instance);

    /// <summary>Lets some saves fail before they reach the database.</summary>
    private sealed class FailingInterceptor(int failures, Func<Exception> createError) : SaveChangesInterceptor
    {
        private int _running;

        public int Attempts { get; private set; }

        public int MostAtOnce { get; private set; }

        public int Delay { get; init; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            this.MostAtOnce = Math.Max(this.MostAtOnce, Interlocked.Increment(ref this._running));
            this.Attempts++;
            await Task.Delay(this.Delay, cancellationToken).ConfigureAwait(false);
            Interlocked.Decrement(ref this._running);
            return this.Attempts <= failures ? throw createError() : result;
        }
    }

    /// <summary>Writes down what it is told, and whether the database has it already.</summary>
    private sealed class Listener(SavingTests owner) : IConfigurationChangeListener
    {
        public ValueTask ConfigurationAddedAsync(Type type, Guid id, object configuration, object? parent, INavigationBase? parentCollectionNavigation) => this.AddAsync("added", type, id, parent, parentCollectionNavigation);

        public ValueTask ConfigurationChangedAsync(Type type, Guid id, object configuration, object? parent) => this.AddAsync("changed", type, id, parent, null);

        public ValueTask ConfigurationRemovedAsync(Type type, Guid id, object? parent, INavigationBase? parentCollectionNavigation)
        {
            owner._owners.Add((parent, parentCollectionNavigation?.Name));
            owner._published.Add($"removed {type.Name} {id}");
            return ValueTask.CompletedTask;
        }

        private async ValueTask AddAsync(string kind, Type type, Guid id, object? parent, INavigationBase? list)
        {
            owner._owners.Add((parent, list?.Name));
            owner._published.Add($"{kind} {type.Name} {id} {await owner.CountAsync<Skill>(x => x.Id == id).ConfigureAwait(false) == 1}");
        }
    }
}
