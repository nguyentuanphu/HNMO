// <copyright file="PluginWriteOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.PlugIns;

/// <summary>Changes installed plugins with preview, audit and strict custom-field validation.</summary>
/// <param name="persistence">The persistence provider.</param>
/// <param name="configurations">The active configuration source.</param>
/// <param name="plugins">The installed plugin catalog.</param>
/// <param name="executor">The audit executor.</param>
/// <param name="confirmations">The confirmation coordinator.</param>
/// <param name="settings">The write policy.</param>
/// <param name="history">Remembers the last save of each admin page.</param>
public sealed class PluginWriteOperations(IPersistenceContextProvider persistence, IDataSource<GameConfiguration> configurations, PlugInManager plugins, AdminOperationExecutor executor, AdminChangeConfirmation confirmations, AdminWriteSettings settings, PanelSaveHistory? history = null)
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

    /// <summary>Works out what would change if plug-ins went back to the settings of a new installation. Writes nothing.</summary>
    /// <param name="pluginIds">The plug-ins.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The changes; empty when all of them have these settings already. Switches, secrets and file names stay as they are.</returns>
    [NotExposedToAgents("Holds the whole settings of a plug-in, secrets included, for the panel only.")]
    [AdminOperation(AdminRole.Administrator)]
    public async ValueTask<IReadOnlyList<PanelPlugInChange>> CompareWithDefaultsAsync(IReadOnlyCollection<Guid> pluginIds, CancellationToken cancellationToken)
    {
        var (game, rows) = await this.ReadSettingsAsync(cancellationToken).ConfigureAwait(false);
        var result = new List<PanelPlugInChange>();
        foreach (var id in pluginIds)
        {
            if (rows.SingleOrDefault(row => row.TypeId == id) is { } row
                && plugins.KnownPlugInTypes.FirstOrDefault(type => type.GUID == id) is { } plugInType
                && PlugInDefaults.Create(plugInType, game, row.CustomConfiguration, plugins.CustomConfigReferenceHandler) is { } defaults
                && !PlugInDefaults.IsSame(defaults, row.CustomConfiguration))
            {
                result.Add(new PanelPlugInChange(id, new PanelPlugInState(row.IsActive, row.CustomConfiguration), new PanelPlugInState(row.IsActive, defaults)));
            }
        }

        return result;
    }

    /// <summary>Gets the settings of a page for another season. Writes nothing.</summary>
    /// <param name="page">The route of the page.</param>
    /// <param name="season">This season.</param>
    /// <param name="pluginIds">The plug-ins of the page.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The settings, without secrets and file names.</returns>
    [NotExposedToAgents("Reads the whole settings of a plug-in for the panel only.")]
    [AdminOperation(AdminRole.Administrator)]
    public async ValueTask<SettingsCopy> CopySettingsAsync(string page, string season, IReadOnlyCollection<Guid> pluginIds, CancellationToken cancellationToken)
    {
        var (game, rows) = await this.ReadSettingsAsync(cancellationToken).ConfigureAwait(false);
        var settings = new Dictionary<Guid, string>();
        var things = new List<SettingsCopyThing>();
        foreach (var id in pluginIds)
        {
            if (rows.SingleOrDefault(row => row.TypeId == id) is { } row
                && plugins.KnownPlugInTypes.FirstOrDefault(type => type.GUID == id)?.GetCustomConfigurationType() is { } settingsType
                && SettingsCopier.Export(settingsType, row.CustomConfiguration) is { } plain)
            {
                settings[id] = plain.ToJsonString();
                things.AddRange(SettingsCopier.ThingsOf(plain, game));
            }
        }

        return new SettingsCopy(page, season, DateTime.UtcNow, settings, things.Distinct().ToList());
    }

    /// <summary>Works out what would change if this season took over copied settings. Writes nothing.</summary>
    /// <param name="copy">The copied settings.</param>
    /// <param name="pluginIds">The plug-ins of the page; others are never changed.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The changes, and what this season doesn't have. Switches, secrets and file names stay as they are.</returns>
    [NotExposedToAgents("Holds the whole settings of a plug-in, secrets included, for the panel only.")]
    [AdminOperation(AdminRole.Administrator)]
    public async ValueTask<SettingsCopyPreview> CompareWithCopyAsync(SettingsCopy copy, IReadOnlyCollection<Guid> pluginIds, CancellationToken cancellationToken)
    {
        var (game, rows) = await this.ReadSettingsAsync(cancellationToken).ConfigureAwait(false);
        var missing = SettingsCopier.MissingIn(copy.Things, game);
        var missingKeys = missing.Select(thing => (thing.Kind, thing.Group, thing.Number)).ToHashSet();
        var changes = new List<PanelPlugInChange>();
        foreach (var (id, settings) in copy.PlugIns.Where(entry => pluginIds.Contains(entry.Key)))
        {
            if (rows.SingleOrDefault(row => row.TypeId == id) is not { } row
                || plugins.KnownPlugInTypes.FirstOrDefault(type => type.GUID == id)?.GetCustomConfigurationType() is not { } settingsType)
            {
                continue;
            }

            try
            {
                var next = SettingsCopier.Import(settingsType, JsonNode.Parse(settings)!.AsObject(), row.CustomConfiguration, missingKeys, plugins.CustomConfigReferenceHandler);
                if (!PlugInDefaults.IsSame(next, row.CustomConfiguration))
                {
                    changes.Add(new PanelPlugInChange(id, new PanelPlugInState(row.IsActive, row.CustomConfiguration), new PanelPlugInState(row.IsActive, next)));
                }
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or NotSupportedException)
            {
                throw new AdminOperationException("This season can't read the copied settings.", AdminOperationErrorKind.InvalidInput, ex);
            }
        }

        return new SettingsCopyPreview(changes, missing);
    }

    /// <summary>
    /// Writes changes which were shown before, through the same permission checks and the same log as a normal save.
    /// All plug-ins are checked first; nothing is written when one of them isn't in the expected state any more.
    /// </summary>
    /// <param name="changes">The changes; their <see cref="PanelPlugInChange.Before"/> has to be the stored state.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    [NotExposedToAgents("Takes the whole settings of a plug-in, secrets included, from the panel only.")]
    [AdminOperation(AdminRole.Administrator, ReadOnly = false)]
    public async ValueTask ApplyPanelChangesAsync(IReadOnlyList<PanelPlugInChange> changes, CancellationToken cancellationToken)
    {
        await this.RequirePanelAsync(cancellationToken).ConfigureAwait(false);
        foreach (var change in changes)
        {
            await this.RestoreAsync(change, false, null, cancellationToken).ConfigureAwait(false);
        }

        foreach (var change in changes)
        {
            var preview = await this.RestoreAsync(change, false, null, cancellationToken).ConfigureAwait(false);
            await this.RestoreAsync(change, true, preview["confirmationToken"]?.GetValue<string>(), cancellationToken).ConfigureAwait(false);
        }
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

    private async ValueTask<(GameConfiguration Game, IReadOnlyList<PlugInConfiguration> Rows)> ReadSettingsAsync(CancellationToken cancellationToken)
    {
        await this.RequirePanelAsync(cancellationToken).ConfigureAwait(false);
        var game = await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        using var context = persistence.CreateNewTypedContext(typeof(PlugInConfiguration), false) ?? persistence.CreateNewContext();
        return (game, (await context.GetAsync<PlugInConfiguration>(cancellationToken).ConfigureAwait(false)).ToList());
    }

    private async ValueTask RequirePanelAsync(CancellationToken cancellationToken)
    {
        var actor = await AdminChangeExecution.RequireAsync(executor, settings, AdminRoles.Administrator, cancellationToken).ConfigureAwait(false);
        if (actor.Frontend != "panel")
        {
            throw new AdminOperationException("This needs an authenticated panel circuit.", AdminOperationErrorKind.Forbidden);
        }
    }

    private ValueTask<JsonObject> RestoreAsync(PanelPlugInChange change, bool apply, string? token, CancellationToken cancellationToken)
        => this.ChangeAsync(change.PluginId, null, null, apply, token, cancellationToken, expectedFingerprint: Fingerprint(change.Before.IsActive, change.Before.Settings), restored: change.After);

    private async ValueTask<JsonObject> ChangeAsync(Guid pluginId, bool? active, string? patch, bool apply, string? token, CancellationToken cancellationToken, string? operationOverride = null, string? expectedFingerprint = null, Guid? revertedAuditId = null, string? panelConfiguration = null, PanelPlugInState? restored = null)
    {
        var actor = await AdminChangeExecution.RequireAsync(executor, settings, AdminRoles.Administrator, cancellationToken).ConfigureAwait(false);
        if (panelConfiguration is not null && actor.Frontend != "panel")
        {
            throw new AdminOperationException("The graphical configuration editor requires an authenticated panel circuit.", AdminOperationErrorKind.Forbidden);
        }

        using var gate = apply ? await confirmations.Gate.LockAsync(cancellationToken).ConfigureAwait(false) : null;
        var pluginType = plugins.KnownPlugInTypes.FirstOrDefault(t => t.GUID == pluginId)
            ?? throw new AdminOperationException("Plugin not found in the installed plugin catalog.", AdminOperationErrorKind.InvalidInput);
        if (RewardPlugIns.Contains(pluginType.Name))
        {
            // K3 (owner decision): reward settings (starter kit, mission and milestone rewards) are changed by the host
            // or a delegate only, on every path (dedicated page, plug-in editor, MCP patch); the change is audited below.
            await executor.Gifts.RequireHostOrDelegateAsync(actor, $"change the reward settings of {pluginType.Name}").ConfigureAwait(false);
        }
        // Only the plug-in's own row is needed: loading the whole game configuration takes seconds, several times per save.
        using var context = patch is null && persistence.CreateNewTypedContext(typeof(PlugInConfiguration), false) is { } narrow
            ? narrow
            : persistence.CreateNewContext();
        if (apply && context is IConfigurationEditContext editContext)
        {
            await editContext.BeginConfigurationEditAsync(cancellationToken).ConfigureAwait(false);
        }

        PlugInConfiguration[] matches;
        if (patch is null)
        {
            matches = (await context.GetAsync<PlugInConfiguration>(cancellationToken).ConfigureAwait(false)).Where(p => p.TypeId == pluginId).ToArray();
        }
        else
        {
            var configId = (await configurations.GetOwnerAsync(cancellationToken: cancellationToken).ConfigureAwait(false)).GetId();
            var config = await context.GetByIdAsync<GameConfiguration>(configId, cancellationToken).ConfigureAwait(false)
                ?? throw new AdminOperationException("The active configuration could not be loaded.");
            matches = config.PlugInConfigurations.Where(p => p.TypeId == pluginId).ToArray();
        }

        if (matches.Length != 1)
        {
            throw new AdminOperationException("Expected one installed plugin configuration. Initialize the plugin in the panel first.");
        }

        var item = matches[0];
        var stored = new PanelPlugInState(item.IsActive, item.CustomConfiguration);
        string? newJson = restored is null ? panelConfiguration : restored.Settings;
        var before = new JsonObject { ["active"] = item.IsActive };
        var after = new JsonObject { ["active"] = restored?.IsActive ?? active ?? item.IsActive };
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
                customConfiguration = item.GetConfiguration(type, plugins.CustomConfigReferenceHandler) ?? Activator.CreateInstance(type)!;
                current = item.CustomConfiguration is null ? JsonSerializer.SerializeToNode(customConfiguration, type, ConfigurationPatch.Options) as JsonObject ?? new JsonObject()
                    : JsonNode.Parse(item.CustomConfiguration) as JsonObject ?? throw new JsonException();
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
        var fingerprint = Fingerprint(item.IsActive, item.CustomConfiguration);
        if (expectedFingerprint is not null && expectedFingerprint != fingerprint)
        {
            throw new AdminOperationException("The plugin changed after the audited operation. Revert refused.");
        }

        var change = new JsonObject
        {
            ["kind"] = panelConfiguration is null && restored is null ? "plugin" : "pluginPanel",
            ["revertAvailable"] = panelConfiguration is null && restored is null && !stringChange, ["pluginId"] = pluginId.ToString(), ["before"] = before, ["after"] = after,
            ["stateFingerprint"] = fingerprint, ["afterStateFingerprint"] = Fingerprint(restored?.IsActive ?? active ?? item.IsActive, patch is null && panelConfiguration is null && restored is null ? item.CustomConfiguration : newJson),
        };
        return await AdminChangeExecution.RunAsync(
            executor,
            confirmations,
            actor,
            AdminRoles.Administrator,
            operationOverride ?? (patch is null && panelConfiguration is null && restored is null ? "plugins_set_active" : "plugins_update_configuration"),
            new { pluginId, active, patchFingerprint = patch is null ? null : Fingerprint(false, patch), revertedAuditId },
            change,
            apply,
            token,
            async () =>
            {
                if (restored is not null)
                {
                    item.IsActive = restored.IsActive;
                    item.CustomConfiguration = restored.Settings;
                }
                else if (active is { } requestedActive)
                {
                    item.IsActive = requestedActive;
                }
                else
                {
                    item.CustomConfiguration = newJson;
                }

                await AdminChangeExecution.SaveAsync(context, cancellationToken).ConfigureAwait(false);
                history?.Record(pluginId, stored, new PanelPlugInState(item.IsActive, item.CustomConfiguration));
                await configurations.InvalidateAsync().ConfigureAwait(false);
                PlugInConfigurationChanged?.Invoke(pluginId);
            },
            cancellationToken).ConfigureAwait(false);
    }
}
