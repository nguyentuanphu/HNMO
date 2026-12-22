// <copyright file="ItemStacking.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>The rule for moving a stack of items onto another one of the same kind.</summary>
public static class ItemStacking
{
    /// <summary>Moves a stack onto another one.</summary>
    /// <param name="source">The size of the moved stack.</param>
    /// <param name="target">The size of the other stack.</param>
    /// <param name="maximum">The largest size of a stack. Items which can't be stacked have 1.</param>
    /// <param name="hasOpenBackup">If set to <c>true</c>, a copy of the inventory is kept for a trade or a mix, and no stack can disappear.</param>
    /// <returns>What happened and the new sizes.</returns>
    /// <remarks>Assumption: with such a copy, a stack which would fit completely stays where it is.</remarks>
    public static StackResult Merge(int source, int target, int maximum, bool hasOpenBackup)
    {
        if (maximum <= 1 || target >= maximum)
        {
            return new(StackKind.None, source, target);
        }

        var total = source + target;
        if (total > maximum)
        {
            return new(StackKind.Partial, total - maximum, maximum);
        }

        return hasOpenBackup ? new(StackKind.None, source, target) : new(StackKind.Full, 0, total);
    }
}
