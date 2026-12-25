// <copyright file="GameTableReader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tables;

using System.Globalization;
using System.Text.Json;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.Interfaces;

/// <summary>Reads the tables of a game, checks them, and makes the objects.</summary>
public sealed class GameTableReader
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi");

    private readonly Dictionary<Guid, (GameTable Table, object?[] Cells)> _rows = [];
    private readonly Dictionary<Guid, string> _owners = [];
    private readonly List<string> _errors = [];

    private GameTableReader()
    {
    }

    /// <summary>Reads all tables.</summary>
    /// <param name="read">Reads a file by its name; <c>null</c> if there is none.</param>
    /// <returns>The reader with the checked tables.</returns>
    /// <exception cref="GameTableException">There are mistakes. It has all of them.</exception>
    public static GameTableReader Read(Func<string, byte[]?> read)
    {
        var result = new GameTableReader();
        foreach (var table in GameTableSchema.Tables)
        {
            result.ReadTable(table, read(table.FileName));
        }

        result.CheckLinks();
        return result._errors.Count == 0 ? result : throw new GameTableException(result._errors);
    }

    /// <summary>Gets the texts which have no Vietnamese, or where it's the same as the English. For names that can be right.</summary>
    /// <returns>The table, the row, the column and the English text of each.</returns>
    public IEnumerable<string> GetTextsWithoutTranslation()
        => from row in this._rows
           from cell in row.Value.Table.Columns.Zip(row.Value.Cells)
           let text = cell.Second as LocalizedString?
           where !string.IsNullOrEmpty(text?.Value)
           let english = text.Value.ValueInNeutralLanguage
           let vietnamese = text.Value.GetTranslation(Vietnamese, false)
           where vietnamese is null || vietnamese == english
           select $"{row.Value.Table.Name} {row.Key}, {cell.First.Name}: {english}";

    /// <summary>Makes all objects.</summary>
    /// <param name="context">The context which makes them.</param>
    /// <param name="configuration">The configuration to which they are added.</param>
    /// <returns>
    /// Sets the references which have to wait until all objects are saved, because they form a circle. For example, two maps
    /// can be the safe zone of each other, but a database needs one of them first.
    /// </returns>
    /// <exception cref="ArgumentException">The tables are for a configuration with another identifier.</exception>
    public Action AddTo(IContext context, GameConfiguration configuration)
    {
        if (!this._rows.TryGetValue(configuration.GetId(), out var root) || root.Table.Type != typeof(GameConfiguration))
        {
            throw new ArgumentException($"The tables have no configuration with the identifier {configuration.GetId()}.", nameof(configuration));
        }

        var items = this._rows.ToDictionary(x => x.Key, x => x.Key == configuration.GetId() ? configuration : context.CreateNewWithId(x.Value.Table.Type, x.Key));
        var circle = this.FindCircles(configuration.GetId());
        List<Action> waiting = [];
        foreach (var (id, (table, cells)) in this._rows)
        {
            for (var i = 0; i < cells.Length; i++)
            {
                var (column, cell) = (table.Columns[i], cells[i]);
                if (cell is Guid target && CanWait(column) && circle.Contains(id) && circle.Contains(target))
                {
                    waiting.Add(() => Fill(column, items[id], cell, items));
                }
                else
                {
                    Fill(column, items[id], cell, items);
                }
            }
        }

        return () => waiting.ForEach(x => x());
    }

    private static bool CanWait(GameTableColumn column) => column is { Kind: GameTableColumnKind.Reference, IsPart: false };

    private static void Fill(GameTableColumn column, object item, object? cell, IReadOnlyDictionary<Guid, object> items)
    {
        switch (column.Kind)
        {
            case GameTableColumnKind.List:
                var list = column.Property.GetValue(item)!;
                var add = column.Property.PropertyType.GetMethod(nameof(ICollection<>.Add))!;
                var owner = column.IsPart ? GameTableSchema.GetOwnerProperty(column.Target) : null;
                foreach (var id in (Guid[])cell!)
                {
                    add.Invoke(list, [items[id]]);
                    owner?.SetValue(items[id], item);
                }

                break;
            case GameTableColumnKind.Reference:
                column.Property.SetValue(item, cell is Guid target ? items[target] : null);
                break;
            case GameTableColumnKind.Element:
                // A new one, because an existing one ignores very small changes.
                var element = (GameTableElement)cell!;
                column.Property.SetValue(item, new SimpleElement(element.Value, element.AggregateType));
                break;
            default:
                column.Property.SetValue(item, cell);
                break;
        }
    }

    private static object? ReadCell(GameTableColumn column, JsonElement cell) => column.Kind switch
    {
        GameTableColumnKind.Reference when cell.ValueKind == JsonValueKind.Null => column.IsRequired ? throw new JsonException("It's required.") : null,
        GameTableColumnKind.Reference => cell.Deserialize<Guid>(GameTableSchema.ValueOptions),
        GameTableColumnKind.List => cell.Deserialize<Guid[]>(GameTableSchema.ValueOptions) ?? throw new JsonException("A list can be empty, but not null."),
        GameTableColumnKind.Element => cell.Deserialize<GameTableElement>(GameTableSchema.ValueOptions) ?? throw new JsonException("It's required."),
        _ when column.Target == typeof(LocalizedString) && cell.ValueKind is not (JsonValueKind.String or JsonValueKind.Null) => throw new JsonException("It isn't a text."),
        _ => cell.Deserialize(column.Target, GameTableSchema.ValueOptions),
    };

    /// <summary>Finds the rows which need each other: neither can be stored first.</summary>
    /// <param name="root">The configuration, which is stored already.</param>
    private HashSet<Guid> FindCircles(Guid root)
    {
        // A row needs what it points to. A part in a list needs its owner instead. Lists of others have a table of their own in the database.
        var needs = (from row in this._rows
                     from cell in row.Value.Table.Columns.Zip(row.Value.Cells)
                     from target in cell.Second as Guid[] ?? (cell.Second is Guid single && cell.First.Kind == GameTableColumnKind.Reference ? [single] : [])
                     where row.Key != root && (cell.First.Kind == GameTableColumnKind.Reference || cell.First.IsPart)
                     select cell.First.Kind == GameTableColumnKind.Reference ? (From: row.Key, To: target) : (From: target, To: row.Key)).ToList();
        var result = this._rows.Keys.ToHashSet();
        RemoveEnds(needs.ToLookup(x => x.From, x => x.To), needs.ToLookup(x => x.To, x => x.From));
        RemoveEnds(needs.ToLookup(x => x.To, x => x.From), needs.ToLookup(x => x.From, x => x.To));
        return result;

        void RemoveEnds(ILookup<Guid, Guid> next, ILookup<Guid, Guid> previous)
        {
            var open = result.ToDictionary(x => x, x => next[x].Count(result.Contains));
            var ends = new Queue<Guid>(open.Where(x => x.Value == 0).Select(x => x.Key));
            while (ends.TryDequeue(out var end))
            {
                result.Remove(end);
                foreach (var id in previous[end].Where(result.Contains))
                {
                    if (--open[id] == 0)
                    {
                        ends.Enqueue(id);
                    }
                }
            }
        }
    }

    private void ReadTable(GameTable table, byte[]? file)
    {
        if (file is null)
        {
            this._errors.Add($"{table.FileName} is missing.");
            return;
        }

        try
        {
            using var document = JsonDocument.Parse(file);
            var columns = document.RootElement.GetProperty("columns").Deserialize<string[]>() ?? [];
            var expected = table.ColumnNames.ToList();
            this._errors.AddRange(expected.Except(columns).Select(x => $"{table.FileName}: the column {x} is missing."));
            this._errors.AddRange(columns.Except(expected).Select(x => $"{table.FileName}: the column {x} is unknown."));
            this._errors.AddRange(columns.CountBy(x => x).Where(x => x.Value > 1).Select(x => $"{table.FileName}: the column {x.Key} is there {x.Value} times."));
            if (columns.Length != expected.Count || expected.Except(columns).Any())
            {
                return;
            }

            var places = expected.ConvertAll(x => Array.IndexOf(columns, x));
            foreach (var (index, row) in document.RootElement.GetProperty("rows").EnumerateArray().Index())
            {
                this.ReadRow(table, places, index + 1, row);
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            this._errors.Add($"{table.FileName}: {ex.Message}");
        }
    }

    private void ReadRow(GameTable table, List<int> places, int number, JsonElement row)
    {
        var place = $"{table.FileName}, row {number}";
        if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != places.Count)
        {
            this._errors.Add($"{place}: it needs {places.Count} cells.");
            return;
        }

        if (row[places[0]] is not { ValueKind: JsonValueKind.String } idCell || !idCell.TryGetGuid(out var id) || id == Guid.Empty)
        {
            this._errors.Add($"{place}: it has no valid identifier.");
            return;
        }

        var cells = new object?[table.Columns.Count];
        for (var i = 0; i < cells.Length; i++)
        {
            try
            {
                cells[i] = ReadCell(table.Columns[i], row[places[i + 1]]);
            }
            catch (JsonException ex)
            {
                this._errors.Add($"{place} ({id}), {table.Columns[i].Name}: {ex.Message}");
                cells[i] = table.Columns[i].Kind == GameTableColumnKind.List ? Array.Empty<Guid>() : null;
            }
        }

        if (!this._rows.TryAdd(id, (table, cells)))
        {
            this._errors.Add($"{place} ({id}): the identifier is there already, in {this._rows[id].Table.FileName}.");
        }
    }

    private void CheckLinks()
    {
        foreach (var (id, (table, cells)) in this._rows)
        {
            foreach (var (column, cell) in table.Columns.Zip(cells).Where(x => x.First.Kind >= GameTableColumnKind.Reference))
            {
                var place = $"{table.FileName} ({id}), {column.Name}";
                var targets = cell as Guid[] ?? (cell is Guid single ? [single] : []);
                this._errors.AddRange(targets.CountBy(x => x).Where(x => x.Value > 1).Select(x => $"{place}: {x.Key} is there {x.Value} times."));
                foreach (var target in targets.Distinct())
                {
                    this.CheckLink(column, target, place);
                }
            }
        }

        var alone = this._rows.Where(x => x.Value.Table.Type != typeof(GameConfiguration) && !this._owners.ContainsKey(x.Key));
        this._errors.AddRange(alone.Select(x => $"{x.Value.Table.FileName} ({x.Key}): it belongs to nothing."));
        if (this._rows.Values.Count(x => x.Table.Type == typeof(GameConfiguration)) != 1)
        {
            this._errors.Add($"{GameTableSchema.Tables[0].FileName}: it needs exactly one row.");
        }
    }

    private void CheckLink(GameTableColumn column, Guid target, string place)
    {
        if (!this._rows.TryGetValue(target, out var row) || row.Table.Type != column.Target)
        {
            this._errors.Add($"{place}: {column.Target.Name} has no row {target}.");
        }
        else if (column.IsPart && !this._owners.TryAdd(target, place))
        {
            this._errors.Add($"{place}: {target} belongs to {this._owners[target]} already.");
        }
        else
        {
            // It's fine.
        }
    }
}
