// <copyright file="ConfigurationLoaderTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Collections.Generic;
using System.Data.Common;
using System.IO;
using System.Runtime.CompilerServices;
using System.Threading;
using HNMO.Persistence.EntityFramework.DesignTime;
using HNMO.Persistence.EntityFramework.Loading;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Tests the generated loader of the configuration.</summary>
[TestFixture]
[NonParallelizable]
public class ConfigurationLoaderTests
{
    private TestDatabase? _database;

    /// <summary>Deletes the database.</summary>
    /// <returns>The task.</returns>
    [TearDown]
    public async Task DeleteDatabaseAsync()
    {
        AppContext.SetSwitch(GameConfigurationLoader.DisableSwitch, false);
        if (this._database is { } database)
        {
            this._database = null;
            await database.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>JSON-19 and JSON-21: the file in the project is the one which the generator writes now, with a query for each table.</summary>
    [Test]
    public void FileInTheProjectIsUpToDate()
    {
        var folder = Path.GetFullPath(Path.Combine(TestFolder(), "..", "..", "src", "Core", "Persistence.EntityFramework"));
        var project = File.ReadAllText(Path.Combine(folder, "Loading", GameConfigurationLoaderGenerator.FileName)).Replace("\r\n", "\n", StringComparison.Ordinal);
        Assert.That(GameConfigurationLoaderGenerator.Generate(EntityDataContext.CompleteModel).Replace("\r\n", "\n", StringComparison.Ordinal), Is.EqualTo(project));
        Assert.That(GameConfigurationLoader.QueryCount, Is.EqualTo(87));
        var queries = project.Split('\n').Where(x => x.TrimStart().StartsWith("\"SELECT", StringComparison.Ordinal)).ToList();
        Assert.That(queries, Has.Count.EqualTo(87));
        Assert.That(queries.Where(x => x.Contains(" FROM data.", StringComparison.Ordinal) != x.Contains(" WHERE ", StringComparison.Ordinal)), Is.Empty);
        Assert.That(queries.Count(x => x.Contains(" WHERE ", StringComparison.Ordinal)), Is.EqualTo(4));

        var target = Directory.CreateTempSubdirectory();
        try
        {
            Assert.That(Program.Main(target.FullName), Is.Zero);
            Assert.That(Program.Main(), Is.EqualTo(1));
            Assert.That(File.ReadAllText(Path.Combine(target.FullName, "Loading", GameConfigurationLoaderGenerator.FileName)).Replace("\r\n", "\n", StringComparison.Ordinal), Is.EqualTo(project));
        }
        finally
        {
            target.Delete(true);
        }
    }

    /// <summary>JSON-19: each value of the configuration comes back, but nothing of the players.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WholeConfigurationIsLoadedAsync()
    {
        this._database = await TestDatabase.CreateAsync().ConfigureAwait(false);
        var parts = SampleValues.CreateGraph(typeof(GameConfiguration), []);
        var accountParts = SampleValues.CreateGraph(typeof(Account), parts);
        var stored = await this._database.StoreAsync([.. parts, .. accountParts]).ConfigureAwait(false);
        Assert.That(accountParts.OfType<Item>(), Is.Not.Empty);

        await using var context = new EntityDataContext(this._database.Options);
        var configuration = (await GameConfigurationLoader.LoadAllAsync(context).ConfigureAwait(false)).Single();
        Assert.That((context.Database.GetDbConnection().State, context.ChangeTracker.Entries().Count()), Is.EqualTo((System.Data.ConnectionState.Closed, 0)));
        context.Attach(configuration);
        var actual = TestDatabase.GetValues(context);

        var players = accountParts.OfType<IIdentifiable>().Select(x => x.Id).ToHashSet();
        Assert.That(context.ChangeTracker.Entries().Where(x => x.Entity is IIdentifiable item && players.Contains(item.Id)), Is.Empty);
        await using var other = new EntityDataContext(this._database.Options);
        var expectedConfiguration = (await new Json.GameConfigurationJsonObjectLoader().LoadAllObjectsAsync<GameConfiguration>(other, new Json.CachingReferenceHandler()).ConfigureAwait(false)).Single();
        other.Attach(expectedConfiguration);
        var expected = TestDatabase.GetValues(other);
        Assert.That(expected, Has.Count.GreaterThan(80));
        Assert.That(actual.Keys, Is.EquivalentTo(expected.Keys));
        foreach (var (key, values) in expected)
        {
            Assert.That(actual[key], Is.EqualTo(values), key.Type);
            Assert.That(actual[key], Is.EqualTo(stored[key]), key.Type);
        }
    }

    /// <summary>JSON-20: an object which isn't there, or which belongs to a player, has only its identifier. It's always the same one.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MissingObjectsHaveAnIdentifierAsync()
    {
        var missing = Guid.Parse("11111111-2222-3333-4444-555555555555");
        this._database = await TestDatabase.CreateAsync().ConfigureAwait(false);
        var configuration = new GameConfiguration { Id = Guid.NewGuid() };
        configuration.RawItems.Add(new() { Id = Guid.NewGuid(), SkillId = missing });
        configuration.RawItems.Add(new() { Id = Guid.NewGuid(), SkillId = missing });
        await using (var context = new EntityDataContext(this._database.Options))
        {
            await using var transaction = await context.Database.BeginTransactionAsync().ConfigureAwait(false);
            await context.Database.ExecuteSqlRawAsync("SET LOCAL session_replication_role = replica").ConfigureAwait(false);
            context.Add(configuration);
            await context.SaveChangesAsync().ConfigureAwait(false);
            await transaction.CommitAsync().ConfigureAwait(false);
        }

        await using var reading = new EntityDataContext(this._database.Options);
        var items = (await GameConfigurationLoader.LoadAllAsync(reading).ConfigureAwait(false)).Single().RawItems.ToList();
        Assert.That((items.Count, items[0].RawSkill.Id), Is.EqualTo((2, missing)));
        Assert.That(items[1].RawSkill, Is.SameAs(items[0].RawSkill));
    }

    /// <summary>JSON-18: the switch brings back the large query, which needs a transaction.</summary>
    /// <param name="value">The value of the switch, or <c>null</c> without a change.</param>
    /// <param name="isLarge">If the large query is expected.</param>
    /// <returns>The task.</returns>
    [TestCase(null, false)]
    [TestCase(false, false)]
    [TestCase(true, true)]
    public async Task SwitchIsUsedAsync(bool? value, bool isLarge)
    {
        if (value is { } isDisabled)
        {
            AppContext.SetSwitch("HNMO.Persistence.DisableGameConfigurationLoader", isDisabled);
        }

        this._database = await TestDatabase.CreateAsync().ConfigureAwait(false);
        var (first, second) = (new GameConfiguration { Id = Guid.NewGuid(), MaximumLevel = 5 }, new GameConfiguration { Id = Guid.NewGuid() });
        await this._database.StoreAsync([first, second]).ConfigureAwait(false);
        var counter = new TransactionCounter();
        var options = new DbContextOptionsBuilder(this._database.Options).AddInterceptors(counter).Options;
        var provider = new CacheAwareRepositoryProvider(() => new EntityDataContext(options), () => new ConfigurationContext(options));
        provider.EnsureCachesForCurrentGameConfiguration();
        Assert.That(provider.LoadedGameConfiguration, Is.Not.Null);
        Assert.That(counter.Count, Is.EqualTo(isLarge ? 1 : 0));

        using var context = new EntityFrameworkContext(new EntityDataContext(options), new NonCachingRepositoryProvider(() => new EntityDataContext(options)), NullLogger<EntityFrameworkContext>.Instance);
        Assert.That(await ((IContext)context).GetByIdAsync<HNMO.DataModel.Configuration.GameConfiguration>(Guid.NewGuid()).ConfigureAwait(false), Is.Null);
        var loaded = await ((IContext)context).GetByIdAsync<HNMO.DataModel.Configuration.GameConfiguration>(first.Id).ConfigureAwait(false);
        Assert.That((loaded!.MaximumLevel, context.HasChanges), Is.EqualTo(((short)5, false)));
        Assert.That(counter.Count, Is.EqualTo(isLarge ? 3 : 0));
        loaded.MaximumLevel = 6;
        Assert.That(context.HasChanges, Is.True);

        // The context has an object now, so that the large query is used.
        var all = (await ((IContext)context).GetAsync<HNMO.DataModel.Configuration.GameConfiguration>().ConfigureAwait(false)).ToList();
        Assert.That(all, Has.Count.EqualTo(2).And.Member(loaded));
        Assert.That((loaded.MaximumLevel, counter.Count), Is.EqualTo(((short)6, isLarge ? 4 : 1)));
    }

    private static string TestFolder([CallerFilePath] string file = "") => Path.GetDirectoryName(file)!;

    private sealed class TransactionCounter : DbTransactionInterceptor
    {
        public int Count { get; private set; }

        public override ValueTask<DbTransaction> TransactionStartedAsync(DbConnection connection, TransactionEndEventData eventData, DbTransaction result, CancellationToken cancellationToken = default)
        {
            this.Count++;
            return ValueTask.FromResult(result);
        }
    }
}
