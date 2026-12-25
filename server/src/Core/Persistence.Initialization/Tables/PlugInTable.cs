// <copyright file="PlugInTable.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tables;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;

/// <summary>The settings of the plug-ins of a version: the identifier of the class, whether it's switched on, and its own settings.</summary>
public sealed class PlugInTable
{
    /// <summary>The name of the file.</summary>
    public const string FileName = "PlugInConfiguration.json";

    private static readonly string[] Columns = [nameof(PlugInConfiguration.TypeId), nameof(PlugInConfiguration.IsActive), "Settings"];
    private static readonly JsonSerializerOptions StoredForm = new() { WriteIndented = true };

    private readonly Dictionary<Guid, (bool IsActive, string? Settings)> _rows = [];

    private PlugInTable()
    {
    }

    /// <summary>Reads the table.</summary>
    /// <param name="file">The file.</param>
    /// <param name="hasObject">Determines whether the game has an object with an identifier, to which settings can refer.</param>
    /// <returns>The table.</returns>
    /// <exception cref="GameTableException">There are mistakes. It has all of them.</exception>
    public static PlugInTable Read(byte[] file, Func<Guid, bool> hasObject)
    {
        var result = new PlugInTable();
        var errors = new List<string>();
        try
        {
            using var document = JsonDocument.Parse(file);
            var columns = document.RootElement.GetProperty("columns").Deserialize<string[]>() ?? [];
            if (!columns.SequenceEqual(Columns))
            {
                throw new JsonException($"it needs the columns {string.Join(", ", Columns)}.");
            }

            foreach (var (index, row) in document.RootElement.GetProperty("rows").EnumerateArray().Index())
            {
                errors.AddRange(result.ReadRow(row, hasObject).Select(x => $"{FileName}, row {index + 1}: {x}"));
            }
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            errors.Add($"{FileName}: {ex.Message}");
        }

        return errors.Count == 0 ? result : throw new GameTableException(errors);
    }

    /// <summary>Gives the plug-ins these settings. The ones which aren't in the table keep theirs, and new ones are added.</summary>
    /// <param name="context">The context which makes the objects.</param>
    /// <param name="configuration">The configuration.</param>
    public void ApplyTo(IContext context, GameConfiguration configuration)
    {
        var known = configuration.PlugInConfigurations.ToDictionary(x => x.TypeId);
        foreach (var (id, row) in this._rows)
        {
            if (!known.TryGetValue(id, out var plugIn))
            {
                plugIn = (PlugInConfiguration)context.CreateNewWithId(typeof(PlugInConfiguration), id);
                plugIn.TypeId = id;
                configuration.PlugInConfigurations.Add(plugIn);
            }

            (plugIn.IsActive, plugIn.CustomConfiguration) = row;
        }
    }

    /// <summary>Gives the objects numbers, and finds the references to objects of the game which it doesn't have.</summary>
    private static IEnumerable<string> Prepare(JsonNode settings, Func<Guid, bool> hasObject)
    {
        var number = 0;
        return Visit(settings).ToList();

        IEnumerable<string> Visit(JsonNode? node)
        {
            if (node is JsonObject item)
            {
                if (item.ContainsKey("$id"))
                {
                    // The number has to stay the first property.
                    item["$id"] = (++number).ToString(CultureInfo.InvariantCulture);
                }

                if (item["$ref"] is { } reference && (!Guid.TryParse(reference.ToString(), out var target) || !hasObject(target)))
                {
                    yield return $"the game has no object {reference}.";
                }
            }

            foreach (var error in (node is JsonObject parent ? parent.Select(x => x.Value) : node as JsonArray ?? []).SelectMany(Visit))
            {
                yield return error;
            }
        }
    }

    private IEnumerable<string> ReadRow(JsonElement row, Func<Guid, bool> hasObject)
    {
        if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() != Columns.Length
            || row[0].ValueKind != JsonValueKind.String || !row[0].TryGetGuid(out var id) || id == Guid.Empty
            || row[1].ValueKind is not (JsonValueKind.True or JsonValueKind.False) || row[2].ValueKind is not (JsonValueKind.Object or JsonValueKind.Null))
        {
            return ["it needs an identifier, true or false, and settings or null."];
        }

        var settings = row[2].ValueKind == JsonValueKind.Null ? null : JsonObject.Create(row[2]);
        var errors = settings is null ? [] : Prepare(settings, hasObject).ToList();
        if (!this._rows.TryAdd(id, (row[1].GetBoolean(), settings?.ToJsonString(StoredForm))))
        {
            errors.Add("the identifier is there already.");
        }

        return errors.Select(x => $"({id}): {x}");
    }
}
