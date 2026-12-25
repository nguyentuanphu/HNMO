// <copyright file="ModelTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.EntityFramework.Tests;

using System.Globalization;
using System.IO;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

/// <summary>Compares the model with every table of the db-schema spec.</summary>
[TestFixture]
public class ModelTests
{
    private static readonly Dictionary<string, string[]> ExpectedTables = ReadExpectedTables();

    private static readonly DbContextOptions Options = new DbContextOptionsBuilder().UseNpgsql("Host=localhost").Options;

    private static readonly Lazy<IModel> CompleteModel = new(() =>
    {
        using var context = new EntityDataContext(Options);
        return context.GetService<IDesignTimeModel>().Model;
    });

    private static IEnumerable<string> TableNames => ExpectedTables.Keys;

    /// <summary>There are exactly the 132 tables of a game.</summary>
    [Test]
    public void TablesAreComplete()
    {
        Assert.That(ExpectedTables, Has.Count.EqualTo(132));
        Assert.That(Describe(CompleteModel.Value).Select(x => x[0]), Is.EquivalentTo(ExpectedTables.Keys));
    }

    /// <summary>A table has all its columns, keys, references and indexes, and nothing else.</summary>
    /// <param name="table">The table with its key.</param>
    [TestCaseSource(nameof(TableNames))]
    public void TableIsAsSpecified(string table)
    {
        var actual = Describe(CompleteModel.Value).Single(x => x[0] == table);
        Assert.That(actual, Is.EquivalentTo(ExpectedTables[table]));
    }

    private static IEnumerable<string[]> Describe(IModel model) => model.GetEntityTypes().Select(x => Describe(x).ToArray());

    private static IEnumerable<string> Describe(IEntityType type)
    {
        yield return $"table {type.GetSchema()}.{type.GetTableName()} key({Join(type.FindPrimaryKey()!.Properties)})";
        foreach (var key in type.GetKeys().Where(x => !x.IsPrimaryKey()))
        {
            yield return $"  alternate({Join(key.Properties)})";
        }

        foreach (var column in type.GetProperties())
        {
            yield return $"  column {column.GetColumnName()} {column.GetColumnType()}{(column.IsNullable ? string.Empty : " not null")}{(column.TryGetDefaultValue(out var value) ? string.Create(CultureInfo.InvariantCulture, $" default {value}") : string.Empty)}";
        }

        foreach (var reference in type.GetForeignKeys())
        {
            var principal = reference.PrincipalEntityType;
            yield return $"  reference({Join(reference.Properties)}) {principal.GetSchema()}.{principal.GetTableName()}({Join(reference.PrincipalKey.Properties)}) {GetRule(reference.DeleteBehavior)}";
        }

        foreach (var index in type.GetIndexes())
        {
            yield return $"  index({Join(index.Properties)}){(index.IsUnique ? " unique" : string.Empty)}";
        }
    }

    private static string GetRule(DeleteBehavior behavior) => behavior is DeleteBehavior.ClientSetNull ? "NoAction" : behavior.ToString();

    private static string Join(IEnumerable<IProperty> properties) => string.Join(", ", properties.Select(x => x.GetColumnName()));

    private static Dictionary<string, string[]> ReadExpectedTables()
    {
        using var stream = typeof(ModelTests).Assembly.GetManifestResourceStream("Tables.txt")!;
        using var reader = new StreamReader(stream);
        var tables = new List<List<string>>();
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith("table", StringComparison.Ordinal))
            {
                tables.Add([]);
            }

            tables[^1].Add(line);
        }

        return tables.ToDictionary(x => x[0], x => x.ToArray());
    }
}
