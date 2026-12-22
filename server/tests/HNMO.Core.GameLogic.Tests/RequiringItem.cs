// <copyright file="RequiringItem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// An item with requirements, for tests.
/// </summary>
internal sealed record RequiringItem : IRequiringItem
{
    public int DropLevel { get; init; }

    public int Level { get; init; }

    public int OptionLevel { get; init; }

    public int BaseDurability { get; init; }

    public bool IsWearable { get; init; } = true;

    public bool IsTrainablePet { get; init; }

    public bool IsAncient { get; init; }

    public bool IsExcellent { get; init; }

    public IReadOnlyList<ItemRequirement> Requirements { get; init; } = [];

    public IReadOnlyList<RequirementReduction> RequirementReductions { get; init; } = [];
}
