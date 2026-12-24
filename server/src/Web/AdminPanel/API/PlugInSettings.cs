// <copyright file="PlugInSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// Reads a plug-in's saved configuration straight from the database, so that a change in the admin
/// panel counts at once for the public endpoints.
/// </summary>
internal static class PlugInSettings
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(), new HNMO.Interfaces.LocalizedStringJsonConverter() },
    };

    /// <summary>
    /// Gets the saved configuration of a plug-in; <c>null</c> when it's deactivated or has none.
    /// </summary>
    /// <typeparam name="T">The configuration type.</typeparam>
    /// <param name="contextProvider">The persistence context provider.</param>
    /// <param name="plugInType">The plug-in type.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The configuration of an active plug-in, or <c>null</c>.</returns>
    public static Task<T?> ReadActiveAsync<T>(IPersistenceContextProvider contextProvider, Type plugInType, CancellationToken cancellationToken)
        where T : class
        => ReadActiveAsync<T>(contextProvider, plugInType, null, cancellationToken);

    /// <summary>
    /// Reads the saved settings of an active plug-in; when it's active but its settings were never saved,
    /// <paramref name="defaults"/> gives what the plug-in itself uses then.
    /// </summary>
    /// <typeparam name="T">The settings type.</typeparam>
    /// <param name="contextProvider">The persistence context provider.</param>
    /// <param name="plugInType">The plug-in type.</param>
    /// <param name="defaults">The settings of an active plug-in without saved settings, or null for none.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The settings, or null when the plug-in is off.</returns>
    public static Task<T?> ReadActiveAsync<T>(IPersistenceContextProvider contextProvider, Type plugInType, Func<T>? defaults, CancellationToken cancellationToken)
        where T : class
        => ReadActiveAsync(contextProvider, plugInType, defaults, null, cancellationToken);

    /// <summary>
    /// Reads the saved settings of an active plug-in after enforcing the runtime Hub/host feature gate for <paramref name="plugInType"/>.
    /// </summary>
    /// <typeparam name="T">The settings type.</typeparam>
    /// <param name="contextProvider">The persistence context provider.</param>
    /// <param name="plugInType">The plug-in type.</param>
    /// <param name="defaults">The settings of an active plug-in without saved settings, or null for none.</param>
    /// <param name="featureGate">Optional runtime feature gate (defaults to <see cref="HubFeatureGate.Default"/>).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The settings, or null when the plug-in is off or disabled by feature policy.</returns>
    public static async Task<T?> ReadActiveAsync<T>(IPersistenceContextProvider contextProvider, Type plugInType, Func<T>? defaults, IHubFeatureGate? featureGate, CancellationToken cancellationToken)
        where T : class
    {
        try
        {
            if (FeaturePolicyMap.TryGetFeatureId(plugInType.GUID, out var featureId)
                && !(featureGate ?? HubFeatureGate.Default).IsFeatureAllowed(featureId))
            {
                return null;
            }

            using var context = contextProvider.CreateNewTypedContext(typeof(PlugInConfiguration), false);
            var configurations = await context.GetAsync<PlugInConfiguration>(cancellationToken).ConfigureAwait(false);
            var configuration = configurations.FirstOrDefault(c => c.TypeId == plugInType.GUID);
            if (configuration is null)
            {
                // A plug-in without a saved row is active (plug-ins are active when registered).
                return defaults?.Invoke();
            }

            if (!configuration.IsActive)
            {
                return null;
            }

            if (string.IsNullOrWhiteSpace(configuration.CustomConfiguration))
            {
                return defaults?.Invoke();
            }

            return JsonSerializer.Deserialize<T>(WithoutReferences(JsonNode.Parse(configuration.CustomConfiguration)), Options);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>
    /// Reads a plug-in's row straight from the database (not the admin panel's cached configuration, which
    /// can miss a row the game server added after the panel loaded it).
    /// </summary>
    /// <typeparam name="T">The settings type.</typeparam>
    /// <param name="contextProvider">The persistence context provider.</param>
    /// <param name="plugInType">The plug-in type.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Whether the row exists, whether it's active, and its settings (null when none were saved).</returns>
    public static async Task<(bool Exists, bool IsActive, T? Settings)> ReadStoredAsync<T>(IPersistenceContextProvider contextProvider, Type plugInType, CancellationToken cancellationToken)
        where T : class
    {
        return await ReadRowAsync(contextProvider, plugInType, cancellationToken).ConfigureAwait(false) is { } row
            ? (true, row.IsActive, Parse<T>(row.CustomConfiguration))
            : (false, false, null);
    }

    /// <summary>Reads a plug-in's row straight from the database: the new context has no cache.</summary>
    /// <param name="contextProvider">The persistence context provider.</param>
    /// <param name="plugInType">The plug-in type.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The row; <see langword="null"/>, when there is none.</returns>
    public static async Task<PlugInConfiguration?> ReadRowAsync(IPersistenceContextProvider contextProvider, Type plugInType, CancellationToken cancellationToken)
    {
        using var context = contextProvider.CreateNewTypedContext(typeof(PlugInConfiguration), false);
        return (await context.GetAsync<PlugInConfiguration>(cancellationToken).ConfigureAwait(false)).FirstOrDefault(c => c.TypeId == plugInType.GUID);
    }

    /// <summary>Tells whether two values are the same; a list without entries is the same as none.</summary>
    /// <param name="left">The one value.</param>
    /// <param name="right">The other value.</param>
    /// <returns><see langword="true"/>, if so.</returns>
    public static bool IsSame(JsonNode? left, JsonNode? right) =>
        JsonNode.DeepEquals(left, right) || (left is null or JsonArray { Count: 0 } && right is null or JsonArray { Count: 0 });

    /// <summary>
    /// Reads stored settings. References to game data, such as the monsters of an event, are dropped: never save the result as a
    /// whole when the settings can hold them, but write the changed values into the stored text with <see cref="WriteChanges"/>.
    /// </summary>
    /// <typeparam name="T">The type of the settings.</typeparam>
    /// <param name="stored">The stored text.</param>
    /// <returns>The settings; <see langword="null"/>, when none were saved.</returns>
    public static T? Parse<T>(string? stored)
        where T : class =>
        string.IsNullOrWhiteSpace(stored) ? null : JsonSerializer.Deserialize<T>(WithoutReferences(JsonNode.Parse(stored)), Options);

    /// <summary>Writes only the values which differ into the stored settings; everything else stays as it was stored.</summary>
    /// <param name="stored">The stored settings.</param>
    /// <param name="before">The settings as they were read.</param>
    /// <param name="after">The settings as they are now.</param>
    public static void WriteChanges(JsonObject stored, JsonObject before, JsonObject after)
    {
        foreach (var (removed, _) in before.Where(entry => !after.ContainsKey(entry.Key)))
        {
            stored.Remove(StoredKey(stored, removed));
        }

        foreach (var (name, value) in after)
        {
            var old = before[name];
            var key = StoredKey(stored, name);
            if (IsSame(old, value))
            {
                continue;
            }

            if (value is JsonObject changed && old is JsonObject previous && stored[key] is JsonObject target && !target.ContainsKey("$ref") && target.ContainsKey("$values") == changed.ContainsKey("$values"))
            {
                WriteChanges(target, previous, changed);
            }
            else if (value is JsonArray items && old is JsonArray oldItems && Items(stored[key]) is { } targets
                     && items.Count == oldItems.Count && items.Count == targets.Count && items.All(item => item is JsonObject))
            {
                for (var i = 0; i < items.Count; i++)
                {
                    if (JsonNode.DeepEquals(oldItems[i], items[i]))
                    {
                        continue;
                    }

                    if (targets[i] is JsonObject element && !element.ContainsKey("$ref") && oldItems[i] is JsonObject oldElement)
                    {
                        WriteChanges(element, oldElement, (JsonObject)items[i]!);
                    }
                    else
                    {
                        targets[i] = items[i]!.DeepClone();
                    }
                }
            }
            else if (value is JsonArray && stored[key] is JsonObject list && list["$values"] is JsonArray)
            {
                list["$values"] = value.DeepClone();
            }
            else
            {
                stored[key] = value?.DeepClone();
            }
        }
    }

    // The settings are read without regard to upper and lower case.
    private static string StoredKey(JsonObject stored, string key) =>
        stored.ContainsKey(key) ? key : stored.FirstOrDefault(entry => string.Equals(entry.Key, key, StringComparison.OrdinalIgnoreCase)).Key ?? key;

    private static JsonArray? Items(JsonNode? node) => node as JsonArray ?? (node as JsonObject)?["$values"] as JsonArray;

    /// <summary>
    /// Drops the reference markers the admin panel's editor saves ("$id", "$ref", and lists as "$values"),
    /// so the plain settings can be read.
    /// </summary>
    private static JsonNode? WithoutReferences(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj when obj["$values"] is JsonArray values:
                return WithoutReferences(values.DeepClone());
            case JsonObject obj:
                var result = new JsonObject();
                foreach (var (key, value) in obj)
                {
                    if (key is "$id" or "$ref")
                    {
                        continue;
                    }

                    result[key] = WithoutReferences(value?.DeepClone());
                }

                return result;
            case JsonArray array:
                var list = new JsonArray();
                foreach (var item in array)
                {
                    list.Add(WithoutReferences(item?.DeepClone()));
                }

                return list;
            default:
                return node;
        }
    }
}
