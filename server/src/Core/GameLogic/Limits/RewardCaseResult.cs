// <copyright file="RewardCaseResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

/// <summary>What has become of an item for the case for rewards.</summary>
public enum RewardCaseResult
{
    /// <summary>There is no such case, or it's full.</summary>
    Refused,

    /// <summary>The item is in the case.</summary>
    Added,

    /// <summary>Nobody knows whether the item is in the case.</summary>
    Uncertain,
}
