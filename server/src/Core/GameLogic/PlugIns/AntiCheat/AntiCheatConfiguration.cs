// <copyright file="AntiCheatConfiguration.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AntiCheat;

using System.ComponentModel.DataAnnotations;
using HNMO.GameLogic.Properties;

/// <summary>Configuration for <see cref="AntiCheatPlugIn"/>.</summary>
public sealed class AntiCheatConfiguration
{
    /// <summary>Gets or sets a value indicating whether anti-cheat checks and audits are active.</summary>
    [Display(Name = nameof(PlugInResources.AntiCheatConfiguration_Enabled_Name), Description = nameof(PlugInResources.AntiCheatConfiguration_Enabled_Description), ResourceType = typeof(PlugInResources))]
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the JSON state file path for persisted audit entries.</summary>
    [MaxLength(260)]
    [Display(Name = nameof(PlugInResources.AntiCheatConfiguration_FileName_Name), Description = nameof(PlugInResources.AntiCheatConfiguration_FileName_Description), ResourceType = typeof(PlugInResources))]
    public string FileName { get; set; } = "../save/hnmo-state.json";

    public int MaxConnectionsPerIp { get; set; } = 3;
    public bool ExemptLoopbackFromIpLimit { get; set; } = true;
    public bool IpLimitLogOnly { get; set; } = true;
    public bool EnableAttackFrequencyCheck { get; set; } = true;
    public int BaseMinAttackIntervalMs { get; set; } = 420;
    public int MinimumAttackIntervalFloorMs { get; set; } = 70;
    public double LatencyToleranceFactor { get; set; } = 0.7;
    public bool EnableHitHackAgilityCheck { get; set; }
    public int HitHackMaxAgility { get; set; } = 32767;
    public int StrikesBeforeDisconnect { get; set; } = 10;
    public int StrikeWindowMinutes { get; set; } = 10;
    public bool LogSafeZoneAttempts { get; set; } = true;
    public int SafeZoneLogCooldownSeconds { get; set; } = 30;
    public int MaxAuditEntries { get; set; } = 500;
    public bool DetectBotLikePlay { get; set; } = true;
    public int BotLikeSampleWindow { get; set; } = 60;
    public double BotLikeMaxJitterMs { get; set; } = 5.0;
    public int BotLikeCooldownMinutes { get; set; } = 10;
    public bool DetectPacketFlood { get; set; } = true;
    public int PacketFloodWindowSeconds { get; set; } = 5;
    public int PacketFloodMaxPacketsPerWindow { get; set; } = 300;
    public int PacketFloodSustainedWindows { get; set; } = 3;
    public bool DetectUnattendedLoop { get; set; } = true;
    public int UnattendedLoopMinMinutes { get; set; } = 120;
    public int UnattendedLoopSampleWindow { get; set; } = 24;
    public double UnattendedLoopMaxJitterMs { get; set; } = 15.0;
    public bool DetectMultiWindowCorrelation { get; set; } = true;
}
