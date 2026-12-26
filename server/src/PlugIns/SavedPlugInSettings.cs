// <copyright file="SavedPlugInSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.PlugIns;

using System.Text.Json;
using System.Text.Json.Nodes;

/// <summary>
/// Reads the saved settings of a plug-in where there is no reference handler, for example in an update of the data.
/// </summary>
public static class SavedPlugInSettings
{
    /// <summary>
    /// Reads the settings of a plug-in as a database keeps them: the server saves them with reference markers (<c>"$id": ""</c>
    /// at each object and lists as <c>"$values"</c>), which neither a plain read nor one with preserved references understands.
    /// </summary>
    /// <typeparam name="T">The type of the settings.</typeparam>
    /// <param name="configuration">The configuration of the plug-in.</param>
    /// <returns>The settings; <c>null</c>, when none are saved.</returns>
    /// <exception cref="System.Text.Json.JsonException">The settings can't be read.</exception>
    public static T? Read<T>(PlugInConfiguration configuration)
        where T : class
        => Read<T>(configuration.CustomConfiguration);

    /// <summary>Reads settings as a database keeps them.</summary>
    /// <typeparam name="T">The type of the settings.</typeparam>
    /// <param name="customConfiguration">The saved text.</param>
    /// <returns>The settings; <c>null</c>, when none are saved.</returns>
    /// <exception cref="System.Text.Json.JsonException">The settings can't be read.</exception>
    public static T? Read<T>(string? customConfiguration)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(customConfiguration))
        {
            return null;
        }

        var plain = new PlugInConfiguration { CustomConfiguration = WithoutReferences(JsonNode.Parse(customConfiguration))?.ToJsonString() };
        return plain.GetConfiguration<T>(null);
    }

    /// <summary>Removes the reference markers.</summary>
    /// <param name="node">The node with markers.</param>
    /// <returns>A copy without them.</returns>
    /// <exception cref="System.Text.Json.JsonException">A part refers to another one (<c>$ref</c>): it would be lost without the object it means.</exception>
    public static JsonNode? WithoutReferences(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj when obj["$values"] is JsonArray values:
                return WithoutReferences(values);
            case JsonObject obj when obj.ContainsKey("$ref"):
                throw new JsonException("The settings refer to another object, which can't be read here.");
            case JsonObject obj:
                return new JsonObject(obj.Where(property => property.Key is not "$id")
                    .Select(property => KeyValuePair.Create(property.Key, WithoutReferences(property.Value))));
            case JsonArray array:
                return new JsonArray(array.Select(WithoutReferences).ToArray());
            default:
                return node?.DeepClone();
        }
    }
}
