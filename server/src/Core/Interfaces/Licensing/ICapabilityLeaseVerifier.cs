// <copyright file="ICapabilityLeaseVerifier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>Verifies signed capability lease payloads using a pluggable signature verifier, clock, and replay guard.</summary>
public interface ICapabilityLeaseVerifier
{
    /// <summary>Verifies a signed capability lease for <paramref name="expectedHostId"/> and <paramref name="requestedRealm"/>.</summary>
    /// <param name="payload">Raw UTF-8 JSON lease payload bytes.</param>
    /// <param name="signature">Detached signature bytes over <paramref name="payload"/>.</param>
    /// <param name="expectedHostId">Expected host identifier (ordinal match).</param>
    /// <param name="requestedRealm">Requested realm key (case-insensitive match).</param>
    /// <returns>The <see cref="CapabilityLeaseVerificationResult"/>.</returns>
    CapabilityLeaseVerificationResult Verify(ReadOnlySpan<byte> payload, ReadOnlySpan<byte> signature, string expectedHostId, string requestedRealm);
}
