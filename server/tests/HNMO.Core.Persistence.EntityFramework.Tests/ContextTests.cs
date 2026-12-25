// <copyright file="ContextTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.Caching.Memory;

/// <summary>Tests the models of the contexts which have only a part of the tables (CTX-01 to CTX-05).</summary>
[TestFixture]
public class ContextTests
{
    private static readonly DbContextOptions Options = new DbContextOptionsBuilder().UseNpgsql("Host=localhost").Options;

    private static IEnumerable<string> CompiledTypes =>
    [
        nameof(CastleSiegeData), nameof(CastleSiegeGuildRegistration), nameof(CastleSiegePendingReward), nameof(CrywolfData), nameof(GensAbuse),
        nameof(GensMember), nameof(MiniGameRankingEntry), nameof(PlugInConfiguration), nameof(SystemConfiguration),
    ];

    private static IEnumerable<Type> AllTypes => EntityDataContext.CompleteModel.GetEntityTypes().Select(x => x.ClrType).Where(x => x.GetProperty("Id") is not null);

    /// <summary>CTX-01.</summary>
    [Test]
    public void CompleteModelHasOnlyStoredClasses()
    {
        var types = EntityDataContext.CompleteModel.GetEntityTypes().ToList();
        Assert.That(types.Select(x => x.ClrType.Namespace).Distinct(), Is.EqualTo(new[] { "HNMO.Persistence.EntityFramework.Model" }));
        Assert.That(types.Select(x => x.GetSchema()).Distinct(), Is.EquivalentTo(new[] { "config", "data", "guild", "friend" }));
        Assert.That(types.Count(x => x.FindPrimaryKey()!.Properties.Count == 2), Is.EqualTo(16));
        Assert.That(EntityDataContext.CompleteModel, Is.SameAs(EntityDataContext.CompleteModel));
    }

    /// <summary>CTX-02.</summary>
    [Test]
    public void ConfigurationIsNotTracked()
    {
        using var context = new ConfigurationContext(Options);
        Assert.That(context.ChangeTracker.QueryTrackingBehavior, Is.EqualTo(QueryTrackingBehavior.NoTracking));
        Assert.That(context.Model.GetEntityTypes().Count(), Is.EqualTo(132));
        using var other = new EntityDataContext(Options);
        Assert.That(other.ChangeTracker.QueryTrackingBehavior, Is.EqualTo(QueryTrackingBehavior.TrackAll));
    }

    /// <summary>CTX-03.</summary>
    [Test]
    public void AccountsHaveNoConfiguration()
    {
        using var accounts = new AccountContext(Options);
        using var trades = new TradeContext(Options);
        var types = accounts.Model.GetEntityTypes().Select(x => x.ClrType).ToList();
        Assert.That(types, Is.SupersetOf(new[]
        {
            typeof(Account), typeof(Character), typeof(ItemStorage), typeof(Item), typeof(ItemOptionLink), typeof(ItemItemOfItemSet), typeof(LetterHeader),
            typeof(LetterBody), typeof(StatAttribute), typeof(SkillEntry), typeof(QuestMonsterKillRequirementState), typeof(CharacterQuestState),
            typeof(AccountCharacterClass), typeof(AssetOperation), typeof(CastleSiegePendingReward),
        }));
        Assert.That(accounts.Model.GetEntityTypes().Where(x => x.GetSchema() is not ("data" or "friend")).Select(x => x.ClrType), Is.EquivalentTo(new[] { typeof(PlugInConfiguration), typeof(PowerUpDefinition), typeof(PowerUpDefinitionValue) }), "Their base types have other namespaces, so that the rule doesn't leave them out.");
        Assert.That(accounts.Model.FindEntityType(typeof(Item))!.FindNavigation(nameof(Item.RawItemStorage)), Is.Null);
        Assert.That(accounts.Model.FindEntityType(typeof(ItemStorage))!.FindNavigation(nameof(ItemStorage.RawItems))!.ForeignKey.Properties.Single().Name, Is.EqualTo("ItemStorageId"));
        Assert.That(trades.Model.GetEntityTypes().Select(x => x.ClrType), Is.EquivalentTo(types.Where(x => x != typeof(ItemStorage))));
        AssertColumnsAreComplete(accounts.Model, _ => true);
        AssertColumnsAreComplete(trades.Model, _ => true);
    }

