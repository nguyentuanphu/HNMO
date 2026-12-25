// <copyright file="SettingsChangeText.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.EasyForm;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.DataModel.Configuration;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared;

/// <summary>Says in plain words what changes between two stored states of a plug-in.</summary>
public static class SettingsChangeText
{
    private const int MaximumDepth = 2;

    /// <summary>Lists the differences, one line for each setting.</summary>
    /// <param name="settingsType">The type of the settings, for the names of the fields.</param>
    /// <param name="change">What changes.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<string> Lines(Type? settingsType, PanelPlugInChange change)
    {
        var lines = new List<string>();
        if (change.Before.IsActive != change.After.IsActive)
        {
            lines.Add(FromTo(EventText.L("Feature", "Tính năng"), OnOff(change.Before.IsActive), OnOff(change.After.IsActive)));
        }

        AddDifferences(lines, settingsType, string.Empty, Parse(change.Before.Settings), Parse(change.After.Settings), 0);
        return lines;
    }

    private static void AddDifferences(List<string> lines, Type? type, string prefix, JsonObject before, JsonObject after, int depth)
    {
        var defaults = DefaultsOf(type);
        foreach (var name in before.Select(field => field.Key).Union(after.Select(field => field.Key)).Where(name => !name.StartsWith('$')))
        {
            // A field which isn't stored yet has the value of the program.
            var old = before.TryGetPropertyValue(name, out var oldValue) ? oldValue : defaults?[name];
            var next = after.TryGetPropertyValue(name, out var nextValue) ? nextValue : defaults?[name];
            if (JsonNode.DeepEquals(old, next))
            {
                continue;
            }

            var property = type?.GetProperty(name);
            var caption = prefix + CaptionOf(property, name);
            if (property is not null && PanelPlugInState.IsSecret(property))
            {
                lines.Add(string.Format(EventText.L("{0}: changes (secret, not shown)", "{0}: thay đổi (bí mật, không hiện)"), caption));
            }
            else if (old is JsonObject oldObject && next is JsonObject nextObject && depth < MaximumDepth && !IsList(oldObject) && !IsList(nextObject))
            {
                AddDifferences(lines, property?.PropertyType, caption + ", ", oldObject, nextObject, depth + 1);
            }
            else if (CountOf(old) is { } oldCount && CountOf(next) is { } nextCount)
            {
                lines.Add(oldCount == nextCount
                    ? string.Format(EventText.L("{0}: other entries ({1})", "{0}: các mục khác đi ({1} mục)"), caption, oldCount)
                    : string.Format(EventText.L("{0}: number of entries from {1} to {2}", "{0}: số mục từ {1} thành {2}"), caption, oldCount, nextCount));
            }
            else
            {
                lines.Add(FromTo(caption, ValueOf(property, old), ValueOf(property, next)));
            }
        }
    }

    private static string FromTo(string caption, string before, string after) =>
        string.Format(EventText.L("{0}: from {1} to {2}", "{0}: từ {1} thành {2}"), caption, before, after);

    private static string OnOff(bool isOn) => isOn ? EventText.L("on", "bật") : EventText.L("off", "tắt");

    private static string CaptionOf(PropertyInfo? property, string name) =>
        property?.GetCustomAttribute<DisplayAttribute>()?.GetName() is { Length: > 0 } caption ? caption : CaptionHelper.SeparateWords(name);

    private static string ValueOf(PropertyInfo? property, JsonNode? value)
    {
        if (value is not JsonValue single)
        {
            return value is null ? EventText.L("nothing", "không có gì") : EventText.L("another setting", "cài đặt khác");
        }

        if (single.TryGetValue<bool>(out var isOn))
        {
            return OnOff(isOn);
        }

        var type = property is null ? null : Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        if (type?.IsEnum is true && Enum.TryParse(type, single.ToString(), out var parsed) && parsed is not null)
        {
            return parsed is CashShopCoinType coin
                ? EventText.CoinName(coin)
                : type.GetField(parsed.ToString()!)?.GetCustomAttribute<DisplayAttribute>()?.GetName() ?? CaptionHelper.SeparateWords(parsed.ToString()!);
        }

        if (single.TryGetValue<decimal>(out var number))
        {
            return number.ToString("#,0.###", CultureInfo.CurrentUICulture);
        }

        var text = single.ToString().Trim();
        return text.Length switch
        {
            0 => EventText.L("nothing", "không có gì"),
            > 60 => $"“{text[..60]}…”",
            _ => $"“{text}”",
        };
    }

    private static bool IsList(JsonObject value) => value.ContainsKey("$values");

    private static int? CountOf(JsonNode? value) => value switch
    {
        JsonArray list => list.Count,
        JsonObject wrapped when wrapped["$values"] is JsonArray list => list.Count,
        _ => null,
    };

    private static JsonObject? DefaultsOf(Type? type)
    {
        try
        {
            return type is { IsClass: true, IsAbstract: false } && type != typeof(string) && type.GetConstructor(Type.EmptyTypes) is not null
                ? JsonSerializer.SerializeToNode(Activator.CreateInstance(type), type) as JsonObject
                : null;
        }
        catch (Exception ex) when (ex is NotSupportedException or JsonException or TargetInvocationException)
        {
            return null;
        }
    }

    private static JsonObject Parse(string? json)
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? [] : JsonNode.Parse(json) as JsonObject ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }
}
