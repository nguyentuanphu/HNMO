// <copyright file="JsonLoaderTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Collections.Generic;
using HNMO.Persistence.EntityFramework.Json;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

/// <summary>Tests the queries which give whole objects as JSON, and loads some from a real database (JSON-10 to JSON-17).</summary>
[TestFixture]
public class JsonLoaderTests
{
    private TestDatabase? _database;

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

    /// <summary>JSON-10.</summary>
    [Test]
    public void QueryHasThreeColumns()
    {
        const string Start = "select result.\"Id\" as \"$id\", result.\"Id\" as id, row_to_json(result) as \"Account\" from (select a.\"Id\" as \"$id\", a.*, ";
        Assert.That(BuildQuery<Account>(true), Does.StartWith(Start).And.EndsWith(" from \"data\".\"Account\" a) result where result.\"Id\" = @id;"));
        Assert.That(BuildQuery<Account>(false), Does.StartWith(Start).And.EndsWith(" from \"data\".\"Account\" a) result;"));
    }

    /// <summary>JSON-11 to JSON-13.</summary>
    [Test]
    public void ReferencesAndListsArePartOfTheQuery()
    {
        var account = BuildQuery<Account>(true);
        Assert.That(account, Does.Contain("(select row_to_json(b) from (select b.\"Id\" as \"$id\", b.*, "));
        Assert.That(account, Does.Contain(" from \"data\".\"ItemStorage\" b where b.\"Id\" = a.\"VaultId\") b) as \"RawVault\""));
        Assert.That(account, Does.Contain("array_to_json(array(select row_to_json(b) from (select b.\"Id\" as \"$id\", b.*, "));
        Assert.That(account, Does.Contain(" from \"data\".\"Character\" b where b.\"AccountId\" = a.\"Id\") b)) as \"RawCharacters\""));
        Assert.That(account, Does.Contain("array_to_json(array(select json_build_object('$ref', b.\"CharacterClassId\") from \"data\".\"AccountCharacterClass\" b where b.\"AccountId\" = a.\"Id\")) as \"UnlockedCharacterClasses\""));
        Assert.That(BuildQuery<Character>(true), Does.Contain("(case when a.\"CharacterClassId\" is null then null else json_build_object('$ref', a.\"CharacterClassId\") end) as \"RawCharacterClass\""));
        Assert.That(BuildQuery<Item>(true), Does.Contain(", json_build_object('$ref', a.\"ItemStorageId\") as \"RawItemStorage\"").And.Not.Contain("\"ItemStorage\" b"));
    }

    /// <summary>JSON-14: no query is deeper than eight objects.</summary>
    [Test]
    public void DepthIsLimited()
    {
        var queries = EntityDataContext.CompleteModel.GetEntityTypes().Where(x => x.FindPrimaryKey()!.Properties is [{ Name: "Id" }]).Select(x => new JsonQueryBuilder().BuildQuery(x, false)).ToList();
        Assert.That(queries, Has.None.Contains(" i where ").And.None.Contains("row_to_json(i)"));

        // Nothing in the model is that deep, but a builder which follows the same reference again and again is.
        var query = new EndlessQueryBuilder().BuildQuery(EntityDataContext.CompleteModel.FindEntityType(typeof(ItemStorage))!, false);
        Assert.That(query, Does.Contain(" h where h.\"Id\" = g.").And.Not.Contain(" i where "));
    }

    /// <summary>JSON-15.</summary>
    [Test]
    public void MapsAreLast()
    {
        var type = EntityDataContext.CompleteModel.FindEntityType(typeof(GameConfiguration))!;
        var names = new GameConfigurationJsonQueryBuilder().GetNavigations(type).Select(x => x.Name).ToList();
        Assert.That(names[^1], Is.EqualTo("RawMaps"));
        Assert.That(names[..^1], Is.EqualTo(new JsonQueryBuilder().GetNavigations(type).Select(x => x.Name).Where(x => x != "RawMaps")).And.Ordered.Using((IComparer<string>)StringComparer.Ordinal));
        var item = EntityDataContext.CompleteModel.FindEntityType(typeof(GameMapDefinition))!;
        Assert.That(new GameConfigurationJsonQueryBuilder().GetNavigations(item), Is.EqualTo(new JsonQueryBuilder().GetNavigations(item)));
    }

    /// <summary>JSON-16 and JSON-17: a configuration and an account with everything which can belong to them come back with each value.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WholeObjectsAreLoadedAsync()
    {
        this._database ??= await TestDatabase.CreateAsync().ConfigureAwait(false);
        var configurationParts = SampleValues.CreateGraph(typeof(GameConfiguration), []);
        var accountParts = SampleValues.CreateGraph(typeof(Account), configurationParts);
        var expected = await this.StoreAsync([.. configurationParts, .. accountParts]).ConfigureAwait(false);
        var types = expected.Keys.Select(x => x.Type).ToHashSet();
        Assert.That(types, Has.Count.GreaterThan(80).And.Contains(nameof(MonsterSpawnArea)).And.Contains(nameof(ItemOptionLink)).And.Contains(nameof(AccountCharacterClass)));

        await using var context = new EntityDataContext(this._database.Options);
        var loader = new GameConfigurationJsonObjectLoader();
        var configuration = (await loader.LoadAllAsync<GameConfiguration>(context, new CachingReferenceHandler()).ConfigureAwait(false)).Single();
        var shared = new ConfigurationIdReferenceResolver();
        shared.AddConfiguration(configuration);
        Assert.That(context.Database.CurrentTransaction, Is.Null);

        await using var transaction = await context.Database.BeginTransactionAsync().ConfigureAwait(false);
        var references = new CachingReferenceHandler(shared);
        var account = await new AccountJsonObjectLoader().LoadAsync<Account>(context, ((Account)accountParts[0]).Id, references).ConfigureAwait(false);
        Assert.That(context.Database.CurrentTransaction, Is.SameAs(transaction));
        Assert.That(account!.Characters.Single().CharacterClass, Is.SameAs(configuration.CharacterClasses.First()));
        Assert.That(references.Current.ResolveReference(account.Id.ToString()), Is.SameAs(account));
        Assert.That(shared.ResolveReference(account.Id.ToString()), Is.Null);
        Assert.That(await new AccountJsonObjectLoader().LoadAsync<Account>(context, Guid.NewGuid(), references).ConfigureAwait(false), Is.Null);

        context.Attach(configuration);
        context.Attach(account);
        var actual = GetValues(context);
        Assert.That(actual.Keys, Is.EquivalentTo(expected.Keys));
        foreach (var (key, values) in expected)
        {
            Assert.That(actual[key], Is.EqualTo(values), key.Type);
        }
    }

