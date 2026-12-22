// <copyright file="ConsumeOutcome.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Consumption;

/// <summary>What happened when an item was used.</summary>
public enum ConsumeOutcome
{
    /// <summary>It can't be used here. The item is kept, and nothing was drawn.</summary>
    Rejected,

    /// <summary>It was used up, but the roll failed.</summary>
    Failed,

    /// <summary>It was used up and did its work.</summary>
    Succeeded,
}
