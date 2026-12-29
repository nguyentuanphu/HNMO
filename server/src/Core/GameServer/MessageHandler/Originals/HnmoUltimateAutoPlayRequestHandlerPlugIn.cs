// <copyright file="HnmoUltimateAutoPlayRequestHandlerPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.MessageHandler.Originals;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.Views;
using HNMO.GameServer.Properties;

/// <summary>Handles F5:56 ultimate auto-play policy requests.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.HnmoUltimateAutoPlayRequestHandlerPlugIn_Name), Description = nameof(PlugInResources.HnmoUltimateAutoPlayRequestHandlerPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("F5B00002-0000-4000-8000-000000000013")]
[BelongsToGroup(ChatCommandGroupHandlerPlugIn.GroupKey)]
public class HnmoUltimateAutoPlayRequestHandlerPlugIn : ISubPacketHandlerPlugIn
{
    private const string UnavailableJson = "{\"enabled\":false,\"allowed\":false}";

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

        if (HnmoF5HandlerGuards.GetFeature<MuHelperFeaturePlugIn>(sender)?.Configuration is not { } cfg)
        {
            await sender.InvokeViewPlugInAsync<IHnmoUltimateAutoPlayViewPlugIn>(v => v.ShowUltimateAutoPlayPolicyAsync(UnavailableJson)).ConfigureAwait(false);
            return;
        }

        var attributes = sender.Attributes;
        var vipTier = AutoPlayFeatureModes.GetVipTier(sender);
        var isVip = vipTier >= 1;
        var level = attributes is not null ? (int)attributes[Stats.Level] : 0;
        var masterLevel = attributes is not null ? (int)attributes[Stats.MasterLevel] : 0;
        var active = attributes is not null && attributes[Stats.IsMuHelperActive] > 0;
        var minLevel = cfg.GetMinimumLevel(isVip);
        var maxLevel = cfg.MaxLevel;

        string reason;
        if (!cfg.Enabled)
        {
            reason = "disabled";
        }
        else if (level < minLevel)
        {
            reason = "below_min_level";
        }
        else if (maxLevel > 0 && level > maxLevel)
        {
            reason = "above_max_level";
        }
        else
        {
            reason = string.Empty;
        }

        var allowed = reason.Length == 0;
        var zenCost = cfg.Enabled ? Math.Max(0, MuHelperZenCostCalculator.Calculate(sender, cfg, sender.GameContext.Clock.UtcNow)) : 0;
        var modes = cfg.FeatureModes ?? new AutoPlayFeatureModes();
        var featureModes = modes.ToDictionary().ToDictionary(kv => kv.Key, kv => kv.Value.ToString(), StringComparer.Ordinal);
        var featureAccess = modes.GetEffectiveAccess(vipTier, cfg.HigherVipMinLevel);

        var json = JsonSerializer.Serialize(
            new
            {
                enabled = cfg.Enabled,
                allowed,
                active,
                reason,
                isVip,
                vipTier,
                vipLevel = vipTier,
                higherVipMinLevel = cfg.HigherVipMinLevel,
                level,
                masterLevel,
                minLevel,
                maxLevel,
                zenCost,
                payIntervalSeconds = (int)Math.Max(0, cfg.PayInterval.TotalSeconds),
                stageIntervalSeconds = (int)Math.Max(0, cfg.StageInterval.TotalSeconds),
                costPerStage = cfg.CostPerStage,
                features = featureModes,
                featureModes,
                featureAccess,
                defaultCharacterSettings = cfg.DefaultCharacterSettings,
            },
            JsonOptions);

        await sender.InvokeViewPlugInAsync<IHnmoUltimateAutoPlayViewPlugIn>(v => v.ShowUltimateAutoPlayPolicyAsync(json)).ConfigureAwait(false);
    }
}
