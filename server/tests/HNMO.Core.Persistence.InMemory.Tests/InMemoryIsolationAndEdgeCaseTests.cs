// <copyright file="InMemoryIsolationAndEdgeCaseTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.InMemory.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using Guild = HNMO.DataModel.Entities.Guild;

/// <summary>Offline contract tests for provider isolation, lifecycle, save semantics, and cross-realm separation in <c>Persistence.InMemory</c>.</summary>
[TestFixture]
internal sealed class InMemoryIsolationAndEdgeCaseTests
{
    /// <summary>Separate providers never leak accounts, characters, friends, guilds, or configuration across realms.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SeparateProvidersAreCompletelyIsolatedAsync()
    {
        var realmA = new InMemoryPersistenceContextProvider();
        var realmB = new InMemoryPersistenceContextProvider();

        using var cfgA = realmA.CreateNewConfigurationContext();
        using var cfgB = realmB.CreateNewConfigurationContext();
        var gameA = cfgA.CreateNew<GameConfiguration>();
        var gameB = cfgB.CreateNew<GameConfiguration>();

        using var playerA = realmA.CreateNewPlayerContext(gameA);
        using var playerB = realmB.CreateNewPlayerContext(gameB);
        var accA = playerA.CreateNew<Account>();
        accA.LoginName = "shared";
        var charA = playerA.CreateNew<Character>();
        charA.Name = "Hero";
        accA.Characters.Add(charA);

        using var guildA = realmA.CreateNewGuildContext();
        using var guildB = realmB.CreateNewGuildContext();
        var gA = guildA.CreateNew<Guild>();
        gA.Name = "Wolves";

        using var friendA = realmA.CreateNewFriendServerContext();
        using var friendB = realmB.CreateNewFriendServerContext();
        var otherA = friendA.CreateNew<Character>();
        otherA.Name = "Ally";
        await friendA.CreateNewFriendAsync("Hero", "Ally").ConfigureAwait(false);

        Assert.Multiple(async () =>
        {
            Assert.That(await cfgA.GetDefaultGameConfigurationIdAsync().ConfigureAwait(false), Is.EqualTo(gameA.GetId()));
            Assert.That(await cfgB.GetDefaultGameConfigurationIdAsync().ConfigureAwait(false), Is.EqualTo(gameB.GetId()));
            Assert.That(await playerA.AccountLoginNameExistsAsync("shared").ConfigureAwait(false), Is.True);
            Assert.That(await playerB.AccountLoginNameExistsAsync("shared").ConfigureAwait(false), Is.False);
            Assert.That(await guildA.GuildWithNameExistsAsync("Wolves").ConfigureAwait(false), Is.True);
            Assert.That(await guildB.GuildWithNameExistsAsync("Wolves").ConfigureAwait(false), Is.False);
            Assert.That(await friendA.CharacterExistsAsync("Hero").ConfigureAwait(false), Is.True);
            Assert.That(await friendB.CharacterExistsAsync("Hero").ConfigureAwait(false), Is.False);
            Assert.That(await friendB.GetFriendNamesAsync(charA.Id).ConfigureAwait(false), Is.Empty);
        });
    }

    /// <summary><see cref="InMemoryContext.SuspendChangeNotifications"/> is safe and <see cref="InMemoryContext.Detach"/> ignores non-identifiable or unknown instances.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SuspendAndDetachEdgeCasesAreSafeAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();

        using (var scope = context.SuspendChangeNotifications())
        {
            scope.Dispose();
            scope.Dispose();
        }

        Assert.Multiple(() =>
        {
            Assert.That(context.Detach(new object()), Is.False);
            Assert.That(context.Detach(new BasicModel.Account { Id = Guid.NewGuid() }), Is.False);
            Assert.That(context.HasChanges, Is.False);
        });

