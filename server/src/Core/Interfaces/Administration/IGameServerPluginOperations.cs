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
    ValueTask<IReadOnlyList<AdminPluginOperationInfo>> GetAdminOperationsAsync(CancellationToken cancellationToken);

    /// <summary>Runs an operation which only reads.</summary>
    /// <param name="plugInId">The identifier of the plug-in.</param>
    /// <param name="name">The name of the operation.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result.</returns>
    ValueTask<JsonObject> ReadAdminOperationAsync(Guid plugInId, string name, string arguments, CancellationToken cancellationToken);

    /// <summary>Gets what an operation would do.</summary>
    /// <param name="plugInId">The identifier of the plug-in.</param>
    /// <param name="name">The name of the operation.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The preview.</returns>
    ValueTask<JsonObject> PreviewAdminOperationAsync(Guid plugInId, string name, string arguments, CancellationToken cancellationToken);

    /// <summary>Runs an operation after its preview.</summary>
    /// <param name="plugInId">The identifier of the plug-in.</param>
    /// <param name="name">The name of the operation.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="expectedPreview">The preview which was seen before.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result.</returns>
    ValueTask<JsonObject> ExecuteAdminOperationAsync(Guid plugInId, string name, string arguments, JsonObject expectedPreview, CancellationToken cancellationToken);
}
