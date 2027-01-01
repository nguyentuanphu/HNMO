// <copyright file="RepositoryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Collections.Generic;
using System.Threading;
using HNMO.Interfaces;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests the repositories and the cache of the configuration (CTX-07 to CTX-09) with a real database.</summary>
[TestFixture]
public class RepositoryTests
{
    private TestDatabase? _database;
    private GameConfiguration _configuration = null!;
    private Account _account = null!;

    /// <summary>Creates a database with a configuration and an account.</summary>
    /// <returns>The task.</returns>
    [SetUp]
    public async Task CreateDatabaseAsync()
    {
        this._database = await TestDatabase.CreateAsync().ConfigureAwait(false);
        var configuration = SampleValues.CreateGraph(typeof(GameConfiguration), []);
        this._configuration = (GameConfiguration)configuration[0];
        var account = SampleValues.CreateGraph(typeof(Account), configuration);
        this._account = (Account)account[0];
        var serverConfiguration = new GameServerConfiguration { Id = Guid.NewGuid(), MaximumPlayers = 30 };
        serverConfiguration.Maps.Add(this._configuration.Maps.First());
        var server = new GameServerDefinition { Id = Guid.NewGuid(), Description = "Server", RawGameConfiguration = this._configuration, RawServerConfiguration = serverConfiguration, ExperienceRate = 2 };
        await this._database.StoreAsync([.. configuration, .. account, serverConfiguration, server]).ConfigureAwait(false);
    }