        var item = context.CreateNew<Item>();
        var id = item.GetId();
        Assert.That(id, Is.Not.EqualTo(Guid.Empty));
        Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
        Assert.That(context.Detach(item), Is.False);
        Assert.That(await context.GetByIdAsync<Item>(id).ConfigureAwait(false), Is.Null);
    }

    /// <summary><see cref="MemoryRepository{TValue}.DeleteAsync(System.Guid)"/> does not touch the empty-key entry when deleting a missing ID.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DeleteByMissingIdPreservesEmptyKeyEntryAsync()
    {
        var repository = new MemoryRepository<BasicModel.Account>();
        var emptyKeyObj = new BasicModel.Account();
        repository.Add(Guid.Empty, emptyKeyObj);

        Assert.Multiple(async () =>
        {
            Assert.That(await repository.DeleteAsync(Guid.NewGuid()).ConfigureAwait(false), Is.False);
            Assert.That(await repository.GetByIdAsync(Guid.Empty).ConfigureAwait(false), Is.SameAs(emptyKeyObj));
            Assert.That(await repository.DeleteAsync(Guid.Empty).ConfigureAwait(false), Is.True);
            Assert.That(await repository.GetAllAsync().ConfigureAwait(false), Is.Empty);
        });
    }

    /// <summary>Re-creating the database replaces the backing repositories for new contexts while leaving existing contexts on their prior snapshot.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ReCreateDatabaseIsolatesTypedContextsAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var oldPlayer = provider.CreateNewPlayerContext(new GameConfiguration());
        using var oldGuild = provider.CreateNewGuildContext();
        using var oldFriend = provider.CreateNewFriendServerContext();

        oldPlayer.CreateNew<Account>().LoginName = "legacy";
        oldGuild.CreateNew<Guild>().Name = "OldGuild";
        oldFriend.CreateNew<Character>().Name = "OldChar";

        using (await provider.ReCreateDatabaseAsync().ConfigureAwait(false))
        {
            using var newPlayer = provider.CreateNewPlayerContext(new GameConfiguration());
            using var newGuild = provider.CreateNewGuildContext();
            using var newFriend = provider.CreateNewFriendServerContext();

            Assert.Multiple(async () =>
            {
                Assert.That(await oldPlayer.AccountLoginNameExistsAsync("legacy").ConfigureAwait(false), Is.True);
                Assert.That(await newPlayer.AccountLoginNameExistsAsync("legacy").ConfigureAwait(false), Is.False);
                Assert.That(await oldGuild.GuildWithNameExistsAsync("OldGuild").ConfigureAwait(false), Is.True);
                Assert.That(await newGuild.GuildWithNameExistsAsync("OldGuild").ConfigureAwait(false), Is.False);
                Assert.That(await oldFriend.CharacterExistsAsync("OldChar").ConfigureAwait(false), Is.True);
                Assert.That(await newFriend.CharacterExistsAsync("OldChar").ConfigureAwait(false), Is.False);
            });
        }
    }

    /// <summary>Saving fires <see cref="InMemoryContext.SavedChanges"/> once per unblocked save and commits pending key moves across multiple repositories.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SaveCommitsMultipleRepositoriesAndFiresEventOnceAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = (InMemoryContext)provider.CreateNewContext();
        var savedCount = 0;
        context.SavedChanges += (_, _) => savedCount++;

        var account = context.CreateNew<Account>();
        var newAccountId = Guid.NewGuid();
        ((IIdentifiable)account).Id = newAccountId;

        var guild = context.CreateNew<Guild>();
        var newGuildId = Guid.NewGuid();
        ((IIdentifiable)guild).Id = newGuildId;

        Assert.Multiple(async () =>
        {
            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
            Assert.That(savedCount, Is.EqualTo(1));
            Assert.That(await context.GetByIdAsync<Account>(newAccountId).ConfigureAwait(false), Is.SameAs(account));
            Assert.That(await context.GetByIdAsync<Guild>(newGuildId).ConfigureAwait(false), Is.SameAs(guild));
            Assert.That(await context.SaveChangesAsync().ConfigureAwait(false), Is.True);
            Assert.That(savedCount, Is.EqualTo(2));
        });
    }

    /// <summary>Disposal of an <see cref="InMemoryContext"/> is idempotent and does not clear provider-owned state.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DisposeIsIdempotentAndPreservesProviderDataAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        var first = provider.CreateNewContext();
        var item = first.CreateNew<Item>();
        first.Dispose();
        first.Dispose();

        using var second = provider.CreateNewContext();
        Assert.That(await second.GetByIdAsync<Item>(item.GetId()).ConfigureAwait(false), Is.SameAs(item));
    }
}
