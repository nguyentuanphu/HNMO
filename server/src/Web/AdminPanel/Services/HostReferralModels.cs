// <copyright file="HostReferralModels.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

using System.Text.Json.Serialization;

/// <summary>
/// Bilingual text block defined by <c>host-referral-program.schema.json</c>.
/// </summary>
public sealed record ReferralLocalizedText(
    [property: JsonPropertyName("en")] string En,
    [property: JsonPropertyName("vi")] string Vi);

/// <summary>
/// Hub-controlled master switch for the <c>referral:host-program</c> feature.
/// </summary>
public sealed record ReferralMasterSwitch(
    [property: JsonPropertyName("featureId")] string FeatureId,
    [property: JsonPropertyName("policyDomain")] string PolicyDomain,
    [property: JsonPropertyName("defaultEnabled")] bool DefaultEnabled,
    [property: JsonPropertyName("enabled")] bool Enabled,
    [property: JsonPropertyName("failClosedWhenPolicyInvalid")] bool FailClosedWhenPolicyInvalid,
    [property: JsonPropertyName("revision")] int Revision);

/// <summary>
/// One milestone tier (<c>1 / 3 / 5 / 10</c>) in the host referral program.
/// </summary>
public sealed record ReferralMilestoneTier(
    [property: JsonPropertyName("tierId")] string TierId,
    [property: JsonPropertyName("requiredQualifiedHosts")] int RequiredQualifiedHosts,
    [property: JsonPropertyName("badgeCode")] string BadgeCode,
    [property: JsonPropertyName("title")] ReferralLocalizedText Title,
    [property: JsonPropertyName("unlocks")] IReadOnlyList<string> Unlocks,
    [property: JsonPropertyName("raisedFreePlayerCap")] int? RaisedFreePlayerCap = null,
    [property: JsonPropertyName("raisedFreeSeasonCap")] int? RaisedFreeSeasonCap = null,
    [property: JsonPropertyName("zeroGameplayStatChange")] bool? ZeroGameplayStatChange = true);

/// <summary>
/// Program-wide safety invariants from <c>host-referral-program.schema.json</c>.
/// </summary>
public sealed record ReferralProgramInvariants(
    [property: JsonPropertyName("noCashPayouts")] bool NoCashPayouts,
    [property: JsonPropertyName("noPricingInContract")] bool NoPricingInContract,
    [property: JsonPropertyName("enforceFeatureGates")] bool EnforceFeatureGates,
    [property: JsonPropertyName("noRegularPolling")] bool NoRegularPolling,
    [property: JsonPropertyName("classicAutoPlayRemainsLockedOff")] bool ClassicAutoPlayRemainsLockedOff,
    [property: JsonPropertyName("zeroGitHubLinksInUi")] bool ZeroGitHubLinksInUi);

/// <summary>
/// AdminPanel view-model for the Hub-driven Host Referral Invite Card.
/// </summary>
public sealed record HostReferralCardState(
    int SchemaVersion,
    ReferralMasterSwitch MasterSwitch,
    string ReferralCode,
    int QualifiedHostsCount,
    int MonthlyQualificationsRemaining,
    IReadOnlyList<ReferralMilestoneTier> Milestones,
    ReferralProgramInvariants Invariants);
