// <copyright file="GameTableWriter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tables;

using System.Collections;
using System.Reflection;
using System.Text.Json;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>Writes a configuration of the game into tables.</summary>
public static class GameTableWriter
{
    /// <summary>Writes all tables. The same configuration always results in the same files, whatever the order of its lists is.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The files by their names.</returns>
    public static IReadOnlyDictionary<string, byte[]> Write(GameConfiguration configuration) => Write(GameTableSchema.Tables, [configuration]);

    /// <summary>Writes the tables of accounts for tests. Their passwords, addresses and letters aren't written.</summary>
    /// <param name="accounts">The accounts.</param>
    /// <returns>The files by their names.</returns>
    public static IReadOnlyDictionary<string, byte[]> WriteAccounts(IEnumerable<Account> accounts) => Write(GameTableSchema.AccountTables, accounts);

    /// <summary>Describes all files and columns, so that somebody can make them without this project.</summary>
    /// <returns>The text, in Markdown.</returns>
    public static string Describe()
    {
        var text = new StringBuilder("# Columns of the tables\n\n`GameTableWriter.Describe` makes this file; a test compares it.\n\n")
            .Append("- `-> X`: the identifier of a row of `X.json`, `null` if there is none. `-> X!`: never `null`.\n")
            .Append("- `[-> X]`: a list of identifiers, `[]` if empty.\n")
            .Append("- `owns`: the other row belongs to this one, and to no other.\n")
            .Append("- `?`: can be `null`. All others can't.\n");
        Add("Game", GameTableSchema.Tables);
        Add("Accounts for tests, in the folder `accounts`. References which aren't owned point to rows of the game", GameTableSchema.AccountTables);
        return text.ToString();

        void Add(string title, IReadOnlyList<GameTable> tables)
        {
            text.Append($"\n## {title}\n");
            foreach (var table in tables)
            {
                text.Append($"\n### {table.FileName}\n\n- `Id`: identifier\n").AppendJoin(null, table.Columns.Select(x => $"- `{x.Name}`: {GetDescription(x)}\n"));
            }
        }
    }

    private static string GetDescription(GameTableColumn column) => (column.IsPart ? "owns " : string.Empty) + column.Kind switch
    {
        GameTableColumnKind.Reference => $"-> {column.Target.Name}{(column.IsRequired ? "!" : string.Empty)}",
        GameTableColumnKind.List => $"[-> {column.Target.Name}]",
        GameTableColumnKind.Element => "value and kind of addition",
        _ => GetTypeName(column.Target) + (IsOptional(column) ? "?" : string.Empty),
    };

    private static bool IsOptional(GameTableColumn column) => Nullable.GetUnderlyingType(column.Target) is not null
        || (!column.Target.IsValueType && new NullabilityInfoContext().Create(column.Property).ReadState == NullabilityState.Nullable);

    private static string GetTypeName(Type type) => Nullable.GetUnderlyingType(type) is { } inner ? GetTypeName(inner)
        : type == typeof(byte[]) ? "bytes"
        : type.IsGenericType ? $"list of {GetTypeName(type.GetGenericArguments()[0])}"
        : type.IsEnum ? $"{type.Name} ({string.Join(", ", Enum.GetNames(type))})"
        : type.Name;

    private static Dictionary<string, byte[]> Write(IReadOnlyList<GameTable> tables, IEnumerable<object> roots)
    {
        var rows = tables.ToDictionary(x => x.Type, _ => new SortedDictionary<Guid, string>());
        foreach (var root in roots)
        {
            Add(root, tables[0]);
        }

        return tables.ToDictionary(x => x.FileName, x => CreateFile(x, rows[x.Type].Values));

        void Add(object item, GameTable table)
        {
            if (!rows[table.Type].TryAdd(item.GetId(), CreateRow(item, table)))
            {
                return;
            }

            foreach (var column in table.Columns.Where(x => x.IsPart))
            {
                var target = tables.Single(x => x.Type == column.Target);
                foreach (var part in GetItems(column.Property.GetValue(item)))
                {
                    Add(part, target);
                }
            }
        }
    }

    private static IEnumerable<object> GetItems(object? value) => value switch
    {
        null => [],
        IEnumerable items => items.Cast<object>(),
        _ => [value],
    };

    private static byte[] CreateFile(GameTable table, IReadOnlyCollection<string> rows)
    {
        // One row in one line, so that a change can be seen easily.
        var text = new StringBuilder("{\n\"columns\": ").Append(ToText(table.ColumnNames)).Append(",\n\"rows\": [");
        text.AppendJoin(",", rows.Select(x => $"\n{x}")).Append(rows.Count > 0 ? "\n]\n}\n" : "]\n}\n");
        return Encoding.UTF8.GetBytes(text.ToString());
    }

    private static string CreateRow(object item, GameTable table)
        => $"[{string.Join(", ", table.Columns.Select(x => GetText(x, x.Property.GetValue(item))).Prepend(ToText(item.GetId())))}]";

    private static string GetText(GameTableColumn column, object? value) => (column.Kind, value) switch
    {
        (_, null) => "null",
        (GameTableColumnKind.Element, SimpleElement element) => ToText(new GameTableElement(element.Value, element.AggregateType)),
        (GameTableColumnKind.Reference, _) => ToText(value.GetId()),
        (GameTableColumnKind.List, IEnumerable items) => ToText(items.Cast<object>().Select(x => x.GetId()).Order()),
        _ => JsonSerializer.Serialize(value, column.Target, GameTableSchema.ValueOptions),
    };

    private static string ToText<T>(T value) => JsonSerializer.Serialize(value, GameTableSchema.ValueOptions);
}
