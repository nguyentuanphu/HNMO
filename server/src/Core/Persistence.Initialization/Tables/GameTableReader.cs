// <copyright file="GameTableReader.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tables;

using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;

/// <summary>Reads the tables of a game, checks them, and makes the objects.</summary>
public sealed class GameTableReader
{
    private static readonly CultureInfo Vietnamese = CultureInfo.GetCultureInfo("vi");

    private readonly Dictionary<Guid, (GameTable Table, object?[] Cells)> _rows = [];
    private readonly Dictionary<Guid, string> _owners = [];
    private readonly List<string> _errors = [];
    private readonly IReadOnlyList<GameTable> _tables;
    private readonly GameTableReader? _game;
    private Dictionary<Guid, object> _items = [];

    private GameTableReader(IReadOnlyList<GameTable> tables, GameTableReader? game)
    {
        this._tables = tables;
        this._game = game;
    }

    /// <summary>Reads all tables.</summary>
    /// <param name="read">Reads a file by its name; <c>null</c> if there is none.</param>
    /// <returns>The reader with the checked tables.</returns>
    /// <exception cref="GameTableException">There are mistakes. It has all of them.</exception>
    public static GameTableReader Read(Func<string, byte[]?> read) => Read(read, new(GameTableSchema.Tables, null));

    /// <summary>Reads the tables of accounts for tests.</summary>
    /// <param name="read">Reads a file by its name; <c>null</c> if there is none.</param>
    /// <returns>The reader with the checked tables.</returns>
    /// <exception cref="GameTableException">There are mistakes. It has all of them.</exception>
    public GameTableReader ReadAccounts(Func<string, byte[]?> read) => Read(read, new(GameTableSchema.AccountTables, this));

    /// <summary>Determines whether there is a row with an identifier.</summary>
    /// <param name="id">The identifier.</param>
    /// <returns><c>true</c>, if there is.</returns>
    public bool HasRow(Guid id) => this._rows.ContainsKey(id);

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

        this._items = this._rows.ToDictionary(x => x.Key, x => x.Key == configuration.GetId() ? configuration : context.CreateNewWithId(x.Value.Table.Type, x.Key));
        var items = this._items;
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

    /// <summary>Makes the accounts. The game has to be made already.</summary>
    /// <param name="context">The context which makes them.</param>
    /// <returns>The accounts.</returns>
    /// <exception cref="InvalidOperationException">These aren't tables of accounts, or their game isn't made yet.</exception>
    public IReadOnlyList<Account> AddAccountsTo(IContext context)
    {
        if (this._game is not { _items.Count: > 0 } game)
        {
            throw new InvalidOperationException("Accounts need the objects of their game.");
        }

        this._items = this._rows.ToDictionary(x => x.Key, x => context.CreateNewWithId(x.Value.Table.Type, x.Key));
        var items = new Dictionary<Guid, object>(game._items.Concat(this._items));
        foreach (var (id, (table, cells)) in this._rows)
        {
            foreach (var (column, cell) in table.Columns.Zip(cells))
            {
                Fill(column, items[id], cell, items);
            }
        }

        return [.. this._items.Values.OfType<Account>()];
    }

    /// <summary>Makes an account like another one. The game has to be made already.</summary>
    /// <param name="context">The context which makes it.</param>
    /// <param name="source">The login name of the other one.</param>
    /// <param name="name">The login name of the new one. The names of its characters begin with it, too.</param>
    /// <returns>The account; <c>null</c> if there is no other one.</returns>
    public Account? AddCopyTo(IContext context, string source, string name)
    {
        var row = this._rows.FirstOrDefault(x => x.Value.Table.Type == typeof(Account) && Equals(x.Value.Cells[GetIndex(x.Value.Table, nameof(Account.LoginName))], source));
        if (row.Value.Table is null || this._game is not { } game)
        {
            return null;
        }

        var copies = new Dictionary<Guid, object>();
        var open = new Queue<Guid>([row.Key]);
        while (open.TryDequeue(out var id))
        {
            var (table, cells) = this._rows[id];
            copies.Add(id, context.CreateNewWithId(table.Type, new(SHA256.HashData(Encoding.UTF8.GetBytes($"{name} {id}")).AsSpan(0, 16))));
            foreach (var part in cells.SelectMany(x => x as Guid[] ?? (x is Guid single ? [single] : [])).Where(this._rows.ContainsKey))
            {
                open.Enqueue(part);
            }
        }

        var items = new Dictionary<Guid, object>(game._items.Concat(copies));
        foreach (var id in copies.Keys)
        {
            foreach (var (column, cell) in this._rows[id].Table.Columns.Zip(this._rows[id].Cells))
            {
                Fill(column, items[id], cell, items);
            }
        }

        var account = (Account)copies[row.Key];
        account.LoginName = name;
        foreach (var character in account.Characters)
        {
            character.Name = name + (character.Name.StartsWith(source, StringComparison.Ordinal) ? character.Name[source.Length..] : character.Name);
        }

        return account;
    }

