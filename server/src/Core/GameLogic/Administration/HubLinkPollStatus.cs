// <copyright file="HubLinkPollStatus.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

/// <summary>Status returned when polling central Hub host-account linking.</summary>
public enum HubLinkPollStatus
{
    /// <summary>Link flow is still waiting for completion.</summary>
    Pending = 0,

    /// <summary>Terminal: host account is linked.</summary>
    Linked = 1,

    /// <summary>Terminal: link request was refused.</summary>
    Refused = 2,

    /// <summary>Terminal: link token expired.</summary>
    Expired = 3,

    /// <summary>Terminal: link request or token is invalid.</summary>
    Invalid = 4,

    /// <summary>Terminal: replay detected.</summary>
    Replay = 5,

    /// <summary>Terminal: link session not found.</summary>
    NotFound = 6,

    /// <summary>Terminal: error occurred during link check.</summary>
    Error = 7,
}
