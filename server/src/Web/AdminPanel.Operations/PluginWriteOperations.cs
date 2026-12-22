// <copyright file="PluginWriteOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>Changes installed plugins with preview, audit and strict custom-field validation.</summary>
/// <param name="persistence">The persistence provider.</param>
/// <param name="configurations">The active configuration source.</param>
/// <param name="plugins">The installed plugin catalog.</param>
/// <param name="executor">The audit executor.</param>
/// <param name="confirmations">The confirmation coordinator.</param>
/// <param name="settings">The write policy.</param>
/// <param name="logger">Optional logger used for critical reconciliation diagnostics.</param>
public sealed class PluginWriteOperations(IPersistenceContextProvider persistence, IDataSource<GameConfiguration> configurations, PlugInManager plugins, AdminOperationExecutor executor, AdminChangeConfirmation confirmations, AdminWriteSettings settings, ILogger<PluginWriteOperations>? logger = null)
{
    /// <summary>Raised after an administrative change persists and invalidates a plug-in configuration.</summary>
    public static event Action<Guid>? PlugInConfigurationChanged;
    /// <summary>Previews or changes an installed plugin's active state.</summary>
    /// <param name="pluginId">The plugin type identifier from plugins_list.</param>
    /// <param name="active">The requested active state.</param>
    /// <param name="apply">Whether to apply the confirmed preview.</param>
    /// <param name="confirmationToken">The preview token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The preview or applied result.</returns>
    [AdminOperation(AdminRole.Administrator, ReadOnly = false)]
    public ValueTask<JsonObject> SetActiveAsync(Guid pluginId, bool active, bool apply, string? confirmationToken, CancellationToken cancellationToken)
        => this.ChangeAsync(pluginId, active, null, apply, confirmationToken, cancellationToken);

    /// <summary>Merge-patches safe scalar custom settings; secret fields, source and external assemblies are excluded.</summary>
    /// <param name="pluginId">The installed plugin type identifier.</param>
    /// <param name="patch">The JSON merge patch with exact custom configuration property names.</param>
    /// <param name="apply">Whether to apply the confirmed preview.</param>
    /// <param name="confirmationToken">The preview token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A safe diff or applied result, never the full custom configuration.</returns>
    [AdminOperation(AdminRole.Administrator, ReadOnly = false)]
    public ValueTask<JsonObject> UpdateConfigurationAsync(Guid pluginId, string patch, bool apply, string? confirmationToken, CancellationToken cancellationToken)
        => this.ChangeAsync(pluginId, null, patch, apply, confirmationToken, cancellationToken);

    /// <summary>Saves the panel's typed graphical custom editor without recording sensitive settings.</summary>
    /// <param name="pluginId">The installed plugin type identifier.</param>
    /// <param name="configuration">The typed editor model, including nested or sensitive fields.</param>
    /// <param name="serializedConfiguration">The editor's serialized configuration with its existing reference handling.</param>
    /// <param name="apply">Whether to apply the confirmed editor submission.</param>
    /// <param name="confirmationToken">The preview token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The safe preview or result, without custom field values.</returns>
    [AdminOperation(AdminRole.Administrator, ReadOnly = false)]
    [NotExposedToAgents("The graphical editor includes nested settings and credentials. Agents use plugins_update_configuration with a restricted scalar patch.")]
    public ValueTask<JsonObject> ReplaceFromPanelAsync(Guid pluginId, object configuration, string serializedConfiguration, bool apply, string? confirmationToken, CancellationToken cancellationToken)
    {
        var type = plugins.KnownPlugInTypes.SingleOrDefault(t => t.GUID == pluginId)?.GetCustomConfigurationType();
        if (type is null || !type.IsInstanceOfType(configuration))
        {
            throw new AdminOperationException("The editor model does not match the installed plugin.", AdminOperationErrorKind.InvalidInput);
        }

        if (serializedConfiguration.Length > settings.MaxPanelPluginConfigurationLength)
        {
            throw new AdminOperationException(
                $"The plugin settings have {serializedConfiguration.Length} characters, more than the limit of {settings.MaxPanelPluginConfigurationLength}. Raise AdminPanel:Mcp:MaxPanelPluginConfigurationLength to save them.",
                AdminOperationErrorKind.InvalidInput);
        }

        ConfigurationPatch.Validate(configuration);
        return this.ChangeAsync(pluginId, null, null, apply, confirmationToken, cancellationToken, panelConfiguration: serializedConfiguration);
    }

