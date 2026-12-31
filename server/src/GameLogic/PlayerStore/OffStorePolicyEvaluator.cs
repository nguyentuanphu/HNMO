// <copyright file="OffStorePolicyEvaluator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerStore;

using System;
using System.Linq;

/// <summary>
/// Fail-closed policy evaluator and market tax calculator for <c>engagement:off-store</c>.
/// </summary>
public static class OffStorePolicyEvaluator
{
    /// <summary>Minimum allowed listing price.</summary>
    public const long MinPriceAmount = 1L;

    /// <summary>Maximum allowed listing price.</summary>
    public const long MaxPriceAmount = 2_000_000_000L;

    /// <summary>Minimum allowed market tax percentage.</summary>
    public const double MinTaxPercent = 0.0;

    /// <summary>Maximum allowed market tax percentage.</summary>
    public const double MaxTaxPercent = 15.0;

    /// <summary>
    /// Evaluates whether <c>engagement:off-store</c> is effectively enabled for <paramref name="realm"/> at <paramref name="nowUtc"/>.
    /// Fails closed whenever any Hub switch, B1 snapshot, host toggle, tax configuration, or realm check fails.
    /// </summary>
    /// <param name="policy">The policy to evaluate.</param>
    /// <param name="realm">The target realm.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <returns>The evaluation outcome.</returns>
    public static OffStorePolicyEvaluation Evaluate(OffStorePolicy? policy, OffStoreRealmId realm, DateTimeOffset nowUtc)
    {
        if (policy is null)
        {
            return new OffStorePolicyEvaluation(false, "policy_missing");
        }

        if (!policy.SafeZoneOnly || !policy.RequireServerSafeZoneTileCheck || !policy.ZeroRawIpInPublicListing || policy.ClassicDefaultEnabled)
        {
            return new OffStorePolicyEvaluation(false, "policy_invariant_violated");
        }

        var hub = policy.HubFeatureSwitch;
        if (!string.Equals(hub.FeatureId, OffStoreContractNames.FeatureId, StringComparison.Ordinal)
            || !string.Equals(hub.ParentPrefix, OffStoreContractNames.ParentPrefix, StringComparison.Ordinal)
            || !string.Equals(hub.PolicyDomain, OffStoreContractNames.PolicyDomain, StringComparison.Ordinal)
            || !string.Equals(hub.DefaultState, OffStoreContractNames.DefaultState, StringComparison.Ordinal)
            || !hub.FailClosed
            || hub.OfflineBypassAllowed)
        {
            return new OffStorePolicyEvaluation(false, "hub_switch_invariant_violated");
        }

        if (!hub.Enabled)
        {
            return new OffStorePolicyEvaluation(false, "hub_switch_disabled");
        }

        var snapshot = hub.B1PolicySnapshot;
        if (snapshot is null)
        {
            return new OffStorePolicyEvaluation(false, "b1_snapshot_missing");
        }

        if (!string.Equals(snapshot.PolicyDomain, OffStoreContractNames.PolicyDomain, StringComparison.Ordinal))
        {
            return new OffStorePolicyEvaluation(false, "b1_policy_domain_mismatch");
        }

        if (snapshot.PolicyStatus != OffStorePolicyStatus.Valid)
        {
            return new OffStorePolicyEvaluation(false, $"b1_policy_status_{snapshot.PolicyStatus}");
        }

        if (!snapshot.SignatureVerified)
        {
            return new OffStorePolicyEvaluation(false, "b1_signature_not_verified");
        }

        if (!snapshot.ExplicitlyEnabledByHub)
        {
            return new OffStorePolicyEvaluation(false, "b1_not_explicitly_enabled");
        }

        if (snapshot.BlockedByGlobalDisable || snapshot.BlockedByDisabledFeatures || snapshot.BlockedByParentPrefix)
        {
            return new OffStorePolicyEvaluation(false, "b1_blocked_by_hub_rule");
        }

        if (snapshot.ExpiresAtUtc <= nowUtc)
        {
            return new OffStorePolicyEvaluation(false, "b1_policy_expired");
        }

        var ttlDays = Math.Clamp(hub.MaxOfflinePolicyTtlDays, 1, 14);
        if (snapshot.ExpiresAtUtc - snapshot.IssuedAtUtc > TimeSpan.FromDays(ttlDays))
        {
            return new OffStorePolicyEvaluation(false, "b1_policy_ttl_exceeded");
        }

        var host = policy.HostToggle;
        if (!host.HostEnabled
            || !host.HideUiWhenHubOff
            || !host.PreserveLocalGameplayWhenOff
            || !string.Equals(host.GracefulDisableMode, OffStoreContractNames.GracefulDisableMode, StringComparison.Ordinal))
        {
            return new OffStorePolicyEvaluation(false, "host_toggle_disabled");
        }

        if (policy.MarketTaxPercent is not { } tax || double.IsNaN(tax) || double.IsInfinity(tax) || tax < MinTaxPercent || tax > MaxTaxPercent)
        {
            return new OffStorePolicyEvaluation(false, "market_tax_unconfigured_or_out_of_range");
        }

        if (policy.EnabledRealms is null || !policy.EnabledRealms.Contains(realm))
        {
            return new OffStorePolicyEvaluation(false, "realm_not_enabled");
        }

        return new OffStorePolicyEvaluation(true, null);
    }

    /// <summary>
    /// Computes the market tax and net seller proceeds using <c>floor-to-integer-seller-receives-remainder</c>.
    /// </summary>
    /// <param name="priceAmount">Gross listing price (1..2,000,000,000).</param>
    /// <param name="taxPercent">Tax percentage (0..15).</param>
    /// <returns>The computed <see cref="OffStoreTaxBreakdown"/>.</returns>
    public static OffStoreTaxBreakdown ComputeMarketTax(long priceAmount, double taxPercent)
    {
        if (priceAmount < MinPriceAmount || priceAmount > MaxPriceAmount)
        {
            throw new ArgumentOutOfRangeException(nameof(priceAmount), priceAmount, "Price must be between 1 and 2,000,000,000.");
        }

        if (double.IsNaN(taxPercent) || double.IsInfinity(taxPercent) || taxPercent < MinTaxPercent || taxPercent > MaxTaxPercent)
        {
            throw new ArgumentOutOfRangeException(nameof(taxPercent), taxPercent, "Market tax percent must be between 0 and 15.");
        }

        var rawTax = (long)Math.Floor(priceAmount * (taxPercent / 100.0));
        var taxAmount = Math.Clamp(rawTax, 0L, priceAmount);
        var sellerProceeds = priceAmount - taxAmount;
        return new OffStoreTaxBreakdown(priceAmount, taxPercent, taxAmount, sellerProceeds);
    }
}