    /// <summary>CTX-04.</summary>
    /// <param name="name">The name of the type.</param>
    [TestCaseSource(nameof(CompiledTypes))]
    public void TypesOfARunningGameHaveTheirContext(string name)
    {
        var type = AllTypes.Single(x => x.Name == name);
        using var context = TypedContext.Create(type.BaseType!, Options);
        Assert.That((context.GetType().Name, context.EditType), Is.EqualTo((name + "TypedContext", type)));
        Assert.That(context.Model.FindEntityType(type), Is.Not.Null);
    }

    /// <summary>CTX-04 for the other types: each has a model of its own.</summary>
    [Test]
    public void OtherTypesShareTheContext()
    {
        // The usual cache has place for about a hundred models, and the other tests of this class fill it.
        using var cache = new MemoryCache(new MemoryCacheOptions());
        var options = new DbContextOptionsBuilder(Options).UseMemoryCache(cache).Options;
        using var monsters = TypedContext.Create(typeof(HNMO.DataModel.Configuration.MonsterDefinition), options);
        using var again = TypedContext.Create(typeof(MonsterDefinition), options);
        using var warps = TypedContext.Create(typeof(WarpInfo), options);
        Assert.That(monsters.GetType(), Is.EqualTo(typeof(TypedContext)));
        Assert.That(again.Model, Is.SameAs(monsters.Model));
        Assert.That(warps.Model, Is.Not.SameAs(monsters.Model));
        Assert.That(warps.Model.GetEntityTypes().Select(x => x.ClrType), Is.EquivalentTo(new[] { typeof(WarpInfo), typeof(ExitGate), typeof(GameConfiguration) }));
        Assert.That(() => TypedContext.Create(typeof(string), Options), Throws.ArgumentException);
    }

    /// <summary>The types of each context which edits one type.</summary>
    /// <param name="type">The type.</param>
    [TestCaseSource(nameof(AllTypes))]
    public void EachTypeCanBeEdited(Type type)
    {
        using var context = TypedContext.Create(type, Options);
        var scope = context.Scope;
        Assert.That(context.Model.GetEntityTypes().Select(x => x.ClrType), Is.EquivalentTo(scope.Edited.Concat(scope.ReadOnly)));
        Assert.That(scope.Edited, Does.Contain(type));
        AssertColumnsAreComplete(context.Model, scope.Edited.Contains);
    }

    /// <summary>The types which are only read, because the tools choose from them.</summary>
    /// <param name="type">The type which is edited.</param>
    /// <param name="additional">The type which is read.</param>
    [TestCase(typeof(GameServerDefinition), typeof(GameServerConfiguration))]
    [TestCase(typeof(GameServerEndpoint), typeof(GameClientDefinition))]
    [TestCase(typeof(ConnectServerDefinition), typeof(GameClientDefinition))]
    [TestCase(typeof(DuelArea), typeof(GameMapDefinition))]
    public void AdditionalTypesAreRead(Type type, Type additional)
    {
        using var context = TypedContext.Create(type, Options);
        Assert.That(context.Scope.ReadOnly, Does.Contain(additional));
    }

    /// <summary>An account with its parts is edited, but not the definitions of its items.</summary>
    [Test]
    public void OnlyPartsAreEdited()
    {
        using var context = TypedContext.Create(typeof(Account), Options);
        Assert.That(context.Scope.Edited, Is.SupersetOf(new[] { typeof(Account), typeof(Character), typeof(ItemStorage), typeof(Item), typeof(ItemOptionLink), typeof(AccountCharacterClass) }));
        Assert.That(context.Scope.ReadOnly, Is.SupersetOf(new[] { typeof(ItemDefinition), typeof(CharacterClass), typeof(AttributeDefinition), typeof(Skill) }));
        Assert.That(context.Scope.ReadOnly, Does.Not.Contain(typeof(GameConfiguration)), "The configuration doesn't own accounts.");
    }

    private static void AssertColumnsAreComplete(IModel model, Func<Type, bool> isEdited)
    {
        foreach (var type in model.GetEntityTypes().Where(x => isEdited(x.ClrType)))
        {
            var complete = EntityDataContext.CompleteModel.FindEntityType(type.ClrType)!;
            var missing = complete.GetProperties().Where(x => type.FindProperty(x.Name) is null).ToList();
            Assert.That(missing.Where(x => !x.IsShadowProperty()).Select(x => x.Name), Is.Empty, type.DisplayName());
            Assert.That(type.GetProperties().Select(x => (x.Name, x.GetColumnType())), Is.SubsetOf(complete.GetProperties().Select(x => (x.Name, x.GetColumnType()))), type.DisplayName());
        }
    }
}