    /// <summary>Reverses a safe plugin diff under the same preview and state checks.</summary>
    /// <param name="entry">The durable audit entry to reverse.</param>
    /// <param name="apply">Whether to apply the confirmed preview.</param>
    /// <param name="token">The single-use confirmation token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    internal ValueTask<JsonObject> RevertFromAuditAsync(AdminAuditEntry entry, bool apply, string? token, CancellationToken cancellationToken)
    {
        var change = JsonNode.Parse(entry.ResultJson)?["change"] as JsonObject;
        if (change?["revertAvailable"]?.GetValue<bool>() is not true || change["before"] is not JsonObject before || !Guid.TryParse(change["pluginId"]?.GetValue<string>(), out var id)
            || change["afterStateFingerprint"]?.GetValue<string>() is not { } expected)
        {
            throw new AdminOperationException("The audit entry has no complete reversible plugin diff.");
        }

        var patch = before["settings"] is JsonObject fields ? fields.ToJsonString() : null;
        return this.ChangeAsync(id, patch is null ? before["active"]!.GetValue<bool>() : null, patch, apply, token, cancellationToken, "audit_revert", expected, entry.Id);
    }

    /// <summary>
    /// Gets the plug-ins whose settings hand out rewards (K3): the starter kit, missions, top-up milestones and the other
    /// mission-like rewards. Only the host or a delegate may change them.
    /// </summary>
    internal static IReadOnlySet<string> RewardPlugIns { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        "OnboardingPlugIn",
        "MissionsPlugIn",
        "TopUpMilestonesPlugIn",
        "GiftCodesPlugIn",
        "WorldBossesPlugIn",
        "TopRacesPlugIn",
        "LuckyNumberPlugIn",
        "MountChainPlugIn",
    };

