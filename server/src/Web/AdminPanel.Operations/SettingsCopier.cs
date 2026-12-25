// <copyright file="SettingsCopier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using HNMO.Interfaces;
using HNMO.DataModel.Configuration;
using HNMO.PlugIns;

/// <summary>
/// Prepares stored settings for another season. Settings name the things of the game by number: "ItemGroup" with
/// "ItemNumber", "MapNumber", "NpcNumbers" and so on. An entry of a list with something the other season doesn't have is
/// left out; a single setting keeps the value which the other season has now.
/// </summary>
internal static partial class SettingsCopier
{
    private const string Item = "item";
    private const string Map = "map";
    private const string Monster = "monster";
    private const string Skill = "skill";
    private const string Effect = "effect";
    private const string Class = "class";

    /// <summary>Gets the settings in a form which every season can read: without secrets, file names and references.</summary>
    /// <param name="settingsType">The type of the settings.</param>
    /// <param name="stored">The stored settings.</param>
    /// <returns>The settings; <c>null</c> when there are none.</returns>
    public static JsonObject? Export(Type settingsType, string? stored)
    {
        if (string.IsNullOrWhiteSpace(stored) || JsonNode.Parse(stored) is not JsonObject root)
        {
            return null;
        }

        var known = new Dictionary<string, JsonNode>();
        var result = (JsonObject)Plain(root, known)!;
        foreach (var property in settingsType.GetProperties().Where(PlugInDefaults.IsKept))
        {
            result.Remove(property.Name);
        }

        return result;
    }

    /// <summary>Lists what the settings point to, as far as the season has it.</summary>
    /// <param name="settings">The settings.</param>
    /// <param name="game">The game configuration of the season.</param>
    /// <returns>The things.</returns>
    public static IEnumerable<SettingsCopyThing> ThingsOf(JsonNode? settings, GameConfiguration game)
    {
        var keys = new HashSet<(string Kind, int Group, int Number)>();
        Collect(settings, keys);
        return keys.Select(key => Find(game, key)).OfType<SettingsCopyThing>();
    }

    /// <summary>Puts copied settings into the form of this season.</summary>
    /// <param name="settingsType">The type of the settings.</param>
    /// <param name="copied">The copied settings.</param>
    /// <param name="stored">The settings which this season has now.</param>
    /// <param name="missing">What this season doesn't have.</param>
    /// <param name="references">Reads and writes what the settings point to.</param>
    /// <returns>The settings to store.</returns>
    public static string Import(Type settingsType, JsonObject copied, string? stored, IReadOnlySet<(string Kind, int Group, int Number)> missing, ReferenceHandler? references)
    {
        var result = (JsonObject)copied.DeepClone();
        var current = string.IsNullOrWhiteSpace(stored) || JsonNode.Parse(stored) is not JsonObject root ? [] : (JsonObject)Plain(root, [])!;
        LeaveOut(result, current, missing);
        foreach (var property in settingsType.GetProperties().Where(PlugInDefaults.IsKept))
        {
            Keep(result, current, property.Name);
        }

        // Through the type and back: what is stored has the usual form, and nothing the program can't read gets that far.
        var written = new PlugInConfiguration { CustomConfiguration = result.ToJsonString() };
        var settings = written.GetConfiguration(settingsType, references) ?? throw new JsonException("The copied settings are empty.");
        written.SetConfiguration(settings, references);
        return written.CustomConfiguration!;
    }

    /// <summary>Tells which of the things this season doesn't have, or has switched off for good.</summary>
    /// <param name="things">The things.</param>
    /// <param name="game">The game configuration of this season.</param>
    /// <returns>The missing ones.</returns>
    public static IReadOnlyList<SettingsCopyThing> MissingIn(IEnumerable<SettingsCopyThing> things, GameConfiguration game) =>
        things.Where(thing => Find(game, (thing.Kind, thing.Group, thing.Number)) is null).ToList();

    private static SettingsCopyThing? Find(GameConfiguration game, (string Kind, int Group, int Number) key)
    {
        LocalizedString? name = key.Kind switch
        {
            Item => game.Items.FirstOrDefault(i => i.IsActive && i.Group == key.Group && i.Number == key.Number)?.Name,
            Map => game.Maps.FirstOrDefault(m => m.IsActive && m.Number == key.Number)?.Name,
            Monster => game.Monsters.FirstOrDefault(m => m.IsActive && m.Number == key.Number)?.Designation,
            Skill => game.Skills.FirstOrDefault(s => s.Number == key.Number)?.Name,
            Effect => game.MagicEffects.FirstOrDefault(e => e.Number == key.Number)?.Name,
            Class => game.CharacterClasses.FirstOrDefault(c => c.IsActive && c.Number == key.Number)?.Name,
            _ => null,
        };
        return name is { } found
            ? new SettingsCopyThing(key.Kind, key.Group, key.Number, found.GetTranslation(CultureInfo.GetCultureInfo("en")) ?? string.Empty, found.GetTranslation(CultureInfo.GetCultureInfo("vi")) ?? string.Empty)
            : null;
    }

    private static void Collect(JsonNode? node, HashSet<(string Kind, int Group, int Number)> keys)
    {
        switch (node)
        {
            case JsonObject fields:
                foreach (var name in fields.Select(field => field.Key))
                {
                    keys.UnionWith(ReferencesOf(fields, name).Select(reference => reference.Key));
                }

                foreach (var field in fields)
                {
                    if (field.Value is JsonArray list)
                    {
                        keys.UnionWith(list.Select(entry => EntryKey(field.Key, entry)).OfType<(string, int, int)>());
                    }

                    Collect(field.Value, keys);
                }

                break;
            case JsonArray entries:
                foreach (var entry in entries)
                {
                    Collect(entry, keys);
                }

                break;
        }
    }

