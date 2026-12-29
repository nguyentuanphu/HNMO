// <copyright file="ConfigurationWriteTools.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Mcp;

using System.Threading;
using HNMO.Web.AdminPanel.Operations;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

/// <summary>MCP write tools backed by <see cref="ConfigurationWriteOperations"/>, <see cref="ContentActivationOperations"/>, <see cref="ConfigurationTaskOperations"/>, <see cref="CharacterWriteOperations"/>, and <see cref="PluginOperations"/> (§2.4.2).</summary>
[McpServerToolType]
public sealed class ConfigurationWriteTools(
    ConfigurationWriteOperations configOps,
    ContentActivationOperations contentOps,
    ConfigurationTaskOperations taskOps,
    CharacterWriteOperations characterOps,
    PluginOperations pluginOps,
    ILogger<ConfigurationWriteTools> logger)
{
    /// <summary>Updates global normal and master experience rates (<c>Administrator</c>).</summary>
    /// <param name="experienceRate">The normal experience rate.</param>
    /// <param name="masterExperienceRate">The master experience rate.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(ConfigurationWriteOperations), nameof(ConfigurationWriteOperations.SetRatesAsync))]
    [McpServerTool(Name = "rates_set")]
    public Task<CallToolResult> RatesSetAsync(float experienceRate, float masterExperienceRate, CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireFiniteNonNegative(experienceRate, nameof(experienceRate));
                AdminToolValidation.RequireFiniteNonNegative(masterExperienceRate, nameof(masterExperienceRate));
                return configOps.SetRatesAsync(experienceRate, masterExperienceRate, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Activates or deactivates content definitions by identifier (<c>Administrator</c>).</summary>
    /// <param name="activateIds">Identifiers to activate.</param>
    /// <param name="deactivateIds">Identifiers to deactivate.</param>
    /// <param name="apply"><c>false</c> returns a preview; <c>true</c> applies with <paramref name="confirmationToken"/>.</param>
    /// <param name="confirmationToken">Single-use confirmation token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(ContentActivationOperations), nameof(ContentActivationOperations.SetActiveAsync))]
    [McpServerTool(Name = "content_set_active")]
    public Task<CallToolResult> ContentSetActiveAsync(
        IReadOnlyList<Guid>? activateIds = null,
        IReadOnlyList<Guid>? deactivateIds = null,
        bool apply = false,
        string? confirmationToken = null,
        CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.OptionalGuidList(activateIds, nameof(activateIds));
                AdminToolValidation.OptionalGuidList(deactivateIds, nameof(deactivateIds));
                AdminToolValidation.OptionalText(confirmationToken, nameof(confirmationToken), AdminToolValidation.MaxIdentifierLength);
                return contentOps.SetActiveAsync(activateIds, deactivateIds, apply, confirmationToken, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Restricts content definitions to a target <c>GameVersion</c> (<c>Administrator</c>).</summary>
    /// <param name="target">Target game version name.</param>
    /// <param name="apply"><c>false</c> returns a preview; <c>true</c> applies with <paramref name="confirmationToken"/>.</param>
    /// <param name="confirmationToken">Single-use confirmation token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(ContentActivationOperations), nameof(ContentActivationOperations.RestrictToGameVersionAsync))]
    [McpServerTool(Name = "content_restrict_to_version")]
    public Task<CallToolResult> ContentRestrictToVersionAsync(
        string target,
        bool apply = false,
        string? confirmationToken = null,
        CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(target, nameof(target));
                AdminToolValidation.OptionalText(confirmationToken, nameof(confirmationToken), AdminToolValidation.MaxIdentifierLength);
                return contentOps.RestrictToGameVersionAsync(target, apply, confirmationToken, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Updates a monster spawn definition with validation and audit logging (<c>Administrator</c>).</summary>
    /// <param name="spawnId">Spawn identifier from <c>spawns_list</c>.</param>
    /// <param name="patch">JSON merge patch.</param>
    /// <param name="apply"><c>false</c> returns a preview; <c>true</c> applies with <paramref name="confirmationToken"/>.</param>
    /// <param name="confirmationToken">Single-use confirmation token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(ConfigurationTaskOperations), nameof(ConfigurationTaskOperations.SpawnsUpdateAsync))]
    [McpServerTool(Name = "spawns_update")]
    public Task<CallToolResult> SpawnsUpdateAsync(
        Guid spawnId,
        string patch,
        bool apply = false,
        string? confirmationToken = null,
        CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireGuid(spawnId, nameof(spawnId));
                AdminToolValidation.RequireText(patch, nameof(patch), AdminToolValidation.MaxJsonLength);
                AdminToolValidation.OptionalText(confirmationToken, nameof(confirmationToken), AdminToolValidation.MaxIdentifierLength);
                return taskOps.SpawnsUpdateAsync(spawnId, patch, apply, confirmationToken, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Updates a drop item group's chance and optionally appends an item (<c>Administrator</c>).</summary>
    /// <param name="groupId">Drop group identifier.</param>
    /// <param name="chance">Probability in <c>[0, 1]</c>.</param>
    /// <param name="addItemId">Optional item definition identifier to add.</param>
    /// <param name="apply"><c>false</c> returns a preview; <c>true</c> applies with <paramref name="confirmationToken"/>.</param>
    /// <param name="confirmationToken">Single-use confirmation token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(ConfigurationTaskOperations), nameof(ConfigurationTaskOperations.DropsUpdateAsync))]
    [McpServerTool(Name = "drops_update")]
    public Task<CallToolResult> DropsUpdateAsync(
        Guid groupId,
        double chance,
        Guid? addItemId = null,
        bool apply = false,
        string? confirmationToken = null,
        CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireGuid(groupId, nameof(groupId));
                AdminToolValidation.RequireProbability(chance, nameof(chance));
                if (addItemId is { } itemId)
                {
                    AdminToolValidation.RequireGuid(itemId, nameof(addItemId));
                }

                AdminToolValidation.OptionalText(confirmationToken, nameof(confirmationToken), AdminToolValidation.MaxIdentifierLength);
                return taskOps.DropsUpdateAsync(groupId, chance, addItemId, apply, confirmationToken, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Creates a configuration entity in a parent collection (<c>Administrator</c>).</summary>
    /// <param name="parentType">Parent type name.</param>
    /// <param name="parentId">Parent identifier.</param>
    /// <param name="collection">Collection property name.</param>
    /// <param name="values">Initial JSON values.</param>
    /// <param name="apply"><c>false</c> returns a preview; <c>true</c> applies with <paramref name="confirmationToken"/>.</param>
    /// <param name="confirmationToken">Single-use confirmation token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(ConfigurationWriteOperations), nameof(ConfigurationWriteOperations.CreateAsync))]
    [McpServerTool(Name = "config_create")]
    public Task<CallToolResult> ConfigCreateAsync(
        string parentType,
        Guid parentId,
        string collection,
        string values,
        bool apply = false,
        string? confirmationToken = null,
        CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(parentType, nameof(parentType));
                AdminToolValidation.RequireGuid(parentId, nameof(parentId));
                AdminToolValidation.RequireText(collection, nameof(collection));
                AdminToolValidation.RequireText(values, nameof(values), AdminToolValidation.MaxJsonLength);
                AdminToolValidation.OptionalText(confirmationToken, nameof(confirmationToken), AdminToolValidation.MaxIdentifierLength);
                return configOps.CreateAsync(parentType, parentId, collection, values, apply, confirmationToken, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Updates a configuration entity (<c>Administrator</c>).</summary>
    /// <param name="type">Entity type name.</param>
    /// <param name="id">Entity identifier.</param>
    /// <param name="patch">JSON merge patch.</param>
    /// <param name="apply"><c>false</c> returns a preview; <c>true</c> applies with <paramref name="confirmationToken"/>.</param>
    /// <param name="confirmationToken">Single-use confirmation token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(ConfigurationWriteOperations), nameof(ConfigurationWriteOperations.UpdateAsync))]
    [McpServerTool(Name = "config_update")]
    public Task<CallToolResult> ConfigUpdateAsync(
        string type,
        Guid id,
        string patch,
        bool apply = false,
        string? confirmationToken = null,
        CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(type, nameof(type));
                AdminToolValidation.RequireGuid(id, nameof(id));
                AdminToolValidation.RequireText(patch, nameof(patch), AdminToolValidation.MaxJsonLength);
                AdminToolValidation.OptionalText(confirmationToken, nameof(confirmationToken), AdminToolValidation.MaxIdentifierLength);
                return configOps.UpdateAsync(type, id, patch, apply, confirmationToken, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Deletes a configuration entity from a parent collection (<c>Administrator</c>).</summary>
    /// <param name="parentType">Parent type name.</param>
    /// <param name="parentId">Parent identifier.</param>
    /// <param name="collection">Collection property name.</param>
    /// <param name="id">Entity identifier.</param>
    /// <param name="apply"><c>false</c> returns a preview; <c>true</c> applies with <paramref name="confirmationToken"/>.</param>
    /// <param name="confirmationToken">Single-use confirmation token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(ConfigurationWriteOperations), nameof(ConfigurationWriteOperations.DeleteAsync))]
    [McpServerTool(Name = "config_delete")]
    public Task<CallToolResult> ConfigDeleteAsync(
        string parentType,
        Guid parentId,
        string collection,
        Guid id,
        bool apply = false,
        string? confirmationToken = null,
        CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(parentType, nameof(parentType));
                AdminToolValidation.RequireGuid(parentId, nameof(parentId));
                AdminToolValidation.RequireText(collection, nameof(collection));
                AdminToolValidation.RequireGuid(id, nameof(id));
                AdminToolValidation.OptionalText(confirmationToken, nameof(confirmationToken), AdminToolValidation.MaxIdentifierLength);
                return configOps.DeleteAsync(parentType, parentId, collection, id, apply, confirmationToken, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Adds an item to a character's inventory (<c>Operator</c>).</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="group">The item group.</param>
    /// <param name="number">The item number.</param>
    /// <param name="level">The item level.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(CharacterWriteOperations), nameof(CharacterWriteOperations.AddItemAsync))]
    [McpServerTool(Name = "characters_add_item")]
    public Task<CallToolResult> CharactersAddItemAsync(
        string characterName,
        byte group,
        short number,
        byte level = 0,
        CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(characterName, nameof(characterName));
                AdminToolValidation.RequireNonNegative(number, nameof(number));
                return characterOps.AddItemAsync(characterName, group, number, level, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Updates character fields using a JSON merge patch (<c>Operator</c>).</summary>
    /// <param name="characterName">The character name.</param>
    /// <param name="patch">The JSON merge patch.</param>
    /// <param name="apply"><c>false</c> returns a preview; <c>true</c> applies with <paramref name="confirmationToken"/>.</param>
    /// <param name="confirmationToken">Single-use confirmation token.</param>
    /// <param name="reason">Optional reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(CharacterWriteOperations), nameof(CharacterWriteOperations.UpdateAsync))]
    [McpServerTool(Name = "characters_update")]
    public Task<CallToolResult> CharactersUpdateAsync(
        string characterName,
        string patch,
        bool apply = false,
        string? confirmationToken = null,
        string? reason = null,
        CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireText(characterName, nameof(characterName));
                AdminToolValidation.RequireText(patch, nameof(patch), AdminToolValidation.MaxJsonLength);
                AdminToolValidation.OptionalText(confirmationToken, nameof(confirmationToken), AdminToolValidation.MaxIdentifierLength);
                AdminToolValidation.OptionalText(reason, nameof(reason));
                return characterOps.UpdateAsync(characterName, patch, apply, confirmationToken, reason, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Activates or deactivates a plug-in (<c>Administrator</c>).</summary>
    /// <param name="pluginId">The plug-in identifier.</param>
    /// <param name="active">Target active state.</param>
    /// <param name="apply"><c>false</c> returns a preview; <c>true</c> applies with <paramref name="confirmationToken"/>.</param>
    /// <param name="confirmationToken">Single-use confirmation token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(PluginOperations), nameof(PluginOperations.SetActiveConfirmedAsync))]
    [McpServerTool(Name = "plugins_set_active")]
    public Task<CallToolResult> PluginsSetActiveAsync(
        Guid pluginId,
        bool active,
        bool apply = false,
        string? confirmationToken = null,
        CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireGuid(pluginId, nameof(pluginId));
                AdminToolValidation.OptionalText(confirmationToken, nameof(confirmationToken), AdminToolValidation.MaxIdentifierLength);
                return pluginOps.SetActiveConfirmedAsync(pluginId, active, apply, confirmationToken, cancellationToken).AsTask();
            },
            logger);

    /// <summary>Updates a plug-in's custom configuration (<c>Administrator</c>).</summary>
    /// <param name="pluginId">The plug-in identifier.</param>
    /// <param name="patch">The JSON merge patch.</param>
    /// <param name="apply"><c>false</c> returns a preview; <c>true</c> applies with <paramref name="confirmationToken"/>.</param>
    /// <param name="confirmationToken">Single-use confirmation token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The MCP tool result.</returns>
    [ExposesOperation(typeof(PluginOperations), nameof(PluginOperations.UpdateConfigurationAsync))]
    [McpServerTool(Name = "plugins_update_configuration")]
    public Task<CallToolResult> PluginsUpdateConfigurationAsync(
        Guid pluginId,
        string patch,
        bool apply = false,
        string? confirmationToken = null,
        CancellationToken cancellationToken = default)
        => AdminToolExecution.RunAsync(
            () =>
            {
                AdminToolValidation.RequireGuid(pluginId, nameof(pluginId));
                AdminToolValidation.RequireText(patch, nameof(patch), AdminToolValidation.MaxJsonLength);
                AdminToolValidation.OptionalText(confirmationToken, nameof(confirmationToken), AdminToolValidation.MaxIdentifierLength);
                return pluginOps.UpdateConfigurationAsync(pluginId, patch, apply, confirmationToken, cancellationToken).AsTask();
            },
            logger);
}
