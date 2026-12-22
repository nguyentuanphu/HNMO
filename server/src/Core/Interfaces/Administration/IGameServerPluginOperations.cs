// <copyright file="IGameServerPluginOperations.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Text.Json.Nodes;
using System.Threading;

/// <summary>Offers the operations of plug-ins to administrators.</summary>
public interface IGameServerPluginOperations
{
    /// <summary>Gets the operations.</summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The operations.</returns>
    ValueTask<IReadOnlyList<AdminPluginOperationInfo>> GetPluginOperationsAsync(CancellationToken cancellationToken);

    /// <summary>Executes an operation.</summary>
    /// <param name="plugInId">The identifier of the plug-in.</param>
    /// <param name="operationName">The name of the operation.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="callerRole">The role of the caller.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result, if there is one.</returns>
    ValueTask<JsonNode?> ExecutePluginOperationAsync(Guid plugInId, string operationName, JsonObject? arguments, string callerRole, CancellationToken cancellationToken);
}
