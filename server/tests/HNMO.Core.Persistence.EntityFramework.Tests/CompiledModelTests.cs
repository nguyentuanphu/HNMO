// <copyright file="CompiledModelTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using HNMO.Persistence.EntityFramework.DesignTime;
using HNMO.Persistence.EntityFramework.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

/// <summary>Tests the models which were written as code.</summary>
[TestFixture]
public class CompiledModelTests
{
    private static IEnumerable<EntityDataContext> Contexts => CompiledModelGenerator.CreateContexts();

    /// <summary>The spec names twelve contexts.</summary>
    [Test]
    public void ModelsAreComplete()
    {
        string[] typed = ["CastleSiegeData", "CastleSiegeGuildRegistration", "CastleSiegePendingReward", "CrywolfData", "GensAbuse", "GensMember", "MiniGameRankingEntry", "PlugInConfiguration", "SystemConfiguration"];
        Assert.That(Contexts.Select(x => x.GetType().Name), Is.EquivalentTo(typed.Select(x => $"{x}TypedContext").Concat(["EntityDataContext", "AccountContext", "TradeContext"])));
        Assert.That(Directory.GetDirectories(ModelFolder()).Select(Path.GetFileName), Is.EquivalentTo(Contexts.Select(x => x.GetType().Name)));
    }

    /// <summary>The files in the project are the ones which the generator writes now.</summary>
    /// <param name="context">The context.</param>
    [TestCaseSource(nameof(Contexts))]
    public void FilesInTheProjectAreUpToDate(EntityDataContext context)
    {
        var target = Directory.CreateTempSubdirectory();
        try
        {
            var written = CompiledModelGenerator.Write(context, target.FullName).ToDictionary(x => Path.GetFileName(x), File.ReadAllText);
            var project = Directory.GetFiles(Path.Combine(ModelFolder(), context.GetType().Name)).ToDictionary(x => Path.GetFileName(x), File.ReadAllText);
            Assert.That(project.Keys, Is.EquivalentTo(written.Keys));
            Assert.That(written.Where(x => project[x.Key].Replace("\r\n", "\n", StringComparison.Ordinal) != x.Value.Replace("\r\n", "\n", StringComparison.Ordinal)).Select(x => x.Key), Is.Empty);
        }
        finally
        {
            context.Dispose();
            target.Delete(true);
        }
    }

    /// <summary>A context uses its written model, and this one has the same tables, columns, keys, references, indexes and annotations as the built one.</summary>
    /// <param name="context">The context.</param>
    [TestCaseSource(nameof(Contexts))]
    public void ModelIsLikeTheBuiltOne(EntityDataContext context)
    {
        using (context)
        {
            Assert.That(context.Model.GetType().Name, Is.EqualTo($"{context.GetType().Name}Model"));
            var expected = Describe(BuildModel(context)).ToList();
            Assert.That(expected, Has.Count.GreaterThan(5));
            Assert.That(Describe(context.Model), Is.EqualTo(expected));
        }
    }

    /// <summary>CTX-02 and CTX-04: the configuration uses the complete model, and all other types have one which is built when it's needed.</summary>
    [Test]
    public void OtherContextsHaveTheirModel()
    {
        var options = new DbContextOptionsBuilder().UseNpgsql("Host=localhost").Options;
        using var configuration = new ConfigurationContext(options);
        using var monster = TypedContext.Create(typeof(MonsterDefinition), options);
        using var skill = TypedContext.Create(typeof(Skill), options);
        Assert.That(configuration.Model, Is.SameAs(EntityDataContext.CompleteModel));
        Assert.That(configuration.ChangeTracker.QueryTrackingBehavior, Is.EqualTo(QueryTrackingBehavior.NoTracking));
        Assert.That(monster.Model.GetType(), Is.EqualTo(typeof(RuntimeModel)));
        Assert.That(skill.Model, Is.Not.SameAs(monster.Model));
    }

    /// <summary>Gets the model for the use at runtime which is made without the written one.</summary>
    private static IModel BuildModel(DbContext context)
        => context.GetService<IModelRuntimeInitializer>().Initialize((IModel)context.GetService<IDesignTimeModel>().Model, designTime: false);

    private static IEnumerable<string> Describe(IModel model)
    {
        yield return $"model{Annotations(model)}";
        foreach (var type in model.GetEntityTypes().OrderBy(x => x.Name, StringComparer.Ordinal))
        {
            yield return $"{type.Name} {type.ClrType} {type.GetSchema()}.{type.GetTableName()} {type.GetChangeTrackingStrategy()} base {type.BaseType?.Name}{Annotations(type)}";
            foreach (var property in type.GetProperties())
            {
                yield return $"  {property.Name} {property.ClrType} {property.GetColumnName()} {property.GetColumnType()} null {property.IsNullable} length {property.GetMaxLength()} generated {property.ValueGenerated} {property.IsConcurrencyToken} sentinel {property.Sentinel} "
                    + $"converter {property.GetTypeMapping().Converter?.GetType()} generator {property.GetValueGeneratorFactory()?.Invoke(property, type).GetType()} save {property.GetBeforeSaveBehavior()} {property.GetAfterSaveBehavior()} access {property.GetPropertyAccessMode()} member {property.PropertyInfo} {property.FieldInfo}{Annotations(property)}";
            }

            foreach (var key in type.GetKeys())
            {
                yield return $"  key {key.GetName()} {Join(key.Properties)} {key.IsPrimaryKey()}{Annotations(key)}";
            }

            foreach (var reference in type.GetForeignKeys())
            {
                yield return $"  reference {reference.GetConstraintName()} {Join(reference.Properties)} to {reference.PrincipalEntityType.Name} {Join(reference.PrincipalKey.Properties)} {reference.DeleteBehavior} {reference.IsRequired} {reference.IsUnique} {reference.IsOwnership}{Annotations(reference)}";
            }

            foreach (var navigation in type.GetNavigations())
            {
                yield return $"  navigation {navigation.Name} to {navigation.TargetEntityType.Name} {navigation.IsCollection} {navigation.Inverse?.Name} {navigation.IsEagerLoaded} {navigation.GetPropertyAccessMode()} {navigation.PropertyInfo} {navigation.FieldInfo}{Annotations(navigation)}";
            }

            foreach (var index in type.GetIndexes())
            {
                yield return $"  index {index.GetDatabaseName()} {Join(index.Properties)} {index.IsUnique}{Annotations(index)}";
            }
        }
    }

    private static string Annotations(IAnnotatable item) => string.Concat(item.GetAnnotations().OrderBy(x => x.Name, StringComparer.Ordinal).Select(x => $" [{x.Name}={x.Value}]"));

    private static string Join(IEnumerable<IProperty> properties) => string.Join(", ", properties.Select(x => x.Name));

    private static string ModelFolder([CallerFilePath] string file = "")
        => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(file)!, "..", "..", "src", "Core", "Persistence.EntityFramework", CompiledModelGenerator.FolderName));
}
