// <copyright file="HubLicencePackage.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.Integrity;

/// <summary>A licence package of the HNMO developer's hub (<c>GET /api/licence-packages</c>).</summary>
/// <param name="Id">The package id.</param>
/// <param name="Kind">plan, trial or addon.</param>
/// <param name="NameEn">The name in English.</param>
/// <param name="NameVi">The name in Vietnamese.</param>
/// <param name="DescriptionEn">The description in English.</param>
/// <param name="DescriptionVi">The description in Vietnamese.</param>
/// <param name="MaxPlayers">The players at once it allows (plans and trials).</param>
/// <param name="AddPlayers">The players an add-on adds.</param>
/// <param name="Seasons">The seasons it plays (s6, s9, arena).</param>
/// <param name="Billing">month, year, lifetime or once.</param>
/// <param name="DurationDays">How long it lasts; null: for good.</param>
/// <param name="Prices">The prices by currency (vnd in whole đồng, aud and usd in cents).</param>
/// <param name="Highlight">Whether it is the suggested one.</param>
/// <param name="Order">Its place in the list.</param>
/// <param name="Addon">For an add-on: players, upgrade, move, second-machine (move and second-machine need the other
/// computer's id, upgrade the package to move up to; folders adds folders).</param>
/// <param name="AddFolders">The folders a folders add-on adds (0 for any other package).</param>
/// <param name="Features">Normalized feature or sub-feature identifiers unlocked or gated by this package.</param>
/// <param name="IsFeatureDisabled">Whether one or more linked features of this package are disabled/killed under current policy.</param>
public sealed record HubLicencePackage(
    string Id,
    string Kind,
    string NameEn,
    string NameVi,
    string DescriptionEn,
    string DescriptionVi,
    int MaxPlayers,
    int AddPlayers,
    IReadOnlyList<string> Seasons,
    string Billing,
    int? DurationDays,
    IReadOnlyDictionary<string, long> Prices,
    bool Highlight,
    int Order,
    string Addon = "",
    int AddFolders = 0,
    IReadOnlyList<string>? Features = null,
    bool IsFeatureDisabled = false)
{
    /// <summary>Returns all distinct canonical feature identifiers linked to this package.</summary>
    /// <returns>Canonical feature identifiers.</returns>
    public IReadOnlyList<string> GetEffectiveFeatures()
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (this.Features is not null)
        {
            foreach (var raw in this.Features)
            {
                var normalized = FeatureGateCatalog.NormalizeFeatureId(raw);
                if (normalized is not null && seen.Add(normalized))
                {
                    result.Add(normalized);
                }
            }
        }

        if (this.Addon.StartsWith("feature:", StringComparison.OrdinalIgnoreCase))
        {
            var normalized = FeatureGateCatalog.NormalizeFeatureId(this.Addon["feature:".Length..]);
            if (normalized is not null && seen.Add(normalized))
            {
                result.Add(normalized);
            }
        }

        return result;
    }

    /// <summary>Determines whether any linked feature on this package is blocked by <paramref name="policy"/> kill-switches or commercial gates.</summary>
    /// <param name="policy">Effective Hub feature policy.</param>
    /// <returns><see langword="true"/> when at least one linked feature is disallowed.</returns>
    public bool HasDisabledFeature(EffectiveFeaturePolicyState policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        foreach (var feature in this.GetEffectiveFeatures())
        {
            if (!policy.IsFeatureAllowed(feature))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Determines whether any linked feature on this add-on is explicitly killed in <paramref name="policyState"/>.</summary>
    /// <param name="policyState">The effective policy state.</param>
    /// <returns><see langword="true"/> if any linked feature (or its parent group) appears in <c>GlobalDisable</c> or <c>DisabledFeatures</c>.</returns>
    public bool HasKilledFeature(EffectiveFeaturePolicyState policyState)
    {
        ArgumentNullException.ThrowIfNull(policyState);
        foreach (var feature in this.GetEffectiveFeatures())
        {
            if (ContainsFeatureOrParent(policyState.GlobalDisable, feature)
                || ContainsFeatureOrParent(policyState.DisabledFeatures, feature))
            {
                return true;
            }
        }

        return false;
    }

    private static bool ContainsFeatureOrParent(IReadOnlyList<string> list, string canonicalFeatureId)
    {
        FeatureGateCatalog.TryGetGroupId(canonicalFeatureId, out var groupId);
        for (int i = 0; i < list.Count; i++)
        {
            var normalized = FeatureGateCatalog.NormalizeFeatureId(list[i]);
            if (normalized is null)
            {
                continue;
            }

            if (string.Equals(normalized, canonicalFeatureId, StringComparison.Ordinal)
                || (groupId.Length > 0 && string.Equals(normalized, groupId, StringComparison.Ordinal)))
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>The hub's packages and which payment ways it offers.</summary>
/// <param name="Ok">Whether the hub answered.</param>
/// <param name="Packages">The packages, in order.</param>
/// <param name="Stripe">Whether card payment (Stripe) is offered.</param>
/// <param name="PayOs">Whether VN bank transfer through PayOS is offered.</param>
/// <param name="Error">Why there are none, when the hub didn't answer.</param>
/// <param name="Bank">Whether a plain bank transfer to the developer (VietQR drawn by the server) is offered.</param>
public sealed record HubLicenceCatalogue(bool Ok, IReadOnlyList<HubLicencePackage> Packages, bool Stripe, bool PayOs, string Error, bool Bank = false);

/// <summary>A bank transfer the host makes for an order (VietQR); the licence comes once the developer confirms it.</summary>
/// <param name="Bin">The bank's BIN.</param>
/// <param name="BankName">The bank's name, when the hub gave one.</param>
/// <param name="Account">The account number.</param>
/// <param name="AccountName">The account holder.</param>
/// <param name="Amount">The exact amount in whole đồng.</param>
/// <param name="Note">The transfer note the order is found by.</param>
/// <param name="Order">The hub's order id.</param>
public sealed record HubBankTransfer(string Bin, string BankName, string Account, string AccountName, long Amount, string Note, string Order);

/// <summary>What starting a purchase gave.</summary>
/// <param name="Url">The payment page to open (cards, PayOS).</param>
/// <param name="Bank">The bank transfer to make (provider bank).</param>
/// <param name="En">The answer in English.</param>
/// <param name="Vi">The answer in Vietnamese.</param>
/// <param name="Code">The hub's error code when it refused (folder-capacity, addon-provider, busy, ...); empty otherwise.</param>
/// <param name="Remaining">For folder-capacity: the folders that can still be added.</param>
public sealed record HubCheckout(string? Url, HubBankTransfer? Bank, string En, string Vi, string Code = "", int? Remaining = null)
{
    /// <summary>Gets a value indicating whether the purchase started.</summary>
    public bool Started => this.Url is not null || this.Bank is not null;
}