    /// <summary>Deletes the database.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task DeleteDatabaseAsync()
    {
        if (this._database is { } database)
        {
            await database.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>What a context has loaded is there once, isn't changed, and is stored when it changes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task LoadedObjectsAreTrackedAsync()
    {
        var provider = new NonCachingRepositoryProvider(this.CreateContext);
        using (var context = this.CreatePlainContext(provider))
        {
            var monsters = (await context.GetAsync<HNMO.DataModel.Configuration.MonsterDefinition>().ConfigureAwait(false)).ToList();
            Assert.That(context.HasChanges, Is.False);
            var monster = (MonsterDefinition)monsters.Single(x => x.GetId() == this._configuration.RawMonsters.First().Id);
            Assert.That(await context.GetByIdAsync<MonsterDefinition>(monster.Id).ConfigureAwait(false), Is.SameAs(monster));
            Assert.That(await context.GetByIdAsync<MonsterDefinition>(Guid.NewGuid()).ConfigureAwait(false), Is.Null);

            // The skill is only mentioned. It has its values, and is completed when it's asked for.
            var mentioned = monster.RawAttackSkill;
            Assert.That(mentioned.Name.ToString(), Is.EqualTo(this._configuration.RawSkills.First().Name.ToString()));
            Assert.That(mentioned.RawRequirements, Is.Empty);
            var skill = await context.GetByIdAsync<Skill>(mentioned.Id).ConfigureAwait(false);
            Assert.That(skill, Is.SameAs(mentioned));
            Assert.That(skill!.RawRequirements.Select(x => x.Id), Is.EqualTo(this._configuration.RawSkills.First().RawRequirements.Select(x => x.Id)).And.Not.Empty);
            Assert.That(skill.QualifiedCharacters, Has.Count.EqualTo(1));
            Assert.That(context.HasChanges, Is.False);

            // A change stays, also when all objects are loaded again.
            monster.Number = 1234;
            skill.RawRequirements.First().MinimumValue = 77;
            Assert.That((await context.GetAsync<Skill>().ConfigureAwait(false)).Contains(skill));
            Assert.That((await context.GetAsync<MonsterDefinition>().ConfigureAwait(false)).ToList(), Is.EqualTo(monsters));
            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        }

        using (var context = this.CreatePlainContext(provider))
        {
            var monster = await context.GetByIdAsync<MonsterDefinition>(this._configuration.RawMonsters.First().Id).ConfigureAwait(false);
            Assert.That(monster!.Number, Is.EqualTo(1234));
            Assert.That((await context.GetByIdAsync<Skill>(monster.RawAttackSkill.Id).ConfigureAwait(false))!.RawRequirements.First().MinimumValue, Is.EqualTo(77));
        }
    }

    /// <summary>Objects with changes which come again as a part of another one keep them.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PartsKeepTheirChangesAsync()
    {
        using var context = this.CreatePlainContext(new NonCachingRepositoryProvider(this.CreateContext));
        var storageId = this._account.RawVault.Id;
        var storage = await context.GetByIdAsync<ItemStorage>(storageId).ConfigureAwait(false);
        storage!.Money = 4321;
        var account = await context.GetByIdAsync<Account>(this._account.Id).ConfigureAwait(false);
        Assert.That(account!.RawVault, Is.SameAs(storage));
        Assert.That(storage.Money, Is.EqualTo(4321));
        Assert.That(context.Context.Entry(storage).State, Is.EqualTo(EntityState.Modified));
        Assert.That(context.Context.ChangeTracker.Entries().Count(x => x.State is not EntityState.Unchanged), Is.EqualTo(1));
    }

    /// <summary>What was moved, removed or added but not saved stays so, also when the former owner is loaded again as a part of another object.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PartsKeepTheirOwnersAsync()
    {
        using var context = this.CreatePlainContext(new NonCachingRepositoryProvider(this.CreateContext));
        var skill = (await context.GetByIdAsync<Skill>(this._configuration.RawSkills.First().Id).ConfigureAwait(false))!;
        var moved = skill.RawRequirements.Single();
        var removed = skill.RawConsumeRequirements.Single();
        var other = context.CreateNew<Skill>();
        skill.RawRequirements.Remove(moved);
        other.RawRequirements.Add(moved);
        skill.RawConsumeRequirements.Remove(removed);
        await context.DeleteAsync(removed).ConfigureAwait(false);
        skill.QualifiedCharacters.Clear();
        var configuration = (GameConfiguration)(await context.GetAsync<HNMO.DataModel.Configuration.GameConfiguration>().ConfigureAwait(false)).Single();
        Assert.That(configuration.RawSkills.First(x => x.Id == skill.Id), Is.SameAs(skill));
        Assert.That((skill.RawRequirements.Count, skill.RawConsumeRequirements.Count, skill.QualifiedCharacters.Count, other.RawRequirements.Single()), Is.EqualTo((0, 0, 0, moved)));
        await context.SaveChangesAsync().ConfigureAwait(false);

        using var check = this.CreatePlainContext(new NonCachingRepositoryProvider(this.CreateContext));
        var stored = (await check.GetAsync<Skill>().ConfigureAwait(false)).ToDictionary(x => x.Id);
        Assert.That((stored[skill.Id].RawRequirements.Count, stored[skill.Id].RawConsumeRequirements.Count, stored[skill.Id].QualifiedCharacters.Count), Is.EqualTo((0, 0, 0)));
        Assert.That(stored[other.Id].RawRequirements.Single().Id, Is.EqualTo(moved.Id));
    }

    /// <summary>Without a context the objects are loaded, but nothing can be deleted. With one, they are.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task RepositoriesDeleteWithTheirContextAsync()
    {
        var provider = new NonCachingRepositoryProvider(this.CreateContext);
        var repository = provider.GetRepository<HNMO.DataModel.Entities.Account>()!;
        var account = await repository.GetByIdAsync(this._account.Id).ConfigureAwait(false);
        Assert.That(account!.LoginName, Is.EqualTo(this._account.LoginName));
        Assert.That((await repository.GetAllAsync().ConfigureAwait(false)).Single(), Is.Not.SameAs(account));
        Assert.That(async () => await repository.DeleteAsync(this._account.Id).ConfigureAwait(false), Throws.InvalidOperationException);

        using var context = this.CreatePlainContext(provider);
        using (provider.ContextStack.UseContext(context))
        {
            Assert.That(await repository.DeleteAsync(Guid.NewGuid()).ConfigureAwait(false), Is.False);
            Assert.That(await repository.DeleteAsync(this._account.RawCharacters.First().Id).ConfigureAwait(false), Is.False);
            Assert.That(await provider.GetRepository<Character>()!.DeleteAsync(this._account.RawCharacters.First().Id).ConfigureAwait(false), Is.True);
        }

        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That((await repository.GetByIdAsync(this._account.Id).ConfigureAwait(false))!.Characters, Is.Empty);
    }

    /// <summary>A server comes with its whole configuration.</summary>
    /// <param name="isCaching">If set to <c>true</c>, the configuration comes from the memory.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ServersHaveTheirConfigurationAsync(bool isCaching)
    {
        var provider = isCaching ? this.CreateCachingProvider() : new NonCachingRepositoryProvider(this.CreateContext);
        var server = (GameServerDefinition)(await provider.GetRepository(typeof(GameServerDefinition))!.GetAllAsync().ConfigureAwait(false)).Cast<object>().Single();
        Assert.That((server.Description, server.ExperienceRate, server.GameConfiguration!.Maps.Count), Is.EqualTo(("Server", 2, 1)));
        Assert.That(server.ServerConfiguration!.MaximumPlayers, Is.EqualTo(30));
        Assert.That(server.ServerConfiguration.Maps.Single(), Is.SameAs(server.GameConfiguration.Maps.Single()));
        Assert.That(ReferenceEquals(server.GameConfiguration, (provider as CacheAwareRepositoryProvider)?.LoadedGameConfiguration), Is.EqualTo(isCaching));
    }

    /// <summary>CTX-07: eight callers cause one load. If it fails, all of them get the error, and the next ones try it again.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CacheIsLoadedOnceAsync()
    {
        var calls = 0;
        var fails = true;
        var start = new TaskCompletionSource();
        var skill = new Skill { Id = Guid.NewGuid() };
        var repository = new CachedRepository<Skill>(new ContextStack(), async _ =>
        {
            Interlocked.Increment(ref calls);
            await start.Task.ConfigureAwait(false);
            return fails ? throw new TimeoutException() : [skill];
        });

        var first = Enumerable.Range(0, 8).Select(_ => repository.GetAllAsync().AsTask()).ToList();
        start.SetResult();
        foreach (var task in first)
        {
            Assert.That(async () => await task.ConfigureAwait(false), Throws.InstanceOf<TimeoutException>());
        }

        Assert.That(calls, Is.EqualTo(1));
        (fails, start) = (false, new());
        var second = Enumerable.Range(0, 8).Select(_ => repository.GetByIdAsync(skill.Id).AsTask()).ToList();
        start.SetResult();
        Assert.That(await Task.WhenAll(second).ConfigureAwait(false), Is.All.SameAs(skill));
        Assert.That((calls, (await repository.GetAllAsync().ConfigureAwait(false)).Single()), Is.EqualTo((2, skill)));
        repository.Reset();
        Assert.That(await repository.GetByIdAsync(Guid.NewGuid()).ConfigureAwait(false), Is.Null);
        Assert.That(calls, Is.EqualTo(3));
    }

    /// <summary>A change during the load isn't lost, and someone who doesn't want to wait any longer doesn't stop the others.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChangeDuringTheLoadCountsAsync()
    {
        var (before, after) = (new Skill { Id = Guid.NewGuid() }, new Skill());
        after.Id = before.Id;
        var current = before;
        var start = new TaskCompletionSource();
        var repository = new CachedRepository<Skill>(new ContextStack(), async _ =>
        {
            var result = current;
            await start.Task.ConfigureAwait(false);
            return [result];
        });
        using var cancellation = new CancellationTokenSource();
        var impatient = repository.GetAllAsync(cancellation.Token).AsTask();
        var patient = repository.GetAllAsync().AsTask();
        Assert.That(SpinWait.SpinUntil(() => patient.Status is TaskStatus.WaitingForActivation, 5000));
        Assert.That(SpinWait.SpinUntil(() => impatient.Status is TaskStatus.WaitingForActivation, 5000));
        await cancellation.CancelAsync().ConfigureAwait(false);
        Assert.That(async () => await impatient.ConfigureAwait(false), Throws.InstanceOf<OperationCanceledException>());
        current = after;
        repository.Refresh(after.Id, after);
        start.SetResult();
        Assert.That((await patient.ConfigureAwait(false)).Single(), Is.SameAs(before));
        Assert.That((await repository.GetAllAsync().ConfigureAwait(false)).Single(), Is.SameAs(after));
    }

    /// <summary>CTX-08: a caching context gets the objects from the memory, and another one from the database.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MemoryIsUsedByCachingContextsAsync()
    {
        var provider = this.CreateCachingProvider();
        Assert.That(provider.LoadedGameConfiguration, Is.Null);
        using var caching = new CachingEntityFrameworkContext(new AccountContext(this._database!.Options), provider, NullLogger<CachingEntityFrameworkContext>.Instance);
        using var plain = this.CreatePlainContext(provider);
        var skill = await caching.GetByIdAsync<Skill>(this._configuration.RawSkills.First().Id).ConfigureAwait(false);
        var loaded = provider.LoadedGameConfiguration!;
        Assert.That(skill, Is.SameAs(loaded.RawSkills.First()));
        Assert.That((await caching.GetAsync<HNMO.DataModel.Configuration.GameConfiguration>().ConfigureAwait(false)).Single(), Is.SameAs(loaded));
        Assert.That(caching.Context.ChangeTracker.Entries(), Is.Empty);
        var other = await plain.GetByIdAsync<Skill>(skill!.Id).ConfigureAwait(false);
        Assert.That(other, Is.Not.Null.And.Not.SameAs(skill));
        var configuration = (GameConfiguration)(await plain.GetAsync<HNMO.DataModel.Configuration.GameConfiguration>().ConfigureAwait(false)).Single();
        Assert.That(configuration, Is.Not.SameAs(loaded));
        Assert.That(configuration.RawSkills.First(), Is.SameAs(other));
        Assert.That(plain.HasChanges, Is.False);

        // An account refers to the definitions of the memory, but its context doesn't have them.
        var account = await caching.GetByIdAsync<Account>(this._account.Id).ConfigureAwait(false);
        Assert.That(account!.Characters.Single().CharacterClass, Is.SameAs(loaded.CharacterClasses.Single()));
        Assert.That(account.UnlockedCharacterClasses.Single(), Is.SameAs(loaded.CharacterClasses.Single()));
        Assert.That(caching.HasChanges, Is.False);
        Assert.That(caching.Context.ChangeTracker.Entries().Count(), Is.GreaterThan(10));

        provider.ResetCache();
        Assert.That(provider.LoadedGameConfiguration, Is.Null);
        Assert.That(await caching.GetByIdAsync<Skill>(skill.Id).ConfigureAwait(false), Is.Not.Null.And.Not.SameAs(skill));
        Assert.That(provider.LoadedGameConfiguration, Is.Not.Null.And.Not.SameAs(loaded));
    }

    /// <summary>The context for one type tracks its objects of the memory, and loads the others with the ones of the database.</summary>
    /// <param name="isCaching">If set to <c>true</c>, the objects come from the memory.</param>
    /// <param name="usesAll">If set to <c>true</c>, all objects are loaded, else only the one which changes.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task TypedContextStoresAsync([Values] bool isCaching, [Values] bool usesAll)
    {
        var provider = this.CreateCachingProvider();
        var database = TypedContext.Create(typeof(MonsterDefinition), this._database!.Options);
        using EntityFrameworkContextBase context = isCaching
            ? new CachingEntityFrameworkContext(database, provider, NullLogger<CachingEntityFrameworkContext>.Instance)
            : new EntityFrameworkContext(database, provider, NullLogger<EntityFrameworkContext>.Instance);
        var id = this._configuration.RawMonsters.First().Id;
        var monster = usesAll
            ? (MonsterDefinition)(await context.GetAsync<HNMO.DataModel.Configuration.MonsterDefinition>().ConfigureAwait(false)).First(x => x.GetId() == id)
            : await context.GetByIdAsync<MonsterDefinition>(id).ConfigureAwait(false);
        Assert.That(context.HasChanges, Is.False);
        Assert.That(ReferenceEquals(monster, provider.LoadedGameConfiguration!.RawMonsters.First(x => x.Id == id)), Is.EqualTo(isCaching));
        Assert.That(monster!.RawAttackSkill.Name.ToString(), Is.Not.Empty);
        monster.Number = 999;
        monster.RawAttackSkill.Number = 998;
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        await using var check = this.CreateContext();
        Assert.That((await check.Set<MonsterDefinition>().SingleAsync(x => x.Id == id).ConfigureAwait(false)).Number, Is.EqualTo(999));
        Assert.That((await check.Set<Skill>().SingleAsync(x => x.Id == monster.RawAttackSkill.Id).ConfigureAwait(false)).Number, Is.Not.EqualTo(998));
    }

    /// <summary>CTX-08 and CTX-09: a stored change comes into the memory first, and then to the servers.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChangesComeIntoTheMemoryAsync()
    {
        var provider = this.CreateCachingProvider();
        var publisher = new TestPublisher(() => provider.LoadedGameConfiguration!.RawSkills.Select(x => (int)x.Number).ToList());
        provider.EnsureCachesForCurrentGameConfiguration();
        var loaded = provider.LoadedGameConfiguration!;
        using var repository = new CachingEntityFrameworkContext(new AccountContext(this._database!.Options), provider, NullLogger<CachingEntityFrameworkContext>.Instance);
        var former = (await repository.GetAsync<Skill>().ConfigureAwait(false)).Single(x => x.Id == this._configuration.RawSkills.First().Id);
        Assert.That(loaded.RawMonsters.First().RawAttackSkill, Is.SameAs(former));
        var formerRequirement = former.RawRequirements.Single();
        var numbers = loaded.RawSkills.Select(x => (int)x.Number).ToList();

        using var context = new EntityFrameworkContext(this.CreateContext(), provider, NullLogger<EntityFrameworkContext>.Instance, new ConfigurationChangeListener(provider, publisher));
        var skill = (await context.GetByIdAsync<Skill>(former.Id).ConfigureAwait(false))!;
        skill.Number = 555;
        Assert.That(publisher.Log, Is.Empty);
        await context.SaveChangesAsync().ConfigureAwait(false);
        var current = (await repository.GetByIdAsync<Skill>(skill.Id).ConfigureAwait(false))!;
        Assert.That(current, Is.SameAs(former).And.Not.SameAs(skill));
        Assert.That(current.Number, Is.EqualTo(555));
        Assert.That(current.RawRequirements.Single(), Is.SameAs(formerRequirement));
        Assert.That(loaded.RawSkills.First(), Is.SameAs(current));
        Assert.That(current.QualifiedCharacters.Single(), Is.SameAs(loaded.CharacterClasses.Single()));
        Assert.That(current.RawRequirements.Single().RawAttribute, Is.SameAs(loaded.RawAttributes.Single(x => x.Id == current.RawRequirements.Single().RawAttribute.Id)));
        Assert.That(current.RawRequirements.Single(), Is.Not.SameAs(skill.RawRequirements.Single()));

        var added = context.CreateNew<Skill>();
        added.Number = 556;
        (await context.GetByIdAsync<GameConfiguration>(loaded.Id).ConfigureAwait(false))!.RawSkills.Add(added);
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That((await repository.GetByIdAsync<Skill>(added.Id).ConfigureAwait(false))!.Number, Is.EqualTo(556));
        await context.DeleteAsync(added).ConfigureAwait(false);
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(await repository.GetByIdAsync<Skill>(added.Id).ConfigureAwait(false), Is.Null);
        Assert.That(publisher.Log.Where(x => x.Type == typeof(Skill)).Select(x => (x.Kind, x.Id)), Is.EqualTo(new[] { ("changed", skill.Id), ("added", added.Id), ("removed", added.Id) }));
        Assert.That(publisher.Log.Where(x => x.Type == typeof(Skill)).Select(x => x.Memory), Is.EqualTo(new List<int>[] { [555, .. numbers[1..]], [555, .. numbers[1..], 556], [555, .. numbers[1..]] }));
    }

    /// <summary>What is added to or removed from a list of another object alone is also in the memory at once.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task PartsComeIntoTheMemoryAsync()
    {
        var provider = this.CreateCachingProvider();
        provider.EnsureCachesForCurrentGameConfiguration();
        var cached = provider.LoadedGameConfiguration!.RawMonsters.First();
        var former = cached.RawAttributes.ToList();
        var publisher = new TestPublisher(() => cached.RawAttributes.Select(x => (int)x.Value).ToList());
        using var context = new EntityFrameworkContext(this.CreateContext(), provider, NullLogger<EntityFrameworkContext>.Instance, new ConfigurationChangeListener(provider, publisher));
        var monster = (await context.GetByIdAsync<MonsterDefinition>(cached.Id).ConfigureAwait(false))!;

        var added = context.CreateNew<MonsterAttribute>();
        added.Value = 77;
        added.RawAttributeDefinition = monster.RawAttributes.First().RawAttributeDefinition;
        monster.RawAttributes.Add(added);
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(cached.RawAttributes.Take(former.Count), Is.EqualTo(former));
        var copy = cached.RawAttributes.Last();
        Assert.That((cached.RawAttributes.Count, copy.Id, copy.Value), Is.EqualTo((former.Count + 1, added.Id, 77f)));
        Assert.That(copy, Is.Not.SameAs(added));
        Assert.That(copy.RawAttributeDefinition, Is.SameAs(former[0].RawAttributeDefinition));

        added.Value = 78;
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That((copy.Value, cached.RawAttributes.Last()), Is.EqualTo((78f, copy)));

        // A change of the owner alone neither loses nor doubles its parts.
        monster.Number = 779;
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That((cached.Number, cached.RawAttributes.Last()), Is.EqualTo(((short)779, copy)));
        Assert.That(cached.RawAttributes, Is.EqualTo(former.Append(copy)));

        await context.DeleteAsync(added).ConfigureAwait(false);
        await context.SaveChangesAsync().ConfigureAwait(false);
        Assert.That(cached.RawAttributes, Is.EqualTo(former));
        Assert.That(publisher.Log.Where(x => x.Type == typeof(MonsterAttribute)).Select(x => (x.Kind, x.Memory.Contains(77), x.Memory.Contains(78))), Is.EqualTo(new[] { ("added", true, false), ("changed", false, true), ("removed", false, false) }));

        // An object whose owner isn't known has no list.
        var unknown = new MonsterAttribute { Id = Guid.NewGuid() };
        await new ConfigurationChangeListener(provider, publisher).ConfigurationAddedAsync(typeof(MonsterAttribute), unknown.Id, unknown, null, null).ConfigureAwait(false);
        Assert.That(cached.RawAttributes, Is.EqualTo(former));
    }

    /// <summary>The objects of the memory need a context which uses it, and a configuration.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MemoryNeedsContextAsync()
    {
        var repository = this.CreateCachingProvider().GetRepository<Skill>()!;
        Assert.That(async () => await repository.GetAllAsync().ConfigureAwait(false), Throws.InvalidOperationException);
        Assert.That(async () => await repository.GetByIdAsync(this._configuration.RawSkills.First().Id).ConfigureAwait(false), Throws.InvalidOperationException);

        await using var empty = await TestDatabase.CreateAsync().ConfigureAwait(false);
        var provider = new CacheAwareRepositoryProvider(() => new EntityDataContext(empty.Options), () => new ConfigurationContext(empty.Options));
        using var context = new CachingEntityFrameworkContext(new AccountContext(empty.Options), provider, NullLogger<CachingEntityFrameworkContext>.Instance);
        Assert.That(await context.GetAsync<HNMO.DataModel.Configuration.GameConfiguration>().ConfigureAwait(false), Is.Empty);
        Assert.That(async () => await context.GetAsync<Skill>().ConfigureAwait(false), Throws.InvalidOperationException);
        Assert.That(async () => await context.GetByIdAsync<Skill>(Guid.NewGuid()).ConfigureAwait(false), Throws.InvalidOperationException);
    }

    /// <summary>Everything refers to the configuration, so that it stays the same object. An object can also get new values where it is.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ObjectsOfTheMemoryGetNewValuesAsync()
    {
        var provider = this.CreateCachingProvider();
        using var context = this.CreatePlainContext(provider);
        var changed = (GameConfiguration)(await context.GetAsync<HNMO.DataModel.Configuration.GameConfiguration>().ConfigureAwait(false)).Single();
        changed.MaximumLevel = 401;
        provider.RefreshCacheEntryForType(typeof(GameConfiguration), changed.Id, changed);
        Assert.That(provider.LoadedGameConfiguration, Is.Null);
        provider.EnsureCachesForCurrentGameConfiguration();
        var loaded = provider.LoadedGameConfiguration!;
        provider.RefreshCacheEntryForType(typeof(GameConfiguration), Guid.NewGuid(), changed);
        Assert.That(loaded.MaximumLevel, Is.Not.EqualTo(401));
        provider.RefreshCacheEntryForType(typeof(HNMO.DataModel.Configuration.GameConfiguration), changed.Id, changed);
        Assert.That((provider.LoadedGameConfiguration, loaded.MaximumLevel, loaded.RawSkills.Count), Is.EqualTo((loaded, 401, changed.RawSkills.Count)));
        Assert.That(loaded.RawSkills.First(), Is.Not.SameAs(changed.RawSkills.First()));

        var monster = changed.RawMonsters.First();
        var cached = loaded.RawMonsters.First(x => x.Id == monster.Id);
        monster.Number = 402;
        await provider.UpdateCachedInstanceAsync(monster).ConfigureAwait(false);
        await provider.UpdateCachedInstanceAsync(new Skill { Id = Guid.NewGuid() }).ConfigureAwait(false);
        Assert.That((cached.Number, cached.RawAttributes.Count, loaded.RawMonsters.Contains(cached)), Is.EqualTo((402, monster.RawAttributes.Count, true)));
        Assert.That(cached.RawAttackSkill, Is.SameAs(loaded.RawSkills.First(x => x.Id == cached.RawAttackSkill.Id)));

        // The lists of an object follow, too. One which has the same objects already isn't touched.
        var part = new MonsterAttribute { Id = Guid.NewGuid(), Value = 5 };
        monster.RawAttributes.Add(part);
        await provider.UpdateCachedInstanceAsync(monster).ConfigureAwait(false);
        Assert.That(cached.RawAttributes.Select(x => (x.Id, x.Value)), Is.EqualTo(monster.RawAttributes.Select(x => (x.Id, x.Value))));
        using (var reader = cached.RawAttributes.GetEnumerator())
        {
            Assert.That(reader.MoveNext(), Is.True);
            await provider.UpdateCachedInstanceAsync(monster).ConfigureAwait(false);
            Assert.That(() => reader.MoveNext(), Is.True);
        }

        monster.RawAttributes.Remove(part);
        await provider.UpdateCachedInstanceAsync(monster).ConfigureAwait(false);
        Assert.That(cached.RawAttributes.Select(x => x.Id), Is.EqualTo(monster.RawAttributes.Select(x => x.Id)));

        // An object which is changed in the memory itself stays there.
        cached.Number = 403;
        provider.RefreshCacheEntryForType(typeof(MonsterDefinition), cached.Id, cached);
        await provider.UpdateCachedInstanceAsync(cached).ConfigureAwait(false);
        Assert.That(loaded.RawMonsters.First(x => x.Id == cached.Id), Is.SameAs(cached));
        Assert.That(cached.RawAttributes, Has.Count.EqualTo(monster.RawAttributes.Count));
    }

    /// <summary>CTX-09 and BUG-EF-05: without a configuration an added object is ignored, but a removed one is an error.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ListenerWithoutConfigurationAsync()
    {
        await using var empty = await TestDatabase.CreateAsync().ConfigureAwait(false);
        var provider = new CacheAwareRepositoryProvider(() => new EntityDataContext(empty.Options), () => new ConfigurationContext(empty.Options));
        var publisher = new TestPublisher(() => []);
        var listener = new ConfigurationChangeListener(provider, publisher);
        var skill = new Skill { Id = Guid.NewGuid() };
        await listener.ConfigurationAddedAsync(typeof(Skill), skill.Id, skill, null, null).ConfigureAwait(false);
        Assert.That(async () => await listener.ConfigurationRemovedAsync(typeof(Skill), skill.Id, null, null).ConfigureAwait(false), Throws.InvalidOperationException);
        Assert.That(publisher.Log, Is.Empty);
        await listener.ConfigurationChangedAsync(typeof(Skill), skill.Id, skill, null).ConfigureAwait(false);
        Assert.That(publisher.Log.Single().Kind, Is.EqualTo("changed"));
    }

    /// <summary>A change which comes before anybody has read the memory reads it first.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ChangeReadsTheMemoryAsync()
    {
        var added = new Skill { Id = Guid.NewGuid(), Number = 987 };
        var provider = this.CreateCachingProvider();
        var publisher = new TestPublisher(() => []);
        await new ConfigurationChangeListener(provider, publisher).ConfigurationAddedAsync(typeof(Skill), added.Id, added, null, null).ConfigureAwait(false);
        Assert.That(provider.LoadedGameConfiguration, Is.Not.Null);
        Assert.That(publisher.Log.Select(x => (x.Kind, x.Id)), Is.EqualTo(new[] { ("added", added.Id) }));

        var removed = this._configuration.RawSkills.First();
        provider = this.CreateCachingProvider();
        await new ConfigurationChangeListener(provider, publisher).ConfigurationRemovedAsync(typeof(Skill), removed.Id, null, null).ConfigureAwait(false);
        Assert.That(provider.LoadedGameConfiguration, Is.Not.Null);
        Assert.That(publisher.Log.Select(x => (x.Kind, x.Id)), Is.EqualTo(new[] { ("added", added.Id), ("removed", removed.Id) }));

        provider = this.CreateCachingProvider();
        await provider.UpdateCachedInstanceAsync(new Skill { Id = removed.Id, Number = 988 }).ConfigureAwait(false);
        Assert.That(provider.LoadedGameConfiguration!.RawSkills.Single(x => x.Id == removed.Id).Number, Is.EqualTo(988));
    }

    private EntityDataContext CreateContext() => new(this._database!.Options);

    private EntityFrameworkContext CreatePlainContext(IContextAwareRepositoryProvider provider) => new(this.CreateContext(), provider, NullLogger<EntityFrameworkContext>.Instance);

    private CacheAwareRepositoryProvider CreateCachingProvider() => new(this.CreateContext, () => new ConfigurationContext(this._database!.Options));

    private sealed class TestPublisher(Func<List<int>> getMemory) : IConfigurationChangePublisher
    {
        public List<(string Kind, Type Type, Guid Id, List<int> Memory)> Log { get; } = [];

        public Task ConfigurationChangedAsync(Type type, Guid id, object configuration) => this.Add("changed", type, id);

        public Task ConfigurationAddedAsync(Type type, Guid id, object configuration) => this.Add("added", type, id);

        public Task ConfigurationRemovedAsync(Type type, Guid id) => this.Add("removed", type, id);

        private Task Add(string kind, Type type, Guid id)
        {
            this.Log.Add((kind, type, id, getMemory()));
            return Task.CompletedTask;
        }
    }
}
