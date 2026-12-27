// <copyright file="StoredPlugInSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Text.Json.Nodes;
using HNMO.PlugIns;

/// <summary>Reads the settings of a plug-in as they are stored.</summary>
internal static class StoredPlugInSettings
{
    /// <summary>
    /// Reads the saved settings. The data initialization stores every object with an empty "$id" (and lists as "$values"),
    /// which the reference handler of the JSON serializer rejects as a duplicate identifier; so the markers are dropped.
    /// </summary>
    /// <typeparam name="T">The type of the settings.</typeparam>
    /// <param name="saved">The stored configuration.</param>
    /// <returns>The settings; <c>null</c>, if there are none.</returns>
    public static T? Read<T>(PlugInConfiguration? saved)
        where T : class
    {
        if (saved is null || string.IsNullOrWhiteSpace(saved.CustomConfiguration))
        {
            return null;
        }

        var plain = new PlugInConfiguration { CustomConfiguration = StripReferences(JsonNode.Parse(saved.CustomConfiguration))?.ToJsonString() };
        return plain.GetConfiguration<T>(null);
    }

    private static JsonNode? StripReferences(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj when obj["$values"] is JsonArray values:
                return StripReferences(values.DeepClone());
            case JsonObject obj:
                var result = new JsonObject();
                foreach (var (key, value) in obj)
                {
                    if (key is not ("$id" or "$ref"))
                    {
                        result[key] = StripReferences(value?.DeepClone());
                    }
                }

                return result;
            case JsonArray array:
                var list = new JsonArray();
                foreach (var item in array)
                {
                    list.Add(StripReferences(item?.DeepClone()));
                }

                return list;
            default:
                return node;
        }
    }
}
