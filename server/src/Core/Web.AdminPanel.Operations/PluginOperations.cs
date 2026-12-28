// <copyright file="PluginOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Text.Json.Nodes;
using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>Operations for listing/toggling plug-ins and executing plug-in admin operations (§2.4.2).</summary>
public sealed class PluginOperations(
    AdminOperationExecutor executor,
    PluginOperations.IPlugInCatalog? catalog = null,
    AdminChangeConfirmation? confirmations = null,
    AdminWriteSettings? writeSettings = null)
{
    private readonly AdminChangeConfirmation _confirmations = confirmations ?? new AdminChangeConfirmation();
    private readonly AdminWriteSettings _writeSettings = writeSettings ?? new AdminWriteSettings();

    /// <summary>Abstraction over plug-in listing and dynamic plug-in operations.</summary>
    public interface IPlugInCatalog
    {
        /// <summary>Lists configured plug-ins.</summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The plug-in summaries.</returns>
        Task<IReadOnlyList<object>> ListPlugInsAsync(CancellationToken cancellationToken);

        /// <summary>Sets active state for a plug-in.</summary>
        /// <param name="plugInId">The plug-in ID.</param>
        /// <param name="isActive">Whether active.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>true</c> if found.</returns>
        Task<bool> SetActiveAsync(Guid plugInId, bool isActive, CancellationToken cancellationToken);

        /// <summary>Lists exposed plug-in operations.</summary>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The operation descriptors.</returns>
        Task<IReadOnlyList<object>> ListOperationsAsync(CancellationToken cancellationToken);

        /// <summary>Executes a read-only plug-in operation.</summary>
        /// <param name="operationName">The operation name.</param>
        /// <param name="argumentsJson">Optional JSON arguments.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The operation result.</returns>
        Task<object?> ReadOperationAsync(string operationName, string? argumentsJson, CancellationToken cancellationToken);

        /// <summary>Executes a mutating plug-in operation.</summary>
        /// <param name="operationName">The operation name.</param>
        /// <param name="argumentsJson">Optional JSON arguments.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns>The operation result.</returns>
        Task<object?> ExecuteOperationAsync(string operationName, string? argumentsJson, CancellationToken cancellationToken);

        /// <summary>Updates a plug-in's custom configuration using a JSON patch.</summary>
        /// <param name="plugInId">The plug-in ID.</param>
        /// <param name="patch">The JSON merge patch.</param>
        /// <param name="cancellationToken">The cancellation token.</param>
        /// <returns><c>true</c> if found and updated.</returns>
        Task<bool> UpdateConfigurationAsync(Guid plugInId, string patch, CancellationToken cancellationToken)
            => Task.FromResult(false);
    }

    /// <summary>Lists configured plug-ins (<c>Viewer</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The paged envelope.</returns>
    public async ValueTask<object> ListPlugInsAsync(CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken).ConfigureAwait(false);
        var items = catalog is null ? [] : await catalog.ListPlugInsAsync(cancellationToken).ConfigureAwait(false);
        return AdminReadResult.Page(items, items.Count, 0, Math.Max(items.Count, 1));
    }

    /// <summary>Sets a plug-in's active flag (<c>Administrator</c>).</summary>
    /// <param name="plugInId">The plug-in ID.</param>
    /// <param name="isActive">The target active state.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The outcome payload.</returns>
    public ValueTask<object> SetActiveAsync(Guid plugInId, bool isActive, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object>(
            nameof(AdminRole.Administrator),
            "plugins_set_active",
            new { plugInId, isActive },
            async _ =>
            {
                if (catalog is null)
                {
                    throw new AdminOperationException("Plug-in catalog is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                if (!await catalog.SetActiveAsync(plugInId, isActive, cancellationToken).ConfigureAwait(false))
                {
                    throw new AdminResourceNotFoundException($"Plug-in '{plugInId}' was not found.", nameof(plugInId));
                }

                return new { plugInId, isActive };
            },
            cancellationToken);

    /// <summary>Lists plug-in operations (<c>Viewer</c>).</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The paged envelope.</returns>
    public async ValueTask<object> ListOperationsAsync(CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken).ConfigureAwait(false);
        var items = catalog is null ? [] : await catalog.ListOperationsAsync(cancellationToken).ConfigureAwait(false);
        return AdminReadResult.Page(items, items.Count, 0, Math.Max(items.Count, 1));
    }

    /// <summary>Reads a read-only plug-in operation (<c>Viewer</c>).</summary>
    /// <param name="operationName">The operation name.</param>
    /// <param name="argumentsJson">Optional JSON arguments.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The operation result.</returns>
    public async ValueTask<object?> ReadOperationAsync(string operationName, string? argumentsJson = null, CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(operationName))
        {
            throw new AdminOperationException("Operation name is required.", AdminOperationErrorKind.InvalidInput);
        }

        if (catalog is null)
        {
            throw new AdminOperationException("Plug-in catalog is unavailable.", AdminOperationErrorKind.Unavailable);
        }

        return await catalog.ReadOperationAsync(operationName, argumentsJson, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Executes a mutating plug-in operation (<c>Operator</c>).</summary>
    /// <param name="operationName">The operation name.</param>
    /// <param name="argumentsJson">Optional JSON arguments.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The operation result.</returns>
    public ValueTask<object?> ExecuteOperationAsync(string operationName, string? argumentsJson = null, CancellationToken cancellationToken = default)
        => executor.ExecuteAsync<object?>(
            nameof(AdminRole.Operator),
            "plugin_operations_execute",
            new { operationName, argumentsJson },
            async _ =>
            {
                if (string.IsNullOrWhiteSpace(operationName))
                {
                    throw new AdminOperationException("Operation name is required.", AdminOperationErrorKind.InvalidInput);
                }

                if (catalog is null)
                {
                    throw new AdminOperationException("Plug-in catalog is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                return await catalog.ExecuteOperationAsync(operationName, argumentsJson, cancellationToken).ConfigureAwait(false);
            },
            cancellationToken);

    /// <summary>Activates or deactivates a plug-in with two-phase confirmation (<c>Administrator</c>).</summary>
    /// <param name="pluginId">The plug-in identifier.</param>
    /// <param name="active">Target active state.</param>
    /// <param name="apply"><c>false</c> returns a preview; <c>true</c> applies with <paramref name="confirmationToken"/>.</param>
    /// <param name="confirmationToken">Single-use confirmation token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The preview or applied outcome JSON.</returns>
    public async ValueTask<JsonObject> SetActiveConfirmedAsync(
        Guid pluginId,
        bool active,
        bool apply = false,
        string? confirmationToken = null,
        CancellationToken cancellationToken = default)
    {
        var actor = await AdminChangeExecution.RequireAsync(executor, this._writeSettings, nameof(AdminRole.Administrator), cancellationToken).ConfigureAwait(false);
        var args = new { pluginId, active };
        var change = new JsonObject
        {
            ["pluginId"] = pluginId.ToString(),
            ["active"] = active,
        };

        if (!apply)
        {
            return this._confirmations.Preview(actor, "plugins_set_active", args, change);
        }

        return await AdminChangeExecution.RunAsync(
            executor,
            this._confirmations,
            actor,
            nameof(AdminRole.Administrator),
            "plugins_set_active",
            args,
            change,
            confirmationToken,
            async () =>
            {
                if (catalog is null)
                {
                    throw new AdminOperationException("Plug-in catalog is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                if (!await catalog.SetActiveAsync(pluginId, active, cancellationToken).ConfigureAwait(false))
                {
                    throw new AdminResourceNotFoundException($"Plug-in '{pluginId}' was not found.", nameof(pluginId));
                }
            },
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Updates a plug-in's custom configuration using a JSON merge patch (<c>Administrator</c>).</summary>
    /// <param name="pluginId">The plug-in identifier.</param>
    /// <param name="patch">The JSON merge patch.</param>
    /// <param name="apply"><c>false</c> returns a preview; <c>true</c> applies with <paramref name="confirmationToken"/>.</param>
    /// <param name="confirmationToken">Single-use confirmation token.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The preview or applied outcome JSON.</returns>
    public async ValueTask<JsonObject> UpdateConfigurationAsync(
        Guid pluginId,
        string patch,
        bool apply = false,
        string? confirmationToken = null,
        CancellationToken cancellationToken = default)
    {
        var actor = await AdminChangeExecution.RequireAsync(executor, this._writeSettings, nameof(AdminRole.Administrator), cancellationToken).ConfigureAwait(false);
        var patchNode = ConfigurationPatch.Parse(patch);
        var args = new { pluginId, patch };
        var change = new JsonObject
        {
            ["pluginId"] = pluginId.ToString(),
            ["patch"] = patchNode.DeepClone(),
        };

        if (!apply)
        {
            return this._confirmations.Preview(actor, "plugins_update_configuration", args, change);
        }

        return await AdminChangeExecution.RunAsync(
            executor,
            this._confirmations,
            actor,
            nameof(AdminRole.Administrator),
            "plugins_update_configuration",
            args,
            change,
            confirmationToken,
            async () =>
            {
                if (catalog is null)
                {
                    throw new AdminOperationException("Plug-in catalog is unavailable.", AdminOperationErrorKind.Unavailable);
                }

                if (!await catalog.UpdateConfigurationAsync(pluginId, patch, cancellationToken).ConfigureAwait(false))
                {
                    throw new AdminResourceNotFoundException($"Plug-in '{pluginId}' was not found.", nameof(pluginId));
                }
            },
            cancellationToken).ConfigureAwait(false);
    }
}
