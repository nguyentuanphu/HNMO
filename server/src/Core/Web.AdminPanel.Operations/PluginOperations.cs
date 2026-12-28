// <copyright file="PluginOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.Persistence.AdminAuth;

/// <summary>Operations for listing/toggling plug-ins and executing plug-in admin operations (§2.4.2).</summary>
public sealed class PluginOperations(
    AdminOperationExecutor executor,
    PluginOperations.IPlugInCatalog? catalog = null)
{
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
}
