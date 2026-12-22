// <copyright file="AssetCommitStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

/// <summary>The result of an operation with jewels or items.</summary>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public enum AssetCommitStatus
{
    /// <summary>It is done.</summary>
    Committed,

    /// <summary>It was done before.</summary>
    AlreadyCommitted,

    /// <summary>Another operation has the same identifier.</summary>
    Conflict,

    /// <summary>It isn't possible.</summary>
    Refused,
}
