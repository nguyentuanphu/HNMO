// <copyright file="IAdminOperationPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.Core.PlugIns;
using HNMO.Interfaces;

/// <summary>An operation for administrators of the running game. The key is its name.</summary>
[Guid("66D17990-86E4-4665-B91A-39905F54F168")]
[PlugInPoint("Admin Operations", "Operations which administrators can run in the running game.")]
public interface IAdminOperationPlugIn : IStrategyPlugIn<string>
{
    /// <summary>Gets the description of the operation.</summary>
    AdminPluginOperationInfo Operation { get; }

    /// <summary>Gets what the operation would do, without doing it.</summary>
    /// <param name="context">The running game.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The preview.</returns>
    ValueTask<JsonObject> PreviewAsync(IGameContext context, JsonObject arguments, CancellationToken cancellationToken);

    /// <summary>Runs the operation.</summary>
    /// <param name="context">The running game.</param>
    /// <param name="arguments">The arguments.</param>
    /// <param name="expectedPreview">The preview which was seen before; <c>null</c> if there was none.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result.</returns>
    /// <exception cref="ArgumentException">The preview isn't the same any more, or an argument isn't possible.</exception>
    ValueTask<JsonObject> ExecuteAsync(IGameContext context, JsonObject arguments, JsonObject? expectedPreview, CancellationToken cancellationToken);
}
