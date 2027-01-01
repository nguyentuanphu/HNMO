// <copyright file="AntiCheatPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.AntiCheat;

using System.ComponentModel;
using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Properties;

/// <summary>Monitors per-IP/PC connection limits, attack rates, safe-zone attempts, and behavioural flags.</summary>
[Guid("7A18C4E9-5D3B-4B8F-9C21-38D6B9E10F44")]
[PlugIn]
[Display(Name = nameof(PlugInResources.AntiCheatPlugIn_Name), Description = nameof(PlugInResources.AntiCheatPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class AntiCheatPlugIn :
    IFeaturePlugIn,
    ISupportCustomConfiguration<AntiCheatConfiguration>,
    ISupportDefaultCustomConfiguration,
    IPlayerStateChangedPlugIn,
    IAttackSpeedCheckPlugIn
{
    private readonly ConditionalWeakTable<Player, PlayerTelemetry> _telemetry = [];

    /// <inheritdoc />
    public AntiCheatConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the backing state store.</summary>
    public IHnmoStateStore StateStore { get; set; } = HnmoStateStore.Shared;

    /// <inheritdoc />
    public object CreateDefaultConfig() => new AntiCheatConfiguration();

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        var cfg = this.Configuration;
        if (cfg is not { Enabled: true } || previousState != PlayerState.LoginScreen || currentState != PlayerState.Authenticated)
        {
            return;
        }

        var players = await player.GameContext.GetPlayersAsync().ConfigureAwait(false);
        var sessions = players
            .Where(p => p.Account is not null)
            .Select(p => (Ip: (string?)null, MachineId: (string?)null))
            .ToList();

        var (ipExceeded, pcExceeded, _, _) = LoginLimitsStore.Evaluate(sessions, null, null, cfg.MaxConnectionsPerIp, cfg.ExemptLoopbackFromIpLimit);
        if (ipExceeded || pcExceeded)
        {
            var kind = ipExceeded ? "IpLimit" : "PcLimit";
            var action = cfg.IpLimitLogOnly ? "LoggedOnly" : "Disconnected";
            AntiCheatAuditStore.Record(
                this.StateStore,
                cfg.FileName,
                new AntiCheatAuditEntry
                {
                    AtUtc = player.GameContext.Clock.UtcNow,
                    Kind = kind,
                    Login = player.Account?.LoginName ?? string.Empty,
                    ActionTaken = action,
                },
                cfg.MaxAuditEntries);
            ActivityLogEmitter.EmitAntiCheatStrike(player, kind, details: action);

            if (!cfg.IpLimitLogOnly)
            {
                player.ShowMessage(() => player.GetText("Too many concurrent connections from your address.", "Quá nhiều kết nối đồng thời từ địa chỉ của bạn."), Interfaces.MessageType.BlueNormal);
                await player.DisconnectAsync().ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public ValueTask AttackCheatCheckAsync(Player player, Skill? skill, CancelEventArgs eventArgs)
    {
        var cfg = this.Configuration;
        if (cfg is not { Enabled: true })
        {
            return default;
        }

        var now = player.GameContext.Clock.UtcNow;
        var tel = this._telemetry.GetValue(player, _ => new());

        if (cfg.EnableHitHackAgilityCheck && player.Attributes is { } attrs && attrs[Stats.TotalAgility] > cfg.HitHackMaxAgility)
        {
            this.RecordStrike(cfg, player, tel, now, "AgilityCap", $"Agility={attrs[Stats.TotalAgility]}");
        }

        if (cfg.EnableAttackFrequencyCheck && tel.LastAttackUtc != DateTime.MinValue)
        {
            var intervalMs = (now - tel.LastAttackUtc).TotalMilliseconds;
            var minAllowed = Math.Max(cfg.MinimumAttackIntervalFloorMs, cfg.BaseMinAttackIntervalMs) * Math.Clamp(cfg.LatencyToleranceFactor, 0.1, 1.0);
            if (intervalMs < minAllowed)
            {
                eventArgs.Cancel = true;
                this.RecordStrike(cfg, player, tel, now, "AttackFrequency", $"Interval={intervalMs:F1}ms");
            }

            if (cfg.DetectBotLikePlay && intervalMs > 0)
            {
                tel.IntervalsMs.Add(intervalMs);
                var window = Math.Max(5, cfg.BotLikeSampleWindow);
                if (tel.IntervalsMs.Count > window)
                {
                    tel.IntervalsMs.RemoveAt(0);
                }

                if (tel.IntervalsMs.Count == window && now - tel.LastBotFlagUtc >= TimeSpan.FromMinutes(Math.Max(1, cfg.BotLikeCooldownMinutes)))
                {
                    var spread = tel.IntervalsMs.Max() - tel.IntervalsMs.Min();
                    if (spread <= cfg.BotLikeMaxJitterMs)
                    {
                        tel.LastBotFlagUtc = now;
                        AntiCheatAuditStore.Record(
                            this.StateStore,
                            cfg.FileName,
                            new AntiCheatAuditEntry
                            {
                                AtUtc = now,
                                Kind = "BotLikePlay",
                                Login = player.Account?.LoginName ?? string.Empty,
                                CharacterName = player.SelectedCharacter?.Name ?? string.Empty,
                                ActionTaken = "LoggedOnly",
                                Detail = $"Spread={spread:F2}ms",
                            },
                            cfg.MaxAuditEntries);
                        ActivityLogEmitter.EmitAntiCheatStrike(player, "BotLikePlay", details: $"Spread={spread:F2}ms");
                    }
                }
            }
        }

        tel.LastAttackUtc = now;
        return default;
    }

    /// <summary>Records an attempted attack from inside a safe zone.</summary>
    public void RecordSafeZoneAttempt(Player player, Skill? skill)
    {
        var cfg = this.Configuration;
        if (cfg is not { Enabled: true, LogSafeZoneAttempts: true })
        {
            return;
        }

        var now = player.GameContext.Clock.UtcNow;
        var tel = this._telemetry.GetValue(player, _ => new());
        var cooldown = TimeSpan.FromSeconds(Math.Max(1, cfg.SafeZoneLogCooldownSeconds));
        if (tel.LastSafeZoneLogUtc != DateTime.MinValue && now - tel.LastSafeZoneLogUtc < cooldown)
        {
            return;
        }

        tel.LastSafeZoneLogUtc = now;
        AntiCheatAuditStore.Record(
            this.StateStore,
            cfg.FileName,
            new AntiCheatAuditEntry
            {
                AtUtc = now,
                Kind = "SafeZoneAttack",
                Login = player.Account?.LoginName ?? string.Empty,
                CharacterName = player.SelectedCharacter?.Name ?? string.Empty,
                ActionTaken = "Blocked",
                Detail = skill is null ? "BasicAttack" : $"Skill:{skill.Number}",
            },
            cfg.MaxAuditEntries);
        ActivityLogEmitter.EmitAntiCheatStrike(player, "SafeZoneAttack", details: skill is null ? "BasicAttack" : $"Skill:{skill.Number}");
    }

    /// <summary>Records packet volume for flood detection (log-only).</summary>
    public void RecordPacketSample(Player player, DateTime utcNow)
    {
        var cfg = this.Configuration;
        if (cfg is not { Enabled: true, DetectPacketFlood: true })
        {
            return;
        }

        var tel = this._telemetry.GetValue(player, _ => new());
        var winSecs = Math.Max(1, cfg.PacketFloodWindowSeconds);
        if (tel.PacketWindowStartUtc == DateTime.MinValue || utcNow - tel.PacketWindowStartUtc >= TimeSpan.FromSeconds(winSecs))
        {
            if (tel.PacketsInWindow > cfg.PacketFloodMaxPacketsPerWindow)
            {
                tel.SustainedFloodWindows++;
                if (tel.SustainedFloodWindows >= Math.Max(1, cfg.PacketFloodSustainedWindows))
                {
                    tel.SustainedFloodWindows = 0;
                    AntiCheatAuditStore.Record(
                        this.StateStore,
                        cfg.FileName,
                        new AntiCheatAuditEntry
                        {
                            AtUtc = utcNow,
                            Kind = "PacketFlood",
                            Login = player.Account?.LoginName ?? string.Empty,
                            CharacterName = player.SelectedCharacter?.Name ?? string.Empty,
                            ActionTaken = "LoggedOnly",
                        },
                        cfg.MaxAuditEntries);
                    ActivityLogEmitter.EmitAntiCheatStrike(player, "PacketFlood", details: "LoggedOnly");
                }
            }
            else
            {
                tel.SustainedFloodWindows = 0;
            }

            tel.PacketWindowStartUtc = utcNow;
            tel.PacketsInWindow = 0;
        }

        tel.PacketsInWindow++;
    }

    private void RecordStrike(AntiCheatConfiguration cfg, Player player, PlayerTelemetry tel, DateTime now, string kind, string detail)
    {
        var cutoff = now - TimeSpan.FromMinutes(Math.Max(1, cfg.StrikeWindowMinutes));
        tel.StrikesUtc.RemoveAll(t => t < cutoff);
        tel.StrikesUtc.Add(now);

        if (cfg.StrikesBeforeDisconnect > 0 && tel.StrikesUtc.Count >= cfg.StrikesBeforeDisconnect)
        {
            tel.StrikesUtc.Clear();
            AntiCheatAuditStore.Record(
                this.StateStore,
                cfg.FileName,
                new AntiCheatAuditEntry
                {
                    AtUtc = now,
                    Kind = kind,
                    Login = player.Account?.LoginName ?? string.Empty,
                    CharacterName = player.SelectedCharacter?.Name ?? string.Empty,
                    ActionTaken = "LoggedOnly",
                    Detail = detail,
                },
                cfg.MaxAuditEntries);
            ActivityLogEmitter.EmitAntiCheatStrike(player, kind, details: detail);
        }
    }

    private sealed class PlayerTelemetry
    {
        public DateTime LastAttackUtc { get; set; } = DateTime.MinValue;

        public DateTime LastBotFlagUtc { get; set; } = DateTime.MinValue;

        public DateTime LastSafeZoneLogUtc { get; set; } = DateTime.MinValue;

        public List<double> IntervalsMs { get; } = [];

        public List<DateTime> StrikesUtc { get; } = [];

        public DateTime PacketWindowStartUtc { get; set; } = DateTime.MinValue;

        public int PacketsInWindow { get; set; }

        public int SustainedFloodWindows { get; set; }
    }
}
