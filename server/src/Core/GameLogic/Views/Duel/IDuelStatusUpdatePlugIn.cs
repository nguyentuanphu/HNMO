// <copyright file="IDuelStatusUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Duel;

/// <summary>Shows in which rooms somebody fights.</summary>
public interface IDuelStatusUpdatePlugIn : IViewPlugIn
{
    /// <summary>Shows in which rooms somebody fights.</summary>
    /// <param name="duelRooms">The rooms; <c>null</c> for a free one.</param>
    /// <returns>The task.</returns>
    ValueTask UpdateStatusAsync(DuelRoom?[] duelRooms);
}
