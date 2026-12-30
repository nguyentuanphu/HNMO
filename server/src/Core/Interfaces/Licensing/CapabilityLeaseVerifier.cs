// <copyright file="CapabilityLeaseVerifier.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;

/// <summary>Default fail-closed verifier for signed capability leases with bounded replay-nonce tracking.</summary>
public sealed class CapabilityLeaseVerifier : ICapabilityLeaseVerifier
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private readonly Func<ReadOnlyMemory<byte>, ReadOnlyMemory<byte>, bool> _signatureVerifier;
    private readonly TimeProvider _timeProvider;
    private readonly int _maximumTrackedNonces;
    private readonly Lock _syncRoot = new();
    private readonly Dictionary<NonceKey, TrackedLease> _usedNonces = [];

    /// <summary>Initializes a new instance of the <see cref="CapabilityLeaseVerifier"/> class.</summary>
    /// <param name="signatureVerifier">Delegate verifying <c>(payload, signature)</c> bytes (for example Ed25519).</param>
    /// <param name="timeProvider">Optional UTC clock (defaults to <see cref="TimeProvider.System"/>).</param>
    /// <param name="maximumTrackedNonces">Maximum unexpired nonces retained for replay protection.</param>
    public CapabilityLeaseVerifier(
        Func<ReadOnlyMemory<byte>, ReadOnlyMemory<byte>, bool> signatureVerifier,
        TimeProvider? timeProvider = null,
        int maximumTrackedNonces = 4096)
    {
        ArgumentNullException.ThrowIfNull(signatureVerifier);
        ArgumentOutOfRangeException.ThrowIfLessThan(maximumTrackedNonces, 1);
        this._signatureVerifier = signatureVerifier;
        this._timeProvider = timeProvider ?? TimeProvider.System;
        this._maximumTrackedNonces = maximumTrackedNonces;
    }

    /// <inheritdoc />
    public CapabilityLeaseVerificationResult Verify(ReadOnlySpan<byte> payload, ReadOnlySpan<byte> signature, string expectedHostId, string requestedRealm)
    {
        if (payload.IsEmpty || signature.IsEmpty || string.IsNullOrWhiteSpace(expectedHostId) || string.IsNullOrWhiteSpace(requestedRealm))
        {
            return new CapabilityLeaseVerificationResult(CapabilityLeaseVerificationStatus.InvalidFormat, null, "Lease payload, signature, host, or realm is empty.");
        }

        if (!this._signatureVerifier(payload.ToArray(), signature.ToArray()))
        {
            return new CapabilityLeaseVerificationResult(CapabilityLeaseVerificationStatus.InvalidSignature, null, "Lease signature verification failed.");
        }

        CapabilityLeaseClaims? claims;
        try
        {
            claims = JsonSerializer.Deserialize<CapabilityLeaseClaims>(payload, JsonOptions);
        }
        catch (JsonException)
        {
            return new CapabilityLeaseVerificationResult(CapabilityLeaseVerificationStatus.InvalidFormat, null, "Lease payload is not valid JSON.");
        }

        if (claims is null
            || string.IsNullOrWhiteSpace(claims.HostId)
            || string.IsNullOrWhiteSpace(claims.PlanTier)
            || string.IsNullOrWhiteSpace(claims.Nonce)
            || claims.AllowedRealms is null
            || claims.ExpUtc == default)
        {
            return new CapabilityLeaseVerificationResult(CapabilityLeaseVerificationStatus.InvalidFormat, null, "Lease claims are incomplete.");
        }

        var nowUtc = this._timeProvider.GetUtcNow();
        if (claims.ExpUtc <= nowUtc)
        {
            return new CapabilityLeaseVerificationResult(CapabilityLeaseVerificationStatus.Expired, claims, "Lease has expired.");
        }

        if (!string.Equals(claims.HostId, expectedHostId, StringComparison.Ordinal))
        {
            return new CapabilityLeaseVerificationResult(CapabilityLeaseVerificationStatus.HostMismatch, claims, "Lease host does not match expected host.");
        }

        if (!claims.AllowedRealms.Any(r => string.Equals(r, requestedRealm, StringComparison.OrdinalIgnoreCase)))
        {
            return new CapabilityLeaseVerificationResult(CapabilityLeaseVerificationStatus.RealmNotAllowed, claims, "Requested realm is not permitted by this lease.");
        }

        var nonceKey = new NonceKey(
            claims.HostId.ToUpperInvariant(),
            requestedRealm.ToUpperInvariant(),
            claims.Nonce.ToUpperInvariant());
        var leaseDigest = ComputeLeaseDigest(payload, signature);

        lock (this._syncRoot)
        {
            this.PruneExpiredLocked(nowUtc);
            if (this._usedNonces.TryGetValue(nonceKey, out var existing))
            {
                return existing.Digest.AsSpan().SequenceEqual(leaseDigest)
                    ? new CapabilityLeaseVerificationResult(CapabilityLeaseVerificationStatus.Valid, claims, "Lease is valid.")
                    : new CapabilityLeaseVerificationResult(CapabilityLeaseVerificationStatus.ReplayedNonce, claims, "Lease nonce has already been used for a different lease.");
            }

            if (this._usedNonces.Count >= this._maximumTrackedNonces)
            {
                return new CapabilityLeaseVerificationResult(CapabilityLeaseVerificationStatus.ReplayedNonce, claims, "Replay nonce tracker capacity reached.");
            }

            this._usedNonces[nonceKey] = new TrackedLease(claims.ExpUtc, leaseDigest);
        }

        return new CapabilityLeaseVerificationResult(CapabilityLeaseVerificationStatus.Valid, claims, "Lease is valid.");
    }

    private static byte[] ComputeLeaseDigest(ReadOnlySpan<byte> payload, ReadOnlySpan<byte> signature)
    {
        using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        Span<byte> len = stackalloc byte[4];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(len, payload.Length);
        sha.AppendData(len);
        sha.AppendData(payload);
        System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(len, signature.Length);
        sha.AppendData(len);
        sha.AppendData(signature);
        return sha.GetHashAndReset();
    }

    private void PruneExpiredLocked(DateTimeOffset nowUtc)
    {
        if (this._usedNonces.Count == 0)
        {
            return;
        }

        List<NonceKey>? expired = null;
        foreach (var (nonceKey, tracked) in this._usedNonces)
        {
            if (tracked.ExpUtc <= nowUtc)
            {
                (expired ??= []).Add(nonceKey);
            }
        }

        if (expired is null)
        {
            return;
        }

        foreach (var nonceKey in expired)
        {
            this._usedNonces.Remove(nonceKey);
        }
    }

    private readonly record struct NonceKey(string HostId, string Realm, string Nonce);

    private readonly record struct TrackedLease(DateTimeOffset ExpUtc, byte[] Digest);
}
