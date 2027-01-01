// <copyright file="DuplicateItemDecision.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.AntiDupe;

/// <summary>Administrator decision recorded for a duplicate item case.</summary>
public enum DuplicateItemDecision
{
    /// <summary>No administrator decision has been made yet.</summary>
    None = 0,

    /// <summary>The currently known copies are allowed until more copies appear or another holder receives one.</summary>
    Allow = 1,

    /// <summary>The administrator chose to remove the duplicate copies.</summary>
    Remove = 2,
}
