// <copyright file="PluginReadOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Operations;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;

/// <summary>Read operations for configured plug-ins (§2.4.2).</summary>
public sealed class PluginReadOperations(
    AdminOperationExecutor executor,
    GameConfiguration? configuration = null)
{
    /// <summary>Lists configured plug-ins matching optional text filter (<c>Viewer</c>).</summary>
    /// <param name="text">Optional case-insensitive filter text.</param>
    /// <param name="offset">Zero-based offset.</param>
    /// <param name="limit">Page size (1..100).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The paginated plug-in list.</returns>
    public async ValueTask<object> ListAsync(
        string text = "",
        int offset = 0,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        await executor.RequireAsync(nameof(AdminRole.Viewer), cancellationToken).ConfigureAwait(false);
        if (offset < 0 || limit < 1 || limit > 100)
        {
            throw new AdminOperationException("Offset must be non-negative and limit must be in 1..100.", AdminOperationErrorKind.InvalidInput);
        }

        if (configuration is null)
        {
            return AdminReadResult.Page(Array.Empty<object>(), 0, offset, limit);
        }

        var matched = configuration.PlugInConfigurations
            .Where(p => string.IsNullOrEmpty(text)
                || p.TypeId.ToString().Contains(text, StringComparison.OrdinalIgnoreCase))
            .ToList();

        var page = matched.Skip(offset).Take(limit)
            .Select(p => (object)new
            {
                Id = (p as IIdentifiable)?.Id ?? Guid.Empty,
                p.TypeId,
                p.IsActive,
            })
            .ToList();

        return AdminReadResult.Page(page, matched.Count, offset, limit);
    }
}
