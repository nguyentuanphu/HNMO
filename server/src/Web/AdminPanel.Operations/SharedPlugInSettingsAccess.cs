// <copyright file="SharedPlugInSettingsAccess.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Threading;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// Centralizes shared host/website plug-in settings policy checks, shared-first reads with local
/// <see cref="PlugInConfiguration"/> fallback, and shared-store upserts.
/// </summary>
public static class SharedPlugInSettingsAccess
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter(), new LocalizedStringJsonConverter() },
    };

    /// <summary>
    /// Rejects writes to shared host/website plug-ins when running on a standalone <see cref="HnmoHostMode.Realm"/> host
    /// or a split-database realm not explicitly configured as <see cref="HnmoHostMode.Shared"/>.
    /// </summary>
    /// <param name="pluginId">The plug-in type identifier.</param>
    /// <param name="hostMode">The active host mode.</param>
    /// <param name="usesSeparateSharedDatabaseOverride">Optional test override for <see cref="HnmoSeasonInstance.IsSplitSeasonSixEnabled()"/>. Without a Shared Host every season keeps its own settings.</param>
    public static void EnsureWriteAllowed(Guid pluginId, HnmoHostMode hostMode, bool? usesSeparateSharedDatabaseOverride = null)
    {
        var usesSeparateSharedDb = usesSeparateSharedDatabaseOverride ?? HnmoSeasonInstance.IsSplitSeasonSixEnabled();
        if (SharedPlugInSettingsCatalog.IsShared(pluginId)
            && (hostMode == HnmoHostMode.Realm || (hostMode != HnmoHostMode.Shared && usesSeparateSharedDb)))
        {
            throw new AdminOperationException(
                AdminOperationException.L(
                    "Shared host and website plug-in settings can only be changed on the Shared Host panel.",
                    "Cài đặt plugin dùng chung của host và website chỉ có thể được thay đổi trên bảng điều khiển Shared Host."),
                AdminOperationErrorKind.Forbidden);
        }
    }

    /// <summary>
    /// Reads a plug-in's stored row, consulting <paramref name="store"/> (or
    /// <see cref="SharedPlugInSettingsRegistry.Current"/>) first for plug-ins in
    /// <see cref="SharedPlugInSettingsCatalog"/> and falling back to local <see cref="PlugInConfiguration"/>
    /// when no shared row exists yet. The Shared Host starts without any row, because only a season's program adds them:
    /// there, a shared plug-in without saved settings has its default ones, as in a season which was started once.
    /// </summary>
    /// <typeparam name="T">The configuration type.</typeparam>
    /// <param name="contextProvider">The persistence context provider.</param>
    /// <param name="plugInType">The plug-in type.</param>
    /// <param name="store">Optional shared plug-in settings store override.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Whether a row exists, whether it is active, and its deserialized settings.</returns>
    public static async Task<(bool Exists, bool IsActive, T? Settings)> ReadStoredAsync<T>(
        IPersistenceContextProvider contextProvider,
        Type plugInType,
        ISharedPlugInSettingsStore? store = null,
        CancellationToken cancellationToken = default)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(plugInType);
        var (exists, isActive, rawJson) = await ReadRawAsync(contextProvider, plugInType.GUID, store, cancellationToken).ConfigureAwait(false);
        if ((!exists || string.IsNullOrWhiteSpace(rawJson))
            && SharedPlugInSettingsCatalog.IsShared(plugInType.GUID)
            && HnmoSeasonInstance.IsStandaloneSharedHostEnabled())
        {
            var active = exists ? isActive : !typeof(IDisabledByDefault).IsAssignableFrom(plugInType);
            return (true, active, CreateDefault<T>(plugInType));
        }

        if (!exists)
        {
            return (false, false, null);
        }

        var settings = string.IsNullOrWhiteSpace(rawJson) ? null : Deserialize<T>(rawJson);
        return (true, isActive, settings);
    }

    /// <summary>
    /// Reads a plug-in's raw stored state (<c>Exists</c>, <c>IsActive</c>, <c>CustomConfiguration</c>),
    /// consulting <paramref name="store"/> (or <see cref="SharedPlugInSettingsRegistry.Current"/>) first for
    /// plug-ins in <see cref="SharedPlugInSettingsCatalog"/> and falling back to local <see cref="PlugInConfiguration"/>.
    /// </summary>
    /// <param name="contextProvider">Optional persistence context provider for local fallback.</param>
    /// <param name="pluginId">The plug-in type GUID.</param>
    /// <param name="store">Optional shared plug-in settings store override.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Whether a row exists, whether it is active, and its raw JSON payload.</returns>
    public static async Task<(bool Exists, bool IsActive, string? CustomConfiguration)> ReadRawAsync(
        IPersistenceContextProvider? contextProvider,
        Guid pluginId,
        ISharedPlugInSettingsStore? store = null,
        CancellationToken cancellationToken = default)
    {
        var effectiveStore = store ?? SharedPlugInSettingsRegistry.Current;
        if (effectiveStore is not null && SharedPlugInSettingsCatalog.IsShared(pluginId))
        {
            var sharedRow = await effectiveStore.GetAsync(pluginId, cancellationToken).ConfigureAwait(false);
            if (sharedRow is not null)
            {
                if (HNMO.GameLogic.PlugIns.ClassicRules.Active
                    && pluginId == typeof(HNMO.GameLogic.PlugIns.Vip.VipPlugIn).GUID
                    && contextProvider is not null)
                {
                    using var localContext = contextProvider.CreateNewTypedContext(typeof(PlugInConfiguration), false);
                    var localRow = localContext is null
                        ? null
                        : (await localContext.GetAsync<PlugInConfiguration>(cancellationToken).ConfigureAwait(false)).FirstOrDefault(c => c.TypeId == pluginId);
                    if (!sharedRow.IsSavedByHost && localRow is not null)
                    {
                        return (true, localRow.IsActive, localRow.CustomConfiguration);
                    }

                    var merged = HNMO.GameLogic.PlugIns.ClassicOptInMigration.PreserveLocalClassicOptInIfSharedUnmigrated(sharedRow.CustomConfiguration, localRow?.CustomConfiguration);
                    return (true, sharedRow.IsActive, merged);
                }

                return (true, sharedRow.IsActive, sharedRow.CustomConfiguration);
            }
        }

        if (contextProvider is null)
        {
            return (false, false, null);
        }

        using var context = contextProvider.CreateNewTypedContext(typeof(PlugInConfiguration), false);
        if (context is null)
        {
            return (false, false, null);
        }

        var configurations = await context.GetAsync<PlugInConfiguration>(cancellationToken).ConfigureAwait(false);
        var configuration = configurations.FirstOrDefault(c => c.TypeId == pluginId);
        return configuration is null
            ? (false, false, null)
            : (true, configuration.IsActive, configuration.CustomConfiguration);
    }

    /// <summary>
    /// Upserts a plug-in setting record into <paramref name="store"/> (or
    /// <see cref="SharedPlugInSettingsRegistry.Current"/>) when <paramref name="pluginId"/> belongs to
    /// <see cref="SharedPlugInSettingsCatalog"/> and an effective store is configured.
    /// </summary>
    /// <param name="pluginId">The plug-in type GUID.</param>
    /// <param name="isActive">Whether the plug-in is active.</param>
    /// <param name="customConfig">The serialized custom configuration payload.</param>
    /// <param name="store">Optional shared plug-in settings store override.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task representing the asynchronous operation.</returns>
    public static async Task UpsertIfSharedAsync(
        Guid pluginId,
        bool isActive,
        string? customConfig,
        ISharedPlugInSettingsStore? store = null,
        CancellationToken cancellationToken = default)
    {
        var effectiveStore = store ?? SharedPlugInSettingsRegistry.Current;
        if (effectiveStore is null || !SharedPlugInSettingsCatalog.IsShared(pluginId))
        {
            return;
        }

        await effectiveStore.UpsertAsync(
            new SharedPlugInSettingRecord(pluginId, isActive, customConfig, DateTime.UtcNow),
            cancellationToken).ConfigureAwait(false);
    }

    private static T? CreateDefault<T>(Type plugInType)
        where T : class
        => typeof(ISupportDefaultCustomConfiguration).IsAssignableFrom(plugInType)
            ? (Activator.CreateInstance(plugInType) as ISupportDefaultCustomConfiguration)?.CreateDefaultConfig() as T
            : null;

    private static T? Deserialize<T>(string json)
        where T : class
        => JsonSerializer.Deserialize<T>(WithoutReferences(JsonNode.Parse(json)), SerializerOptions);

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
