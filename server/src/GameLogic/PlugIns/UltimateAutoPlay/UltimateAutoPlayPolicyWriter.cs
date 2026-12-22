// <copyright file="UltimateAutoPlayPolicyWriter.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.UltimateAutoPlay;

using System.Text.Encodings.Web;
using System.Text.Json;

/// <summary>
/// Serializes Ultimate Autoplay policy for packet <c>F5 57</c>, resolved against a player's <c>Stats.IsVip</c>.
/// </summary>
public static class UltimateAutoPlayPolicyWriter
{
    /// <summary>Disabled policy payload sent when the plug-in is inactive or disabled.</summary>
    public const string DisabledPolicyJson = "{\"v\":2,\"enabled\":false,\"isVip\":false,\"vipLevel\":0,\"features\":{}}";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        Encoder = JavaScriptEncoder.Default,
        WriteIndented = false,
    };

    /// <summary>Builds the JSON policy payload for a player.</summary>
    /// <param name="cfg">The settings.</param>
    /// <param name="plugInActive">Whether the plug-in is active.</param>
    /// <param name="isVip">Whether the player has VIP (treated as VIP level 2 when <c>true</c> for legacy callers).</param>
    /// <returns>The policy JSON.</returns>
    public static string Write(UltimateAutoPlayConfiguration cfg, bool plugInActive, bool isVip) =>
        Write(cfg, plugInActive, isVip ? 2 : 0);

    /// <summary>Builds the JSON policy payload for a player with an explicit VIP level (0 = Free, 1 = Bronze, 2+ = Silver/Gold).</summary>
    /// <param name="cfg">The settings.</param>
    /// <param name="plugInActive">Whether the plug-in is active.</param>
    /// <param name="vipLevel">The player's effective VIP level.</param>
    /// <returns>The policy JSON.</returns>
    public static string Write(UltimateAutoPlayConfiguration cfg, bool plugInActive, int vipLevel)
        => Write(cfg, plugInActive, vipLevel, null);

    /// <summary>
    /// Builds the JSON policy payload for a player with an explicit VIP level, clamping disabled sub-features
    /// and VIP entitlement against <paramref name="featureGate"/> (or <see cref="HubFeatureGate.Default"/>).
    /// </summary>
    /// <param name="cfg">The settings.</param>
    /// <param name="plugInActive">Whether the plug-in is active.</param>
    /// <param name="vipLevel">The player's effective VIP level.</param>
    /// <param name="featureGate">Optional Hub runtime feature gate override.</param>
    /// <returns>The policy JSON, or <see cref="DisabledPolicyJson"/> when Ultimate Autoplay is gated off.</returns>
    public static string Write(UltimateAutoPlayConfiguration cfg, bool plugInActive, int vipLevel, IHubFeatureGate? featureGate)
    {
        var gate = featureGate ?? HubFeatureGate.Default;
        if (gate.IsGroupExplicitlyDisabled("ultimate-autoplay") || !gate.IsFeatureAllowed("ultimate-autoplay:plug-in"))
        {
            return DisabledPolicyJson;
        }

        var effectiveVipLevel = gate.IsFeatureAllowed("payments-vip:vip") ? Math.Max(0, vipLevel) : 0;
        var enabled = plugInActive && cfg.Enabled;
        UltimateFeatureMode Clamp(UltimateFeatureMode mode, string subFeatureId)
            => gate.IsFeatureAllowed(subFeatureId) ? mode : UltimateFeatureMode.Off;

        var features = new Dictionary<string, object>(9)
        {
            ["sparkleGuide"] = Feature(Clamp(cfg.SparkleGuide, "ultimate-autoplay:sparkle-guide"), enabled, effectiveVipLevel),
            ["extrasTown"] = Feature(Clamp(cfg.ExtrasTown, "ultimate-autoplay:extras-town"), enabled, effectiveVipLevel),
            ["manaSdPotions"] = Feature(Clamp(cfg.ManaSdPotions, "ultimate-autoplay:mana-sd"), enabled, effectiveVipLevel),
            ["jewelDeposit"] = Feature(Clamp(cfg.JewelDeposit, "ultimate-autoplay:jewel-deposit"), enabled, effectiveVipLevel),
            ["targetPriority"] = Feature(Clamp(cfg.TargetPriority, "ultimate-autoplay:target-priority"), enabled, effectiveVipLevel),
            ["patrol"] = Feature(Clamp(cfg.Patrol, "ultimate-autoplay:patrol"), enabled, effectiveVipLevel),
            ["survival"] = Feature(Clamp(cfg.Survival, "ultimate-autoplay:survival"), enabled, effectiveVipLevel),
            ["bossFocus"] = Feature(Clamp(cfg.BossFocus, "ultimate-autoplay:boss-focus"), enabled, effectiveVipLevel),
            ["presetsStats"] = Feature(Clamp(cfg.PresetsAndStats, "ultimate-autoplay:presets-stats"), enabled, effectiveVipLevel),
        };

        return JsonSerializer.Serialize(new { v = 2, enabled, isVip = effectiveVipLevel > 0, vipLevel = effectiveVipLevel, features }, JsonOptions);
    }

    private static object Feature(UltimateFeatureMode mode, bool enabled, int vipLevel)
    {
        var requiredVipLevel = mode switch
        {
            UltimateFeatureMode.VipOnly => 1,
            UltimateFeatureMode.HigherVip => 2,
            _ => 0,
        };
        var allowed = enabled && (mode == UltimateFeatureMode.Free || (requiredVipLevel > 0 && vipLevel >= requiredVipLevel));
        return new
        {
            mode = (int)mode,
            allowed,
            vipRequired = enabled && requiredVipLevel > 0 && vipLevel < requiredVipLevel,
            requiredVipLevel,
        };
    }
}
