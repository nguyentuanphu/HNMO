// <copyright file="AllianceCreationResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>The result of adding a guild to an alliance.</summary>
public enum AllianceCreationResult
{
    /// <summary>It failed.</summary>
    Failed,

    /// <summary>It succeeded.</summary>
    Success,

    /// <summary>The leading guild wasn't found.</summary>
    MasterGuildNotFound,

    /// <summary>The other guild wasn't found.</summary>
    TargetGuildNotFound,

    /// <summary>The other guild already is in an alliance.</summary>
    TargetGuildAlreadyInAlliance,

    /// <summary>The alliance has no space for another guild.</summary>
    MaximumAllianceSizeReached,

    /// <summary>The guild wasn't found in the context of the other guild.</summary>
    GuildNotFoundInTargetContext,

    /// <summary>There was an error.</summary>
    Error,
}