    private static string Fingerprint(bool active, string? configuration)
        => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { active, configuration }))));

    private async ValueTask<JsonObject> ChangeAsync(Guid pluginId, bool? active, string? patch, bool apply, string? token, CancellationToken cancellationToken, string? operationOverride = null, string? expectedFingerprint = null, Guid? revertedAuditId = null, string? panelConfiguration = null)
    {
        var actor = await AdminChangeExecution.RequireAsync(executor, settings, AdminRoles.Administrator, cancellationToken).ConfigureAwait(false);
        if (panelConfiguration is not null && actor.Frontend != "panel")
        {
            throw new AdminOperationException("The graphical configuration editor requires an authenticated panel circuit.", AdminOperationErrorKind.Forbidden);
        }

        SharedPlugInSettingsAccess.EnsureWriteAllowed(pluginId, settings.HostMode);

        using var gate = apply ? await confirmations.Gate.LockAsync(cancellationToken).ConfigureAwait(false) : null;
        var pluginType = plugins.KnownPlugInTypes.FirstOrDefault(t => t.GUID == pluginId)
            ?? throw new AdminOperationException("Plugin not found in the installed plugin catalog.", AdminOperationErrorKind.InvalidInput);
        if (RewardPlugIns.Contains(pluginType.Name))
        {
            // K3 (owner decision): reward settings (starter kit, mission and milestone rewards) are changed by the host
            // or a delegate only, on every path (dedicated page, plug-in editor, MCP patch); the change is audited below.
            await executor.Gifts.RequireHostOrDelegateAsync(actor, $"change the reward settings of {pluginType.Name}").ConfigureAwait(false);
        }

        var isShared = SharedPlugInSettingsCatalog.IsShared(pluginId);
        var effectiveStore = isShared ? SharedPlugInSettingsRegistry.Current : null;
        var allowMissingLocalRow = isShared && settings.HostMode == HnmoHostMode.Shared && effectiveStore is not null;

        IContext? context = null;
        PlugInConfiguration? item = null;
        var hasGameConfig = false;
        try
        {
            Guid configId;
            try
            {
                configId = (await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).GetId();
                hasGameConfig = true;
            }
            catch (OwnerNotFoundException) when (allowMissingLocalRow)
            {
                configId = Guid.Empty;
            }
            catch (OwnerNotFoundException) when (settings.HostMode == HnmoHostMode.Shared)
            {
                throw new AdminOperationException("Each season has its own settings of this plugin. Open that season's admin panel.", AdminOperationErrorKind.InvalidInput);
            }

            if (hasGameConfig)
            {
                context = persistence.CreateNewContext();
                if (apply && context is IConfigurationEditContext editContext)
                {
                    await editContext.BeginConfigurationEditAsync(cancellationToken).ConfigureAwait(false);
                }

                var config = await context.GetByIdAsync<GameConfiguration>(configId, cancellationToken).ConfigureAwait(false);
                if (config is null)
                {
                    if (!allowMissingLocalRow)
                    {
                        throw new AdminOperationException("The active configuration could not be loaded.");
                    }

                    hasGameConfig = false;
                }
                else
                {
                    var matches = config.PlugInConfigurations.Where(p => p.TypeId == pluginId).ToArray();
                    if (matches.Length > 1 || (matches.Length == 0 && !allowMissingLocalRow))
                    {
                        throw new AdminOperationException("Expected one installed plugin configuration. Initialize the plugin in the panel first.");
                    }

                    item = matches.Length == 1 ? matches[0] : null;
                }
            }

            var currentIsActive = !typeof(IDisabledByDefault).IsAssignableFrom(pluginType);
            string? currentConfiguration = null;
            if (effectiveStore is not null)
            {
                var sharedRow = await effectiveStore.GetAsync(pluginId, cancellationToken).ConfigureAwait(false);
                if (sharedRow is not null)
                {
                    currentIsActive = sharedRow.IsActive;
                    currentConfiguration = sharedRow.CustomConfiguration;
                }
                else if (item is not null)
                {
                    currentIsActive = item.IsActive;
                    currentConfiguration = item.CustomConfiguration;
                }
                else if (!hasGameConfig
                    && await SharedPlugInSettingsAccess.ReadRawAsync(persistence, pluginId, effectiveStore, cancellationToken).ConfigureAwait(false) is { Exists: true } old)
                {
                    // The Shared Host's settings from before the seasons got databases of their own: they stay in use until
                    // they are saved here for the first time, so that save has to start from them.
                    currentIsActive = old.IsActive;
                    currentConfiguration = old.CustomConfiguration;
                }
            }
            else if (item is not null)
            {
                currentIsActive = item.IsActive;
                currentConfiguration = item.CustomConfiguration;
            }

            string? newJson = panelConfiguration;
            var before = new JsonObject { ["active"] = currentIsActive };
            var after = new JsonObject { ["active"] = active ?? currentIsActive };
            var stringChange = false;
            if (patch is not null)
            {
                var type = pluginType.GetCustomConfigurationType()
                    ?? throw new AdminOperationException("This plugin has no custom configuration.", AdminOperationErrorKind.InvalidInput);
                var requested = ConfigurationPatch.Parse(patch);
                if (requested.Any(p => ConfigurationPatch.Fields(type, pluginSettings: true).All(f => f.Name != p.Key || !ConfigurationPatch.IsScalar(f.PropertyType))))
                {
                    throw new AdminOperationException("Only non-secret scalar plugin settings are supported. Use the panel for nested or sensitive configuration.", AdminOperationErrorKind.InvalidInput);
                }

                JsonObject current;
                object customConfiguration;
                try
                {
                    var currentHolder = new PlugInConfiguration
                    {
                        TypeId = pluginId,
                        IsActive = currentIsActive,
                        CustomConfiguration = currentConfiguration,
                    };
                    customConfiguration = currentHolder.GetConfiguration(type, plugins.CustomConfigReferenceHandler) ?? Activator.CreateInstance(type)!;
                    current = currentConfiguration is null ? JsonSerializer.SerializeToNode(customConfiguration, type, ConfigurationPatch.Options) as JsonObject ?? new JsonObject()
                        : JsonNode.Parse(currentConfiguration) as JsonObject ?? throw new JsonException();
                }
                catch (Exception ex) when (ex is JsonException or FormatException or KeyNotFoundException)
                {
                    throw new AdminOperationException("The existing custom configuration is invalid. Repair it in the panel first.");
                }

                var values = await ConfigurationPatch.ConvertAsync(type, requested, context, cancellationToken, pluginSettings: true).ConfigureAwait(false);
                var changedBefore = new JsonObject();
                var changedAfter = new JsonObject();
                foreach (var (property, value) in values)
                {
                    if (property.PropertyType == typeof(string))
                    {
                        // Even unmarked third-party strings may contain credentials. Never expose or retain their values.
                        stringChange = true;
                        changedBefore[property.Name] = new JsonObject { ["hidden"] = true };
                        changedAfter[property.Name] = new JsonObject { ["changed"] = true };
                    }
                    else
                    {
                        changedBefore[property.Name] = current.ContainsKey(property.Name) ? current[property.Name]?.DeepClone()
                            : JsonSerializer.SerializeToNode(property.GetValue(customConfiguration), property.PropertyType, ConfigurationPatch.Options);
                        changedAfter[property.Name] = JsonSerializer.SerializeToNode(value, property.PropertyType, ConfigurationPatch.Options);
                    }

                    current[property.Name] = JsonSerializer.SerializeToNode(value, property.PropertyType, ConfigurationPatch.Options);
                }

                try
                {
                    var proposed = new PlugInConfiguration { CustomConfiguration = current.ToJsonString() };
                    ConfigurationPatch.Validate(proposed.GetConfiguration(type, plugins.CustomConfigReferenceHandler) ?? throw new JsonException());
                }
                catch (Exception ex) when (ex is JsonException or FormatException or KeyNotFoundException)
                {
                    throw new AdminOperationException("The proposed custom configuration does not match the plugin's configuration type.", AdminOperationErrorKind.InvalidInput);
                }

                before["settings"] = changedBefore;
                after["settings"] = changedAfter;
                newJson = current.ToJsonString();
            }

            // Bind all existing custom settings without exposing possibly secret values in a preview or audit.
            var fingerprint = Fingerprint(currentIsActive, currentConfiguration);
            if (expectedFingerprint is not null && expectedFingerprint != fingerprint)
            {
                throw new AdminOperationException("The plugin changed after the audited operation. Revert refused.");
            }

            var nextActive = active ?? currentIsActive;
            var nextConfiguration = patch is null && panelConfiguration is null ? currentConfiguration : newJson;
            var change = new JsonObject
            {
                ["kind"] = panelConfiguration is null ? "plugin" : "pluginPanel",
                ["revertAvailable"] = panelConfiguration is null && !stringChange, ["pluginId"] = pluginId.ToString(), ["before"] = before, ["after"] = after,
                ["stateFingerprint"] = fingerprint, ["afterStateFingerprint"] = Fingerprint(nextActive, nextConfiguration),
            };
            return await AdminChangeExecution.RunAsync(
                executor,
                confirmations,
                actor,
                AdminRoles.Administrator,
                operationOverride ?? (patch is null && panelConfiguration is null ? "plugins_set_active" : "plugins_update_configuration"),
                new { pluginId, active, patchFingerprint = patch is null ? null : Fingerprint(false, patch), revertedAuditId },
                change,
                apply,
                token,
                async () =>
                {
                    var localCommitted = false;
                    if (item is not null && context is not null)
                    {
                        if (active is { } requestedActive)
                        {
                            item.IsActive = requestedActive;
                        }
                        else
                        {
                            item.CustomConfiguration = newJson;
                        }

                        await AdminChangeExecution.SaveAsync(context, cancellationToken).ConfigureAwait(false);
                        localCommitted = true;
                        await configurations.InvalidateAsync().ConfigureAwait(false);
                    }
                    else if (hasGameConfig)
                    {
                        await configurations.InvalidateAsync().ConfigureAwait(false);
                    }

                    try
                    {
                        await SharedPlugInSettingsAccess.UpsertIfSharedAsync(pluginId, nextActive, nextConfiguration, effectiveStore, cancellationToken).ConfigureAwait(false);
                    }
                    catch (Exception ex) when (localCommitted && ex is not OperationCanceledException)
                    {
                        (logger ?? NullLogger<PluginWriteOperations>.Instance).LogCritical(
                            ex,
                            "RECONCILIATION REQUIRED — PluginWriteOperations committed local PlugInConfiguration for {PluginId} (active={IsActive}) but failed upserting hnmo.shared_plugin_setting.",
                            pluginId,
                            nextActive);
                        throw;
                    }

                    PlugInConfigurationChanged?.Invoke(pluginId);
                },
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            context?.Dispose();
        }
    }
}
