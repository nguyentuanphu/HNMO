// <copyright file="AntiCheatConfiguration.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AntiCheat;

using System.ComponentModel.DataAnnotations;

/// <summary>
/// Configuration for <see cref="AntiCheatPlugIn"/> (per-IP connection cap, attack rate authority, safe-zone audit, and violation log).
/// </summary>
public sealed class AntiCheatConfiguration
{
    /// <summary>Gets or sets a value indicating whether enforcement is active. Off by default.</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets the shared HNMO state file path.</summary>
    [StringLength(200)]
    public string FileName { get; set; } = "../save/" + HnmoStateStore.StateFileName;

    /// <summary>Gets or sets maximum simultaneous connections allowed from a single IP address (0 = unlimited).</summary>
    [Range(0, 100)]
    public int MaxConnectionsPerIp { get; set; } = 3;

    /// <summary>Gets or sets a value indicating whether loopback addresses (127.0.0.1 / ::1) are exempt from the per-IP limit (useful for local web bridge).</summary>
    public bool ExemptLoopbackFromIpLimit { get; set; } = true;

    /// <summary>
    /// Gets or sets a value indicating whether going over <see cref="MaxConnectionsPerIp"/> is only written to the audit
    /// log (the default): the player stays connected. Off, the player is disconnected as before. Families, internet
    /// cafes and mobile networks share addresses, so the limit stays log-only until the owner approves a setting. This is
    /// the Anti-Cheat's own limit; the connect server's limit and the "Maximum connections per IP" plugin keep their own
    /// settings.
    /// </summary>
    public bool IpLimitLogOnly { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether server-side attack interval validation is active.</summary>
    public bool EnableAttackFrequencyCheck { get; set; } = true;

    /// <summary>Gets or sets base minimum milliseconds allowed between attacks before Agility speed scaling applies.</summary>
    [Range(50, 2000)]
    public int BaseMinAttackIntervalMs { get; set; } = 420;

    /// <summary>Gets or sets minimum floor in milliseconds between attacks regardless of Agility or speed buffs.</summary>
    [Range(30, 1000)]
    public int MinimumAttackIntervalFloorMs { get; set; } = 70;

    /// <summary>Gets or sets tolerance multiplier (&gt;= 0.5) applied to computed interval to avoid false positives under network jitter.</summary>
    [Range(0.3, 1.5)]
    public double LatencyToleranceFactor { get; set; } = 0.7;

    /// <summary>Gets or sets a value indicating whether attacks attempted by players above <see cref="HitHackMaxAgility"/> trigger a hit-hack flag.</summary>
    public bool EnableHitHackAgilityCheck { get; set; }

    /// <summary>Gets or sets maximum agility threshold when <see cref="EnableHitHackAgilityCheck"/> is enabled.</summary>
    [Range(1000, 65535)]
    public int HitHackMaxAgility { get; set; } = 32767;

    /// <summary>
    /// Gets or sets the number of violations within <see cref="StrikeWindowMinutes"/> at which the player is flagged as over
    /// the strike limit: written to the anti-cheat log, the Activity Log and told to online GMs. It only logs; the player is
    /// never disconnected (owner decision 5 Dec 2026). 0 = no over-limit flag. The name is kept for saved configurations.
    /// </summary>
    [Range(0, 1000)]
    public int StrikesBeforeDisconnect { get; set; } = 10;

    /// <summary>Gets or sets the rolling window in minutes for strike accumulation.</summary>
    [Range(1, 1440)]
    public int StrikeWindowMinutes { get; set; } = 10;

    /// <summary>Gets or sets a value indicating whether blocked safe-zone attack attempts are recorded to the violation log.</summary>
    public bool LogSafeZoneAttempts { get; set; } = true;

    /// <summary>Gets or sets maximum recent audit entries kept in storage.</summary>
    [Range(50, 5000)]
    public int MaxAuditEntries { get; set; } = 500;

    /// <summary>Gets or sets a value indicating whether bot-like robotic attack cadence is flagged (log-only, never disconnects).</summary>
    public bool DetectBotLikePlay { get; set; } = true;

    /// <summary>Gets or sets the number of consecutive attack intervals evaluated for robotic cadence.</summary>
    [Range(4, 100)]
    public int BotLikeSampleWindow { get; set; } = 12;

    /// <summary>Gets or sets the maximum min-to-max spread in milliseconds across <see cref="BotLikeSampleWindow"/> attacks to flag as bot-like.</summary>
    [Range(0, 100)]
    public double BotLikeMaxJitterMs { get; set; } = 5.0;

    /// <summary>Gets or sets the cooldown in minutes between bot-like play flags for the same player session.</summary>
    [Range(1, 1440)]
    public int BotLikeCooldownMinutes { get; set; } = 10;

    /// <summary>Gets or sets a value indicating whether sustained client packet/action floods are flagged (flag-only, never disconnects).</summary>
    public bool DetectPacketFlood { get; set; } = true;

    /// <summary>Gets or sets the sliding window duration in seconds for packet/action flood detection.</summary>
    [Range(1, 60)]
    public int PacketFloodWindowSeconds { get; set; } = 5;

    /// <summary>Gets or sets the maximum client packets/actions allowed per window before counting toward a sustained flood.</summary>
    [Range(10, 2000)]
    public int PacketFloodMaxPacketsPerWindow { get; set; } = 150;

    /// <summary>Gets or sets the number of consecutive over-limit windows required to flag a sustained packet/action flood.</summary>
    [Range(1, 20)]
    public int PacketFloodSustainedWindows { get; set; } = 3;

    /// <summary>Gets or sets a value indicating whether repetitive unattended zero-variance loops (outside MU Helper / AutoPlay / bots) are flagged.</summary>
    public bool DetectUnattendedLoop { get; set; } = true;

    /// <summary>Gets or sets the minimum continuous duration in minutes of a zero-variance loop before flagging.</summary>
    [Range(5, 1440)]
    public int UnattendedLoopMinMinutes { get; set; } = 120;

    /// <summary>Gets or sets the sample window size for unattended loop jitter evaluation.</summary>
    [Range(10, 500)]
    public int UnattendedLoopSampleWindow { get; set; } = 24;

    /// <summary>Gets or sets the maximum min-to-max spread in milliseconds for unattended loop detection.</summary>
    [Range(0, 200)]
    public double UnattendedLoopMaxJitterMs { get; set; } = 15.0;

    /// <summary>Gets or sets a value indicating whether per-computer multi-window correlation (<c>ClientMachineId</c> + <c>MaxWindowsPerPc</c>) is flagged.</summary>
    public bool DetectMultiWindowCorrelation { get; set; } = true;
}
