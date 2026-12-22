// <copyright file="ViewExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Translates object numbers for the view of a player.
/// </summary>
public static class ViewExtensions
{
    /// <summary>The number under which every player sees their own character. No other object ever gets it.</summary>
    public const ushort ConstantPlayerId = 0x0200;

    /// <summary>Gets the number of an object as a player sees it.</summary>
    /// <param name="identifiable">The object.</param>
    /// <param name="viewer">The player who sees it.</param>
    /// <returns>The number, or 0 when there is no object.</returns>
    public static ushort GetId(this IIdentifiable? identifiable, IIdentifiable viewer)
    {
        return ReferenceEquals(identifiable, viewer) ? ConstantPlayerId : identifiable?.Id ?? 0;
    }
}
