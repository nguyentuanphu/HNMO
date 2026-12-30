// <copyright file="HostCapabilityLeaseGate.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

using HNMO.GameLogic.Seasons;
using HNMO.Interfaces;

/// <summary>Optional opt-in gate invoking <see cref="IGameContext.CapabilityLeaseVerifier"/> scoped to the realm's canonical season key.</summary>
public static class HostCapabilityLeaseGate
{
    /// <summary>Evaluates a signed capability lease against <paramref name="context"/>, returning <c>null</c> when no verifier is configured (passthrough).</summary>
    /// <param name="context">The game context.</param>
    /// <param name="payload">Raw UTF-8 JSON lease payload bytes.</param>
    /// <param name="signature">Detached signature bytes.</param>
    /// <param name="expectedHostId">Expected host identifier (ordinal match).</param>
    /// <returns>The verification result, or <c>null</c> when disabled.</returns>
    public static CapabilityLeaseVerificationResult? Evaluate(
        IGameContext context,
        ReadOnlySpan<byte> payload,
        ReadOnlySpan<byte> signature,
        string expectedHostId)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.CapabilityLeaseVerifier is not { } verifier)
        {
            return null;
        }

        var realmKey = SeasonRegistry.ToFeatureSeasonKey(context.Realm);
        return verifier.Verify(payload, signature, expectedHostId, realmKey);
    }

    /// <summary>Returns whether a capability lease is allowed for <paramref name="context"/> (<c>true</c> when no verifier is configured).</summary>
    /// <param name="context">The game context.</param>
    /// <param name="payload">Raw UTF-8 JSON lease payload bytes.</param>
    /// <param name="signature">Detached signature bytes.</param>
    /// <param name="expectedHostId">Expected host identifier (ordinal match).</param>
    /// <returns><c>true</c> if disabled or verified valid; otherwise, <c>false</c>.</returns>
    public static bool IsAllowed(
        IGameContext context,
        ReadOnlySpan<byte> payload,
        ReadOnlySpan<byte> signature,
        string expectedHostId)
        => Evaluate(context, payload, signature, expectedHostId) is not { } result
            || result.Status == CapabilityLeaseVerificationStatus.Valid;
}
