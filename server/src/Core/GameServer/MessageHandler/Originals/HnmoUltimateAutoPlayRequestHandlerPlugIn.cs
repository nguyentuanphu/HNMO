// <copyright file="HnmoUltimateAutoPlayRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;

/// <summary>Handles F5:56 ultimate auto-play policy requests and emits S2C F5:57 v2 payloads.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoUltimateAutoPlayRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoUltimateAutoPlayRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-000000000013")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoUltimateAutoPlayRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    /// <summary>Exact S2C F5:57 payload returned when ultimate auto-play is disabled or unavailable.</summary>
    public const string DisabledPayloadJson = "{\"v\":2,\"enabled\":false,\"isVip\":false,\"vipLevel\":0,\"features\":{}}";

    /// <summary>Wire mode: disabled / off.</summary>
    public const int WireModeOff = 0;

    /// <summary>Wire mode: free for all players.</summary>
    public const int WireModeFree = 1;

    /// <summary>Wire mode: requires VIP tier 1 or higher.</summary>
    public const int WireModeVipOnly = 2;

    /// <summary>Wire mode: requires higher VIP tier (2 or higher).</summary>
    public const int WireModeHigherVip = 3;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private readonly HnmoPacketRateLimiter _limiter = new(10, 4);

    /// <inheritdoc />
    public byte Key => 0x56;

    /// <inheritdoc />
    public bool IsEncryptionExpected => false;

    /// <inheritdoc />
    public async ValueTask HandlePacketAsync(object player, Memory<byte> packet)
    {
        if (!HnmoF5Dispatch.IsEnteredWorld(player, out var sender)
            || !HnmoF5Dispatch.IsWithinBounds(packet, 4)
            || !this._limiter.TryTake(sender))
        {
            return;
        }

        if (HnmoF5HandlerGuards.GetFeature<MuHelperFeaturePlugIn>(sender)?.Configuration is not { Enabled: true } cfg)
        {
            await sender.InvokeViewPlugInAsync<IHnmoUltimateAutoPlayViewPlugIn>(v => v.ShowUltimateAutoPlayPolicyAsync(DisabledPayloadJson)).ConfigureAwait(false);
            return;
        }

        var vipLevel = AutoPlayFeatureModes.GetVipTier(sender);
        var isVip = vipLevel >= 1;
        var modes = cfg.FeatureModes ?? new AutoPlayFeatureModes();
        var features = BuildFeaturesPayload(modes, cfg.Enabled, vipLevel);
        var defaults = BuildDefaultsPayload(cfg.DefaultCharacterSettings ?? new MuHelperDefaultSettings());

        var json = JsonSerializer.Serialize(
            new
            {
                v = 2,
                enabled = cfg.Enabled,
                isVip,
                vipLevel,
                autoResetAllowed = cfg.Enabled && cfg.AllowAutoReset,
                returnSummaryAllowed = cfg.Enabled && cfg.AllowReturnSummary,
                features,
                defaults,
            },
            JsonOptions);

        await sender.InvokeViewPlugInAsync<IHnmoUltimateAutoPlayViewPlugIn>(v => v.ShowUltimateAutoPlayPolicyAsync(json)).ConfigureAwait(false);
    }

    private static int ToWireMode(AutoPlayFeatureMode mode) => mode switch
    {
        AutoPlayFeatureMode.Disabled => WireModeOff,
        AutoPlayFeatureMode.Free => WireModeFree,
        AutoPlayFeatureMode.Vip => WireModeVipOnly,
        AutoPlayFeatureMode.HigherVip => WireModeHigherVip,
        _ => WireModeOff,
    };

    private static Dictionary<string, object> BuildFeaturesPayload(AutoPlayFeatureModes modes, bool enabled, int vipLevel)
    {
        var ext = modes.ExtensionData;
        return new Dictionary<string, object>(13, StringComparer.Ordinal)
        {
            ["sparkleGuide"] = BuildFeatureEntry(ReadWireMode(ext, "sparkleGuide", AutoPlayFeatureMode.Free, WireModeFree), enabled, vipLevel),
            ["extrasTown"] = BuildFeatureEntry(ReadWireMode(ext, "extrasTown", modes.RepairItem, WireModeVipOnly), enabled, vipLevel),
            ["manaSdPotions"] = BuildFeatureEntry(ReadWireMode(ext, "manaSdPotions", modes.UseHealPotion, WireModeHigherVip), enabled, vipLevel),
            ["jewelDeposit"] = BuildFeatureEntry(ReadWireMode(ext, "jewelDeposit", modes.PickJewel, WireModeHigherVip), enabled, vipLevel),
            ["targetPriority"] = BuildFeatureEntry(ReadWireMode(ext, "targetPriority", modes.PickSelectItems, WireModeHigherVip), enabled, vipLevel),
            ["patrol"] = BuildFeatureEntry(ReadWireMode(ext, "patrol", modes.ReturnToOriginalPosition, WireModeHigherVip), enabled, vipLevel),
            ["survival"] = BuildFeatureEntry(ReadWireMode(ext, "survival", modes.AutoHeal, WireModeHigherVip), enabled, vipLevel),
            ["bossFocus"] = BuildFeatureEntry(ReadWireMode(ext, "bossFocus", modes.LongRangeCounterAttack, WireModeHigherVip), enabled, vipLevel),
            ["presetsStats"] = BuildFeatureEntry(ReadWireMode(ext, "presetsStats", AutoPlayFeatureMode.Free, WireModeHigherVip), enabled, vipLevel),
            ["stopTimer"] = BuildFeatureEntry(ReadWireMode(ext, "stopTimer", AutoPlayFeatureMode.Free, WireModeFree), enabled, vipLevel),
            ["alerts"] = BuildFeatureEntry(ReadWireMode(ext, "alerts", AutoPlayFeatureMode.Free, WireModeFree), enabled, vipLevel),
            ["hudBar"] = BuildFeatureEntry(ReadWireMode(ext, "hudBar", AutoPlayFeatureMode.Free, WireModeFree), enabled, vipLevel),
            ["autoPickSkills"] = BuildFeatureEntry(ReadWireMode(ext, "autoPickSkills", modes.BasicSkill, WireModeFree), enabled, vipLevel),
        };
    }

    private static object BuildFeatureEntry(int wireMode, bool enabled, int vipLevel)
    {
        var requiredVipLevel = wireMode switch
        {
            WireModeVipOnly => 1,
            WireModeHigherVip => 2,
            _ => 0,
        };
        var allowed = enabled && (wireMode == WireModeFree || (requiredVipLevel > 0 && vipLevel >= requiredVipLevel));
        var vipRequired = enabled && requiredVipLevel > 0 && vipLevel < requiredVipLevel;
        return new
        {
            mode = wireMode,
            allowed,
            vipRequired,
            requiredVipLevel,
        };
    }

    private static object BuildDefaultsPayload(MuHelperDefaultSettings d)
    {
        var ext = d.ExtensionData;
        return new
        {
            preset = ReadString(ext, "preset", "custom"),
            returnWhenBagFull = ReadBool(ext, "returnWhenBagFull", false),
            returnWhenOutOfPotions = ReadBool(ext, "returnWhenOutOfPotions", false),
            potionsToBuy = ReadInt(ext, "potionsToBuy", 0, 0, 255),
            sellJunk = ReadBool(ext, "sellJunk", false),
            stopAfterMinutes = ReadInt(ext, "stopAfterMinutes", 0, 0, 1440),
            alertOnDeath = ReadBool(ext, "alertOnDeath", false),
            alertOnBagFull = ReadBool(ext, "alertOnBagFull", false),
            useManaPotion = ReadBool(ext, "useManaPotion", false),
            manaThreshold = ReadInt(ext, "manaThreshold", 0, 0, 99),
            manaPotionsToBuy = ReadInt(ext, "manaPotionsToBuy", 0, 0, 255),
            useSdPotion = ReadBool(ext, "useSdPotion", false),
            sdThreshold = ReadInt(ext, "sdThreshold", 0, 0, 99),
            autoDepositJewels = ReadBool(ext, "autoDepositJewels", d.PickJewel),
            targetPriority = ReadString(ext, "targetPriority", "nearest"),
            prioritizeRareDrops = ReadBool(ext, "prioritizeRareDrops", d.PickExcellent),
            patrolEnabled = ReadBool(ext, "patrolEnabled", d.ReturnToOriginalPosition),
            patrolIdleSeconds = ReadInt(ext, "patrolIdleSeconds", d.MaxSecondsAway, 0, 120),
            retreatHpPercent = ReadInt(ext, "retreatHpPercent", 0, 0, 90),
            autoReturnAfterDeath = ReadBool(ext, "autoReturnAfterDeath", false),
            showUltimateHud = ReadBool(ext, "showUltimateHud", false),
            sparkleGuide = ReadBool(ext, "sparkleGuide", false),
            bossFocus = ReadBool(ext, "bossFocus", false),
        };
    }

    private static int ReadWireMode(
        Dictionary<string, JsonElement>? ext,
        string key,
        AutoPlayFeatureMode mappedFallback,
        int defaultWireMode)
    {
        if (ext is not null && ext.TryGetValue(key, out var raw))
        {
            if (raw.ValueKind == JsonValueKind.Number && raw.TryGetInt32(out var num) && num is >= WireModeOff and <= WireModeHigherVip)
            {
                return num;
            }

            if (raw.ValueKind == JsonValueKind.String)
            {
                return (raw.GetString() ?? string.Empty).Trim().ToLowerInvariant() switch
                {
                    "off" or "disabled" => WireModeOff,
                    "free" => WireModeFree,
                    "viponly" or "vip" => WireModeVipOnly,
                    "highervip" => WireModeHigherVip,
                    _ => defaultWireMode,
                };
            }
        }

        // Honor explicit host configuration when set away from the unconfigured Free default.
        return mappedFallback != AutoPlayFeatureMode.Free ? ToWireMode(mappedFallback) : defaultWireMode;
    }

    private static string ReadString(Dictionary<string, JsonElement>? ext, string key, string fallback)
    {
        if (ext is not null && ext.TryGetValue(key, out var raw) && raw.ValueKind == JsonValueKind.String)
        {
            var value = raw.GetString();
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return fallback;
    }

    private static int ReadInt(Dictionary<string, JsonElement>? ext, string key, int fallback, int min, int max)
    {
        var value = fallback;
        if (ext is not null && ext.TryGetValue(key, out var raw) && raw.ValueKind == JsonValueKind.Number && raw.TryGetInt32(out var num))
        {
            value = num;
        }

        return Math.Clamp(value, min, max);
    }

    private static bool ReadBool(Dictionary<string, JsonElement>? ext, string key, bool fallback)
    {
        if (ext is not null && ext.TryGetValue(key, out var raw))
        {
            if (raw.ValueKind == JsonValueKind.True)
            {
                return true;
            }

            if (raw.ValueKind == JsonValueKind.False)
            {
                return false;
            }
        }

        return fallback;
    }
}
