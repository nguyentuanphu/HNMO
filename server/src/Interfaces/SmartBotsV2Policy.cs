// <copyright file="SmartBotsV2Policy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

using System;

namespace HNMO.Interfaces;

/// <summary>Host policy toggles for Smarter Bots v2 (<c>SBOT-HVR-01</c>); all default OFF (<c>false</c>).</summary>
public sealed record SmartBotsV2PolicyOptions(
    bool Enabled = false,
    bool YieldToPlayer = false,
    bool DynamicPopulationEnabled = false,
    int MinBots = 0,
    int MaxBots = 20,
    bool TownHuntEventCycleEnabled = false);

/// <summary>Evaluated Smarter Bots v2 policy bounded by Hub entitlement and <see cref="BotPopulationCapacityAdvisor"/>.</summary>
public sealed record SmartBotsV2PolicyResult(
    bool HubEntitled,
    bool EffectiveActive,
    bool YieldToPlayer,
    bool DynamicPopulationEnabled,
    int EffectiveMinBots,
    int EffectiveMaxBots,
    int MaxPlayers,
    bool TownHuntEventCycleEnabled,
    BotCapacityAdvisorResult CapacityCheck)
{
    /// <summary>Computes the target dynamic bot count for <paramref name="activeRealPlayers"/> within <c>[EffectiveMinBots, EffectiveMaxBots]</c>.</summary>
    public int ComputeTargetBots(int activeRealPlayers)
    {
        if (!this.EffectiveActive)
        {
            return 0;
        }

        if (!this.DynamicPopulationEnabled || this.MaxPlayers <= 0)
        {
            return this.EffectiveMaxBots;
        }

        int players = Math.Max(0, activeRealPlayers);
        double loadRatio = Math.Clamp((double)players / this.MaxPlayers, 0.0, 1.0);
        int span = Math.Max(0, this.EffectiveMaxBots - this.EffectiveMinBots);
        int scaled = this.EffectiveMaxBots - (int)Math.Round(span * loadRatio, MidpointRounding.AwayFromZero);
        return Math.Clamp(scaled, this.EffectiveMinBots, this.EffectiveMaxBots);
    }
}

/// <summary>Evaluates and formats Smarter Bots v2 (<c>smart_bots_v2</c>) policy beside Capacity Advisor.</summary>
public static class SmartBotsV2PolicyEvaluator
{
    public const string FeatureKey = "smart_bots_v2";

    public static SmartBotsV2PolicyResult Evaluate(
        bool hubEntitlementGranted,
        SmartBotsV2PolicyOptions hostOptions,
        BotCapacityAdvisorInput capacityInput)
    {
        var capacity = BotPopulationCapacityAdvisor.Evaluate(capacityInput);
        if (!hubEntitlementGranted || !hostOptions.Enabled)
        {
            return new SmartBotsV2PolicyResult(
                HubEntitled: hubEntitlementGranted,
                EffectiveActive: false,
                YieldToPlayer: false,
                DynamicPopulationEnabled: false,
                EffectiveMinBots: 0,
                EffectiveMaxBots: 0,
                MaxPlayers: capacityInput.MaxPlayers,
                TownHuntEventCycleEnabled: false,
                CapacityCheck: capacity);
        }

        int advisorCap = Math.Max(0, capacity.MaxAllowedByCapacityRule);
        int maxBots = Math.Clamp(hostOptions.MaxBots, 0, advisorCap);
        int minBots = Math.Clamp(hostOptions.MinBots, 0, maxBots);

        return new SmartBotsV2PolicyResult(
            HubEntitled: true,
            EffectiveActive: true,
            YieldToPlayer: hostOptions.YieldToPlayer,
            DynamicPopulationEnabled: hostOptions.DynamicPopulationEnabled,
            EffectiveMinBots: minBots,
            EffectiveMaxBots: maxBots,
            MaxPlayers: capacityInput.MaxPlayers,
            TownHuntEventCycleEnabled: hostOptions.TownHuntEventCycleEnabled,
            CapacityCheck: capacity);
    }

    public static string FormatCapacityReadout(SmartBotsV2PolicyResult result, string language)
    {
        bool vi = string.Equals(language, "vi", StringComparison.OrdinalIgnoreCase);
        if (!result.HubEntitled)
        {
            return vi
                ? "Smarter Bots v2: Chưa mở khóa từ Hub (tắt mặc định)."
                : "Smarter Bots v2: Locked by Hub entitlement (default OFF).";
        }

        if (!result.EffectiveActive)
        {
            return vi
                ? "Smarter Bots v2: Đã mở khóa, hiện đang tắt trên máy chủ."
                : "Smarter Bots v2: Entitled, currently turned OFF by host.";
        }

        return vi
            ? $"Giới hạn động: {result.EffectiveMinBots}–{result.EffectiveMaxBots} bot (trần Capacity Advisor: {result.CapacityCheck.MaxAllowedByCapacityRule})."
            : $"Dynamic cap: {result.EffectiveMinBots}–{result.EffectiveMaxBots} bots (Capacity Advisor ceiling: {result.CapacityCheck.MaxAllowedByCapacityRule}).";
    }
}
