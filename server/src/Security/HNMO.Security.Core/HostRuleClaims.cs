// <copyright file="HostRuleClaims.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Security.Core;

/// <summary>The part of a signed policy which says what a host may use.</summary>
/// <param name="Offline">The switches for hosts without a linked account.</param>
/// <param name="Linked">The switches for hosts with a linked account.</param>
/// <param name="Host">The switches for the single host the policy was made for; they go first.</param>
public sealed record HostRuleClaims(HostSwitchClaims? Offline, HostSwitchClaims? Linked, HostSwitchClaims? Host);
