// <copyright file="AccountReadOtherSeasonTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Operations;

using System.Threading;
using Moq;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Operations;

/// <summary>An account is shared by all seasons, its characters are not: each panel shows those of its own season.</summary>
[TestFixture]
public sealed class AccountReadOtherSeasonTests
{
    /// <summary>
    /// The panel of a season which the player never entered shows no characters, not those of Season 6.3.
    /// </summary>
    /// <param name="entered">Whether the player entered the season whose panel is open.</param>
    /// <returns>The task.</returns>
    [Test]
    public async Task PanelShowsOnlyCharactersOfItsSeasonAsync([Values] bool entered)
    {
        var shared = new InMemoryPersistenceContextProvider();
        var season = new InMemoryPersistenceContextProvider();
        var sharedConfiguration = await AddAccountAsync(shared, "InSeasonSix").ConfigureAwait(false);
        var seasonConfiguration = await AddAccountAsync(season, entered ? "InThisSeason" : null).ConfigureAwait(false);

        Assert.That(await ReadAsync(season, seasonConfiguration, shared).ConfigureAwait(false), Is.EqualTo(entered ? new[] { "InThisSeason" } : []));
        Assert.That(await ReadAsync(shared, sharedConfiguration, shared).ConfigureAwait(false), Is.EqualTo(new[] { "InSeasonSix" }));
    }

    private static async ValueTask<GameConfiguration> AddAccountAsync(InMemoryPersistenceContextProvider provider, string? characterName)
    {
        GameConfiguration configuration;
        using (var setup = provider.CreateNewContext())
        {
            configuration = setup.CreateNew<GameConfiguration>();
            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        if (characterName is not null)
        {
            using var context = provider.CreateNewPlayerContext(configuration);
            var account = context.CreateNew<Account>();
            account.LoginName = "alice";
            var character = context.CreateNew<Character>();
            character.Name = characterName;
            account.Characters.Add(character);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        return configuration;
    }

    private static async ValueTask<string[]> ReadAsync(InMemoryPersistenceContextProvider open, GameConfiguration configuration, InMemoryPersistenceContextProvider shared)
    {
        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(configuration);
        var login = new Mock<ILoginServer>();
        login.Setup(l => l.GetSnapshotAsync()).ReturnsAsync(new Dictionary<string, byte>());
        var operations = new AccountReadOperations(open, source.Object, login.Object, new SharedAccounts(shared));
        var account = await operations.GetAsync("alice", CancellationToken.None).ConfigureAwait(false);
        return account["characters"]!.AsArray().Select(c => (c!["name"] ?? c["Name"])!.GetValue<string>()).ToArray();
    }

    private sealed class SharedAccounts(InMemoryPersistenceContextProvider provider) : ISharedPersistenceContextProvider
    {
        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration) => provider.CreateNewPlayerContext(gameConfiguration);
    }
}