    /// <summary>JSON-16: the prefix is a part of the command, and other types than the stored ones can't be loaded.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task CommandHasThePrefixAsync()
    {
        this._database ??= await TestDatabase.CreateAsync().ConfigureAwait(false);
        await using var context = new EntityDataContext(this._database.Options);
        var item = new ItemStorage { Money = 5 };
        await this.StoreAsync([item]).ConfigureAwait(false);
        var loaded = await new JsonObjectLoader(new WatchingQueryBuilder(), new DatabaseJsonDeserializer()).LoadAllAsync<ItemStorage>(context, new CachingReferenceHandler()).ConfigureAwait(false);
        Assert.That(loaded.Single(x => x.Id == item.Id).Money, Is.EqualTo(WatchingQueryBuilder.Off));
        Assert.That(async () => await new JsonObjectLoader().LoadAllAsync<object>(context, new CachingReferenceHandler()).ConfigureAwait(false), Throws.ArgumentException);
    }

    /// <summary>The objects of a configuration can be replaced and removed.</summary>
    [Test]
    public void SharedObjectsAreUpdated()
    {
        var shared = new ConfigurationIdReferenceResolver();
        var (first, second) = (new Skill { Id = Guid.NewGuid() }, new Skill());
        var id = first.Id.ToString();
        shared.Update(first);
        Assert.That((shared.ResolveReference(id), shared.GetReference(first, out var isKnown), isKnown), Is.EqualTo((first, id, true)));
        shared.AddReference(id, second);
        Assert.That(shared.ResolveReference(id), Is.SameAs(second));
        shared.Remove(first.Id);
        Assert.That((shared.ResolveReference(id), shared.GetReference(first, out isKnown), isKnown, shared.ResolveReference("1")), Is.EqualTo(((object?)null, id, false, (object?)null)));
        shared.Update(first);
        shared.Clear();
        Assert.That(shared.ResolveReference(id), Is.Null);
    }

    private static string BuildQuery<T>(bool byId) => new JsonQueryBuilder().BuildQuery(EntityDataContext.CompleteModel.FindEntityType(typeof(T))!, byId);

    private static Dictionary<(string Type, string Key), object?[]> GetValues(DbContext context)
        => context.ChangeTracker.Entries().ToDictionary(x => (x.Metadata.ClrType.Name, SampleValues.GetKey(x)), x => x.Metadata.GetProperties().Where(y => !y.IsShadowProperty()).Select(y => x.Property(y.Name).CurrentValue).ToArray());

    private async Task<Dictionary<(string Type, string Key), object?[]>> StoreAsync(List<object> items)
    {
        await using var context = new EntityDataContext(this._database!.Options);

        // Some objects refer to each other. The database needs both before it can take these references.
        var references = items.SelectMany(x => context.Model.FindEntityType(x.GetType())!.GetNavigations().Select(y => (Item: x, Navigation: y)))
            .Where(x => x.Navigation is { IsCollection: false, IsOnDependent: true, ForeignKey.IsRequired: false, Inverse: null } && !SampleValues.IsPart(x.Navigation))
            .Select(x => (x.Item, Property: x.Navigation.PropertyInfo!, Value: x.Navigation.PropertyInfo!.GetValue(x.Item))).Where(x => x.Value is not null).ToList();
        references.ForEach(x => x.Property.SetValue(x.Item, null));
        context.AddRange(items);
        await context.SaveChangesAsync().ConfigureAwait(false);
        references.ForEach(x => x.Property.SetValue(x.Item, x.Value));
        await context.SaveChangesAsync().ConfigureAwait(false);
        return GetValues(context);
    }

    /// <summary>Gives the setting of the database, which counts while the query runs, as the money of each storage.</summary>
    private sealed class WatchingQueryBuilder : JsonQueryBuilder
    {
        public const int Off = 77;

        public override string BuildQuery(IEntityType type, bool byId)
            => $"select a.\"Id\", a.\"Id\", json_build_object('$id', a.\"Id\", 'Money', case current_setting('jit') when 'off' then {Off} else 0 end) from data.\"ItemStorage\" a;";
    }

    /// <summary>Gives the same reference to the type itself for each object.</summary>
    private sealed class EndlessQueryBuilder : JsonQueryBuilder
    {
        private static readonly INavigation Vault = EntityDataContext.CompleteModel.FindEntityType(typeof(Account))!.FindNavigation("RawVault")!;

        public override IEnumerable<INavigation> GetNavigations(IEntityType type) => [Vault];
    }
}
