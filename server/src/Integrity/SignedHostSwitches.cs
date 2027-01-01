// <copyright file="SignedHostSwitches.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Nodes;
using HNMO.Security.Core;

/// <summary>
/// Reads the Hub's switches for the functions of a host from the saved signed policy. The signature and the computer are
/// checked, the end date isn't: a server which can't reach the Hub keeps the last switches it got.
/// </summary>
public static class SignedHostSwitches
{
    /// <summary>A time after every end date and before none, so that neither the end date nor the clock of the computer counts.</summary>
    private static readonly DateTimeOffset AnyTime = new(9000, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Reads the switches.</summary>
    /// <param name="policy">The saved policy of the Hub, or <c>null</c>.</param>
    /// <param name="machineId">The id of this computer.</param>
    /// <param name="legacyMachineId">The old id of this computer.</param>
    /// <param name="publicKeyPem">A replacement of the Hub's public key (tests).</param>
    /// <returns>The switches; <c>null</c> when there are none, or when the policy isn't the Hub's or is for another computer.</returns>
    public static HostRuleClaims? Read(JsonObject? policy, string machineId, string? legacyMachineId, byte[]? publicKeyPem = null)
    {
        if (policy is null)
        {
            return null;
        }

        var key = publicKeyPem is { Length: > 0 } ? publicKeyPem : IntegrityVerifier.LoadEmbeddedLicenceKeyPem() ?? [];
        var json = JsonSerializer.SerializeToUtf8Bytes(policy);
        return FeaturePolicyVerifier.Verify(json, key, machineId, AnyTime, legacyMachineId: legacyMachineId).Claims?.HostRules;
    }

    /// <summary>Works out the rules of a host with the Hub's switches.</summary>
    /// <param name="isLinked">Whether the folder is linked to a Google account.</param>
    /// <param name="noticeEndsUtc">When the notice time ends; <c>null</c> for a new server.</param>
    /// <param name="nowUtc">The time now.</param>
    /// <param name="switches">The Hub's switches, or <c>null</c>.</param>
    /// <returns>The rules.</returns>
    public static HostFeatureRules ToRules(bool isLinked, DateTimeOffset? noticeEndsUtc, DateTimeOffset nowUtc, HostRuleClaims? switches)
        => new(isLinked, noticeEndsUtc, nowUtc, Convert(isLinked ? switches?.Linked : switches?.Offline), Convert(switches?.Host));

    private static HostFeatureSwitches? Convert(HostSwitchClaims? claims)
        => claims is null ? null : new HostFeatureSwitches(claims.Features, claims.PlayerLimit, claims.BotLimit, claims.ReferralPlayers);
}
