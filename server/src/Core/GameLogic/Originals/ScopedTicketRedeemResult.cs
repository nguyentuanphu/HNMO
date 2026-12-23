// <copyright file="ScopedTicketRedeemResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions;

/// <summary>What came out when somebody used a ticket for one server.</summary>
/// <param name="LoginName">The login name; <c>null</c> if the ticket isn't valid.</param>
/// <param name="ErrorCode">What was wrong; <c>null</c> if the ticket is valid.</param>
public sealed record ScopedTicketRedeemResult(string? LoginName, string? ErrorCode)
{
    /// <summary>Gets a value indicating whether the ticket was valid.</summary>
    public bool IsSuccess => this.ErrorCode is null;
}