    private static GameTableReader Read(Func<string, byte[]?> read, GameTableReader result)
    {
        foreach (var table in result._tables)
        {
            result.ReadTable(table, read(table.FileName));
        }

        result.SeparateEffects();
        result.CheckLinks();
        return result._errors.Count == 0 ? result : throw new GameTableException(result._errors);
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

    private static int GetIndex(GameTable table, string column) => table.Columns.ToList().FindIndex(x => x.Name == column);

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
            }
        }

        var known = this._game is not null && this._game._rows.TryGetValue(id, out var other) ? other.Table : this._rows.GetValueOrDefault(id).Table;
        if (known is not null)
        {
            this._errors.Add($"{place} ({id}): the identifier is there already, in {known.FileName}.");
        }
        else
        {
            this._rows.Add(id, (table, cells));
        }
    }

    /// <summary>
    /// Some options share their effect with one of their levels. The level gets a copy, so that a change of one doesn't change the other.
    /// Its identifier follows from the ones of the level and the original, so that it's the same each time.
    /// </summary>
    private void SeparateEffects()
    {
        if (this._tables.FirstOrDefault(x => x.Type == typeof(IncreasableItemOption)) is not { } options)
        {
            return;
        }

        var levels = this._tables.Single(x => x.Type == typeof(ItemOptionOfLevel));
        var effectOfOption = GetIndex(options, nameof(IncreasableItemOption.PowerUpDefinition));
        var levelsOfOption = GetIndex(options, nameof(IncreasableItemOption.LevelDependentOptions));
        var effectOfLevel = GetIndex(levels, nameof(ItemOptionOfLevel.PowerUpDefinition));
        foreach (var option in this._rows.Values.Where(x => x.Table == options).ToList())
        {
            foreach (var id in option.Cells[levelsOfOption] as Guid[] ?? [])
            {
                if (option.Cells[effectOfOption] is Guid effect
                    && this._rows.TryGetValue(id, out var level) && level.Table == levels && level.Cells[effectOfLevel] is Guid other && other == effect)
                {
                    level.Cells[effectOfLevel] = this.Copy(effect, id);
                }
            }
        }
    }

    /// <summary>Copies a row with everything which belongs to it.</summary>
    /// <param name="id">The identifier of the row.</param>
    /// <param name="owner">The identifier of the new owner.</param>
    /// <returns>The identifier of the copy. If there is no such row, it's the given one, which is found as a mistake later.</returns>
    private Guid Copy(Guid id, Guid owner)
    {
        if (!this._rows.TryGetValue(id, out var row))
        {
            return id;
        }

        var result = new Guid(SHA256.HashData([.. id.ToByteArray(), .. owner.ToByteArray()]).AsSpan(0, 16));
        var cells = row.Table.Columns.Zip(row.Cells, (column, cell) => (column.IsPart, cell) switch
        {
            (true, Guid part) => this.Copy(part, result),
            (true, Guid[] parts) => Array.ConvertAll(parts, x => this.Copy(x, result)),
            _ => cell,
        });
        this._rows.Add(result, (row.Table, [.. cells]));
        return result;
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

        var alone = this._rows.Where(x => x.Value.Table != this._tables[0] && !this._owners.ContainsKey(x.Key));
        this._errors.AddRange(alone.Select(x => $"{x.Value.Table.FileName} ({x.Key}): it belongs to nothing."));
        if (this._game is not null)
        {
            this.CheckNames(typeof(Account), nameof(Account.LoginName));
            this.CheckNames(typeof(Character), nameof(Character.Name));
        }
        else if (this._rows.Values.Count(x => x.Table == this._tables[0]) != 1)
        {
            this._errors.Add($"{this._tables[0].FileName}: it needs exactly one row.");
        }
        else
        {
            // It's fine.
        }
    }

    /// <summary>Players find accounts and characters by their names, so each needs its own.</summary>
    private void CheckNames(Type type, string property)
    {
        var table = this._tables.Single(x => x.Type == type);
        var index = GetIndex(table, property);
        var names = this._rows.Values.Where(x => x.Table == table).Select(x => x.Cells[index] as string ?? string.Empty).CountBy(x => x, StringComparer.OrdinalIgnoreCase).ToList();
        this._errors.AddRange(names.Where(x => x.Key.Length == 0).Select(_ => $"{table.FileName}: a {property} is empty."));
        this._errors.AddRange(names.Where(x => x.Value > 1 && x.Key.Length > 0).Select(x => $"{table.FileName}: the {property} {x.Key} is there {x.Value} times."));
    }

    private void CheckLink(GameTableColumn column, Guid target, string place)
    {
        // Accounts have parts of their own, and point to rows of the game besides.
        var rows = column.IsPart ? this._rows : (this._game ?? this)._rows;
        if (!rows.TryGetValue(target, out var row) || row.Table.Type != column.Target)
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
