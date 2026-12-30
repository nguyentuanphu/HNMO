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
                features,
                defaults,
            },
            JsonOptions);

        await sender.InvokeViewPlugInAsync<IHnmoUltimateAutoPlayViewPlugIn>(v => v.ShowUltimateAutoPlayPolicyAsync(json)).ConfigureAwait(false);
    }

    private static Dictionary<string, object> BuildFeaturesPayload(AutoPlayFeatureModes modes, bool enabled, int vipLevel)
    {
        var ext = modes.ExtensionData;
        return new Dictionary<string, object>(13, StringComparer.Ordinal)
        {
            ["sparkleGuide"] = BuildFeatureEntry(ReadMode(ext, "sparkleGuide", AutoPlayFeatureMode.Free), enabled, vipLevel),
            ["extrasTown"] = BuildFeatureEntry(ReadMode(ext, "extrasTown", modes.RepairItem), enabled, vipLevel),
            ["manaSdPotions"] = BuildFeatureEntry(ReadMode(ext, "manaSdPotions", modes.UseHealPotion), enabled, vipLevel),
            ["jewelDeposit"] = BuildFeatureEntry(ReadMode(ext, "jewelDeposit", modes.PickJewel), enabled, vipLevel),
            ["targetPriority"] = BuildFeatureEntry(ReadMode(ext, "targetPriority", modes.PickSelectItems), enabled, vipLevel),
            ["patrol"] = BuildFeatureEntry(ReadMode(ext, "patrol", modes.ReturnToOriginalPosition), enabled, vipLevel),
            ["survival"] = BuildFeatureEntry(ReadMode(ext, "survival", modes.AutoHeal), enabled, vipLevel),
            ["bossFocus"] = BuildFeatureEntry(ReadMode(ext, "bossFocus", modes.LongRangeCounterAttack), enabled, vipLevel),
            ["presetsStats"] = BuildFeatureEntry(ReadMode(ext, "presetsStats", AutoPlayFeatureMode.Free), enabled, vipLevel),
            ["stopTimer"] = BuildFeatureEntry(ReadMode(ext, "stopTimer", AutoPlayFeatureMode.Free), enabled, vipLevel),
            ["alerts"] = BuildFeatureEntry(ReadMode(ext, "alerts", AutoPlayFeatureMode.Free), enabled, vipLevel),
            ["hudBar"] = BuildFeatureEntry(ReadMode(ext, "hudBar", AutoPlayFeatureMode.Free), enabled, vipLevel),
            ["autoPickSkills"] = BuildFeatureEntry(ReadMode(ext, "autoPickSkills", modes.BasicSkill), enabled, vipLevel),
        };
    }

    private static object BuildFeatureEntry(AutoPlayFeatureMode mode, bool enabled, int vipLevel)
    {
        var requiredVipLevel = mode switch
        {
            AutoPlayFeatureMode.Vip => 1,
            AutoPlayFeatureMode.HigherVip => 2,
            _ => 0,
        };
        var allowed = enabled && (mode == AutoPlayFeatureMode.Free || (requiredVipLevel > 0 && vipLevel >= requiredVipLevel));
        var vipRequired = enabled && requiredVipLevel > 0 && vipLevel < requiredVipLevel;
        return new
        {
            mode = (int)mode,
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
            preset = ReadInt(ext, "preset", 0, 0, int.MaxValue),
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
            targetPriority = ReadInt(ext, "targetPriority", 0, 0, int.MaxValue),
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

    private static AutoPlayFeatureMode ReadMode(Dictionary<string, JsonElement>? ext, string key, AutoPlayFeatureMode fallback)
    {
        if (ext is not null && ext.TryGetValue(key, out var raw))
        {
            if (raw.ValueKind == JsonValueKind.Number && raw.TryGetInt32(out var num) && Enum.IsDefined(typeof(AutoPlayFeatureMode), num))
            {
                return (AutoPlayFeatureMode)num;
            }

            if (raw.ValueKind == JsonValueKind.String && Enum.TryParse<AutoPlayFeatureMode>(raw.GetString(), ignoreCase: true, out var parsed))
            {
                return parsed;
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