    // What a single field points to, and which fields belong to it.
    private static IEnumerable<((string Kind, int Group, int Number) Key, string[] Fields)> ReferencesOf(JsonObject fields, string name)
    {
        if (!name.EndsWith("Number", StringComparison.Ordinal) || Whole(fields[name]) is not { } number)
        {
            yield break;
        }

        var prefix = name[..^"Number".Length];
        if (fields.ContainsKey(prefix + "Group"))
        {
            if (Whole(fields[prefix + "Group"]) is { } group)
            {
                yield return ((Item, group, number), [prefix + "Group", name, prefix + "Level"]);
            }
        }
        else if (KindOf(prefix) is { } kind)
        {
            yield return ((kind, 0, number), [name]);
        }
    }

    // What an entry of a plain list points to: numbers of maps, or items as "14 13" or "14:13".
    private static (string Kind, int Group, int Number)? EntryKey(string listName, JsonNode? entry)
    {
        if (listName.EndsWith("Items", StringComparison.Ordinal))
        {
            return entry is JsonValue value && value.TryGetValue<string>(out var text) && ItemText().Match(text) is { Success: true } match
                && int.TryParse(match.Groups[1].Value, CultureInfo.InvariantCulture, out var group) && int.TryParse(match.Groups[2].Value, CultureInfo.InvariantCulture, out var item)
                ? (Item, group, item)
                : null;
        }

        var name = listName.EndsWith("Numbers", StringComparison.Ordinal) ? listName[..^"Numbers".Length] : listName.EndsWith("Maps", StringComparison.Ordinal) ? Map : null;
        return name is not null && KindOf(name) is { } kind && Whole(entry) is { } number ? (kind, 0, number) : null;
    }

    private static string? KindOf(string name) =>
        name.EndsWith("map", StringComparison.OrdinalIgnoreCase) ? Map
        : name.EndsWith("monster", StringComparison.OrdinalIgnoreCase) || name.EndsWith("npc", StringComparison.OrdinalIgnoreCase) ? Monster
        : name.EndsWith("skill", StringComparison.OrdinalIgnoreCase) ? Skill
        : name.EndsWith("effect", StringComparison.OrdinalIgnoreCase) ? Effect
        : name.EndsWith("class", StringComparison.OrdinalIgnoreCase) ? Class
        : null;

    private static int? Whole(JsonNode? node) => node is JsonValue value && value.TryGetValue<int>(out var number) ? number : null;

    private static void LeaveOut(JsonObject fields, JsonObject current, IReadOnlySet<(string Kind, int Group, int Number)> missing)
    {
        foreach (var name in fields.Select(field => field.Key).ToList())
        {
            foreach (var (key, belonging) in ReferencesOf(fields, name))
            {
                if (missing.Contains(key))
                {
                    foreach (var field in belonging.Where(fields.ContainsKey))
                    {
                        Keep(fields, current, field);
                    }
                }
            }

            if (fields[name] is JsonObject inner)
            {
                LeaveOut(inner, current[name] as JsonObject ?? [], missing);
            }
            else if (fields[name] is JsonArray list)
            {
                LeaveOutEntries(name, list, missing);
            }
        }
    }

    private static void LeaveOutEntries(string name, JsonArray list, IReadOnlySet<(string Kind, int Group, int Number)> missing)
    {
        for (var i = list.Count - 1; i >= 0; i--)
        {
            if ((EntryKey(name, list[i]) is { } key && missing.Contains(key)) || (list[i] is JsonObject entry && !IsUsable(entry, missing)))
            {
                list.RemoveAt(i);
            }
        }
    }

    // Shortens the lists inside of an entry; an entry which itself needs something missing can't be used.
    private static bool IsUsable(JsonObject entry, IReadOnlySet<(string Kind, int Group, int Number)> missing)
    {
        foreach (var name in entry.Select(field => field.Key).ToList())
        {
            if (ReferencesOf(entry, name).Any(reference => missing.Contains(reference.Key))
                || (entry[name] is JsonObject inner && !IsUsable(inner, missing)))
            {
                return false;
            }

            if (entry[name] is JsonArray list)
            {
                LeaveOutEntries(name, list, missing);
            }
        }

        return true;
    }

    private static void Keep(JsonObject fields, JsonObject current, string name)
    {
        if (current.TryGetPropertyValue(name, out var value))
        {
            fields[name] = value?.DeepClone();
        }
        else
        {
            fields.Remove(name);
        }
    }

    // Lists are stored with ids and references to them, which mean nothing outside of their own text.
    private static JsonNode? Plain(JsonNode? node, Dictionary<string, JsonNode> known)
    {
        switch (node)
        {
            case JsonObject fields when fields["$ref"]?.ToString() is { } reference:
                return known.TryGetValue(reference, out var target) ? target.DeepClone() : throw new JsonException("The settings point to something which only this season knows.");
            case JsonObject fields:
                JsonNode result = fields["$values"] is JsonArray values
                    ? new JsonArray(values.Select(value => Plain(value, known)).ToArray())
                    : new JsonObject(fields.Where(field => !field.Key.StartsWith('$')).Select(field => KeyValuePair.Create(field.Key, Plain(field.Value, known))));
                if (fields["$id"]?.ToString() is { } id)
                {
                    known[id] = result;
                }

                return result;
            case JsonArray list:
                return new JsonArray(list.Select(value => Plain(value, known)).ToArray());
            default:
                return node?.DeepClone();
        }
    }

    [GeneratedRegex(@"^\s*(\d+)[ :,-](\d+)\s*$")]
    private static partial Regex ItemText();
}
