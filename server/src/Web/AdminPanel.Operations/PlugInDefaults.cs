// <copyright file="PlugInDefaults.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.PlugIns;

/// <summary>The settings which a plug-in has in a new installation.</summary>
internal static class PlugInDefaults
{
    /// <summary>Creates the settings of a new installation in their stored form.</summary>
    /// <param name="plugInType">The plug-in.</param>
    /// <param name="game">The game configuration, for settings which point to something in the game.</param>
    /// <param name="stored">The stored settings; its secrets and file names are kept.</param>
    /// <param name="references">Writes what the settings point to.</param>
    /// <returns>The settings; <c>null</c> when the plug-in offers no defaults.</returns>
    public static string? Create(Type plugInType, GameConfiguration game, string? stored, ReferenceHandler? references)
    {
        if (!plugInType.IsAssignableTo(typeof(ISupportDefaultCustomConfiguration))
            || Activator.CreateInstance(plugInType) is not ISupportDefaultCustomConfiguration plugIn)
        {
            return null;
        }

        var defaults = plugIn is NpcTalkPlugInBase npcTalk ? npcTalk.CreateDefaultConfig(game) : plugIn.CreateDefaultConfig();
        var written = new PlugInConfiguration();
        written.SetConfiguration(defaults, references);
        if (written.CustomConfiguration is not { } json || JsonNode.Parse(json) is not JsonObject result)
        {
            return null;
        }

        if (Parse(stored) is { } current)
        {
            foreach (var property in defaults.GetType().GetProperties().Where(IsKept))
            {
                if (current.TryGetPropertyValue(property.Name, out var value))
                {
                    result[property.Name] = value?.DeepClone();
                }
            }
        }

        return result.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>Compares two stored forms without regard to spaces and the order of the fields.</summary>
    /// <param name="first">One.</param>
    /// <param name="second">The other.</param>
    /// <returns>Whether they say the same.</returns>
    public static bool IsSame(string? first, string? second) => JsonNode.DeepEquals(Parse(first), Parse(second));

    /// <summary>Tells whether a setting stays when others take the place of the settings: a file holds what players own or were promised, a secret can't be made again, and Classic opt-in state belongs to this season.</summary>
    /// <param name="property">The setting.</param>
    /// <returns>Whether it stays.</returns>
    public static bool IsKept(PropertyInfo property) =>
        PanelPlugInState.IsSecret(property)
        || property.Name.EndsWith("FileName", StringComparison.Ordinal)
        || property.Name is "ClassicOptIn" or "ClassicOptInMigrated";

    private static JsonObject? Parse(string? json)
    {
        try
        {
            return string.IsNullOrWhiteSpace(json) ? null : JsonNode.Parse(json) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
