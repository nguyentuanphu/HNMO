// <copyright file="IInitializeDuelPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Duel;

/// <summary>Prepares the client for a duel.</summary>
public interface IInitializeDuelPlugIn : IViewPlugIn
{
    /// <summary>Prepares the client for a duel.</summary>
    /// <param name="duelRoom">The room.</param>
    /// <returns>The task.</returns>
    ValueTask InitializeDuelAsync(DuelRoom duelRoom);
}
