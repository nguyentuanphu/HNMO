// <copyright file="IRequiringItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// An item with requirements.
/// </summary>
public interface IRequiringItem : IDurableItem
{
    /// <summary>Gets the drop level of this kind of item.</summary>
    int DropLevel { get; }

    /// <summary>Gets the level of the additional option; 0 if the item has none.</summary>
    int OptionLevel { get; }

    /// <summary>Gets the stored requirements of this kind of item.</summary>
    IReadOnlyList<ItemRequirement> Requirements { get; }

    /// <summary>
    /// Gets the options which lower requirements, in their order. An option counts even when it is inactive because
    /// the level of the item is too low.
    /// </summary>
    IReadOnlyList<RequirementReduction> RequirementReductions { get; }
}
