// <copyright file="SignedFeaturePolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Integrity;

using HNMO.Security.Core;

/// <summary>
/// Convenience facade in <c>HNMO.Integrity</c> verifying a Hub <c>featurePolicy</c> against the embedded Hub licence key (<c>licence-pub.pem</c>).
/// </summary>
public static class SignedFeaturePolicy
{
    /// <summary>Verifies <paramref name="policyJson"/> using the embedded Hub licence public key and local machine identity.</summary>
    /// <param name="policyJson">Raw UTF-8 JSON bytes of the <c>featurePolicy</c> envelope.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <param name="persistedRevision">Highest previously stored monotonic revision (<c>0</c> if none).</param>
    /// <param name="machineId">Optional override for current machine id (defaults to <see cref="PlayerLicense.MachineId"/>).</param>
    /// <param name="legacyMachineId">Optional override for legacy machine id (defaults to <see cref="PlayerLicense.LegacyMachineId"/>).</param>
    /// <returns>Fail-closed validation result.</returns>
    public static FeaturePolicyValidationResult VerifyWithEmbeddedLicenceKey(
        ReadOnlySpan<byte> policyJson,
        DateTimeOffset nowUtc,
        long persistedRevision = 0,
        string? machineId = null,
        string? legacyMachineId = null)
    {
        var licenceKey = IntegrityVerifier.LoadEmbeddedLicenceKeyPem();
        if (licenceKey is null)
        {
            return new FeaturePolicyValidationResult(FeaturePolicyStatus.InvalidSignature, false, "No embedded Hub licence public key was found.");
        }

        return FeaturePolicyVerifier.Verify(
            policyJson,
            licenceKey,
            machineId ?? PlayerLicense.MachineId,
            nowUtc,
            persistedRevision,
            legacyMachineId ?? PlayerLicense.LegacyMachineId);
    }
}
