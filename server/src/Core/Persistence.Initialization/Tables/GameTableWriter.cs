// <copyright file="GameTableWriter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tables;

using System.Collections;
using System.Text.Json;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;

/// <summary>Writes a configuration of the game into tables.</summary>
public static class GameTableWriter
{
    /// <summary>Writes all tables. The same configuration always results in the same files, whatever the order of its lists is.</summary>
    /// <param name="configuration">The configuration.</param>
    /// <returns>The files by their names.</returns>
    public static IReadOnlyDictionary<string, byte[]> Write(GameConfiguration configuration)
    {
        var rows = GameTableSchema.Tables.ToDictionary(x => x.Type, _ => new SortedDictionary<Guid, string>());
        Add(configuration, GameTableSchema.Tables[0]);
        return GameTableSchema.Tables.ToDictionary(x => x.FileName, x => CreateFile(x, rows[x.Type].Values));

        void Add(object item, GameTable table)
        {
            if (!rows[table.Type].TryAdd(item.GetId(), CreateRow(item, table)))
            {
                return;
            }

            foreach (var column in table.Columns.Where(x => x.IsPart))
            {
                var target = GameTableSchema.Tables.Single(x => x.Type == column.Target);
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
