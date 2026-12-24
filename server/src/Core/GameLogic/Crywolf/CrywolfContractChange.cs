// <copyright file="CrywolfContractChange.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

/// <summary>What has happened to the contract of an altar.</summary>
public enum CrywolfContractChange
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>It has become valid.</summary>
    Validated,

    /// <summary>It was broken off before it was valid.</summary>
    AttemptFailed,

    /// <summary>A valid one has ended.</summary>
    Lost,
}
