// <copyright file="ViewExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views;

/// <summary>
/// Gives the numbers by which a client knows objects.
/// </summary>
public static class ViewExtensions
{
    /// <summary>The number by which every player sees the own character. No other object ever gets it.</summary>
    public const ushort ConstantPlayerId = 0x0200;

    /// <summary>Gets the number of an object as a player sees it.</summary>
    /// <param name="identifiable">The object, if there is one.</param>
    /// <param name="playerOfView">The player who sees it.</param>
    /// <returns><see cref="ConstantPlayerId"/> for the player itself, and 0 if there is no object.</returns>
    public static ushort GetId(this IIdentifiable? identifiable, IIdentifiable playerOfView)
        => ReferenceEquals(identifiable, playerOfView) ? ConstantPlayerId : identifiable?.Id ?? 0;
}
