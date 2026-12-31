// <copyright file="DevQaSwarmGuard.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.DevQa;

using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;
using System.Threading;
using HNMO.Security.Core;

/// <summary>
/// Active Dev/QA bot session descriptor tracked by <see cref="DevQaSwarmGuard"/>.
/// </summary>
public sealed class DevQaBotSession
{
    /// <summary>Initializes a new instance of the <see cref="DevQaBotSession"/> class.</summary>
    public DevQaBotSession()
    {
    }

    /// <summary>Gets or sets the unique bot session identifier.</summary>
    [JsonPropertyName("sessionId")]
    public string SessionId { get; set; } = string.Empty;

    /// <summary>Gets or sets the owning lease identifier.</summary>
    [JsonPropertyName("leaseId")]
    public string LeaseId { get; set; } = string.Empty;

    /// <summary>Gets or sets a value indicating whether the bot is rendered live in-world (<see langword="true"/>) or headless swarm (<see langword="false"/>).</summary>
    [JsonPropertyName("isVisible")]
    public bool IsVisible { get; set; }

    /// <summary>Gets or sets the UTC timestamp when the bot session started.</summary>
    [JsonPropertyName("startedAtUtc")]
    public DateTimeOffset StartedAtUtc { get; set; }
}

/// <summary>
/// Result of attempting to register or spawn a Dev/QA bot session.
/// </summary>
public sealed class DevQaSpawnDecision
{
    /// <summary>Initializes a new instance of the <see cref="DevQaSpawnDecision"/> class.</summary>
    public DevQaSpawnDecision()
    {
    }

    /// <summary>Gets or sets a value indicating whether the bot spawn is permitted.</summary>
    [JsonPropertyName("allowed")]
    public bool Allowed { get; set; }

    /// <summary>Gets or sets the machine-readable rejection code when denied.</summary>
    [JsonPropertyName("errorCode")]
    public string? ErrorCode { get; set; }

    /// <summary>Gets or sets the localized English status message.</summary>
    [JsonPropertyName("messageEn")]
    public string MessageEn { get; set; } = string.Empty;

    /// <summary>Gets or sets the localized Vietnamese status message.</summary>
    [JsonPropertyName("messageVi")]
    public string MessageVi { get; set; } = string.Empty;

    /// <summary>Creates an allowed spawn decision.</summary>
    /// <returns>An allowed <see cref="DevQaSpawnDecision"/>.</returns>
    public static DevQaSpawnDecision Allow()
        => new()
        {
            Allowed = true,
            ErrorCode = null,
            MessageEn = "Dev/QA bot session permitted.",
            MessageVi = "Phiên bot Dev/QA được phép chạy.",
        };

    /// <summary>Creates a denied spawn decision.</summary>
    /// <param name="errorCode">Machine-readable error code.</param>
    /// <param name="messageEn">Localized English message.</param>
    /// <param name="messageVi">Localized Vietnamese message.</param>
    /// <returns>A denied <see cref="DevQaSpawnDecision"/>.</returns>
    public static DevQaSpawnDecision Deny(string errorCode, string messageEn, string messageVi)
        => new()
        {
            Allowed = false,
            ErrorCode = errorCode,
            MessageEn = messageEn,
            MessageVi = messageVi,
        };
}

/// <summary>
/// Enforces Dev/QA Bot Studio caps (<c>maxVisibleBots</c> <c>1..5</c>, <c>maxSwarmBots</c> <c>10..50</c>),
/// tracks active bot sessions, immediately despawns all active bots on Hub revoke or expiry, and hard-locks
/// isolated test speed multipliers <c>OFF</c> on production hosts.
/// </summary>
public sealed class DevQaSwarmGuard
{
    private readonly Lock _sync = new();
    private readonly Dictionary<string, DevQaBotSession> _activeSessions = new(StringComparer.Ordinal);
    private readonly Action<IReadOnlyList<DevQaBotSession>, string>? _onDespawnAll;
    private DevQaLeasePayload? _activeLease;

    /// <summary>
    /// Initializes a new instance of the <see cref="DevQaSwarmGuard"/> class.
    /// </summary>
    /// <param name="isIsolatedTestMode">Whether the host is running in explicit isolated test mode (never <see langword="true"/> on production hosts).</param>
    /// <param name="onDespawnAll">Optional callback invoked immediately when active bots are stopped/despawned on revoke or expiry.</param>
    public DevQaSwarmGuard(
        bool isIsolatedTestMode = false,
        Action<IReadOnlyList<DevQaBotSession>, string>? onDespawnAll = null)
    {
        this.IsIsolatedTestMode = isIsolatedTestMode;
        this._onDespawnAll = onDespawnAll;
    }

    /// <summary>Gets a value indicating whether this host is explicitly running in isolated test mode.</summary>
    public bool IsIsolatedTestMode { get; }

    /// <summary>Gets the count of currently active visible bots.</summary>
    public int ActiveVisibleBotCount
    {
        get
        {
            lock (this._sync)
            {
                var count = 0;
                foreach (var session in this._activeSessions.Values)
                {
                    if (session.IsVisible)
                    {
                        count++;
                    }
                }

                return count;
            }
        }
    }

    /// <summary>Gets the count of currently active headless swarm bots.</summary>
    public int ActiveSwarmBotCount
    {
        get
        {
            lock (this._sync)
            {
                var count = 0;
                foreach (var session in this._activeSessions.Values)
                {
                    if (!session.IsVisible)
                    {
                        count++;
                    }
                }

                return count;
            }
        }
    }

    /// <summary>Gets the total count of active Dev/QA bot sessions.</summary>
    public int TotalActiveBotCount
    {
        get
        {
            lock (this._sync)
            {
                return this._activeSessions.Count;
            }
        }
    }

    /// <summary>Gets a value indicating whether an active non-revoked lease is currently loaded.</summary>
    public bool HasActiveLease
    {
        get
        {
            lock (this._sync)
            {
                return this._activeLease is not null;
            }
        }
    }

    /// <summary>
    /// Determines whether isolated test mode is enabled via explicit environment marker (<c>HNMO_DEVELOPER_HUB=off</c> and <c>HNMO_ISOLATED_TEST_MODE=1</c>).
    /// Production hosts always return <see langword="false"/>.
    /// </summary>
    /// <returns><see langword="true"/> only when explicitly running in isolated test mode.</returns>
    public static bool IsIsolatedTestModeFromEnvironment()
    {
        var hubMode = Environment.GetEnvironmentVariable("HNMO_DEVELOPER_HUB");
        var testMarker = Environment.GetEnvironmentVariable("HNMO_ISOLATED_TEST_MODE");
        return string.Equals(hubMode, "off", StringComparison.OrdinalIgnoreCase)
            && string.Equals(testMarker, "1", StringComparison.Ordinal);
    }

    /// <summary>
    /// Applies a lease verification result. If invalid, revoked, or expired, immediately stops and despawns
    /// all active Dev/QA bot sessions.
    /// </summary>
    /// <param name="verificationResult">Latest verification result from <see cref="DevQaLeaseVerifier"/>.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns>The list of bot sessions despawned if the lease was rejected, revoked, or expired.</returns>
    public IReadOnlyList<DevQaBotSession> ApplyVerificationResult(DevQaLeaseValidationResult? verificationResult, DateTimeOffset nowUtc)
    {
        if (verificationResult is null
            || !verificationResult.IsValid
            || verificationResult.Payload is null
            || verificationResult.Payload.Revoked
            || nowUtc >= verificationResult.Payload.ExpiresAtUtc)
        {
            var reason = verificationResult?.ErrorCode ?? "DQB_LEASE_INACTIVE";
            return this.RevokeAndDespawnAll(reason);
        }

        lock (this._sync)
        {
            this._activeLease = verificationResult.Payload;
            return Array.Empty<DevQaBotSession>();
        }
    }

    /// <summary>
    /// Immediately clears the active lease and stops/despawns all active visible and swarm bots.
    /// </summary>
    /// <param name="reasonCode">Machine-readable reason code (e.g. <c>DQB_LEASE_REVOKED</c>).</param>
    /// <returns>Snapshot of despawned bot sessions.</returns>
    public IReadOnlyList<DevQaBotSession> RevokeAndDespawnAll(string reasonCode = "DQB_LEASE_REVOKED")
    {
        List<DevQaBotSession> despawned;
        lock (this._sync)
        {
            this._activeLease = null;
            if (this._activeSessions.Count == 0)
            {
                return Array.Empty<DevQaBotSession>();
            }

            despawned = new List<DevQaBotSession>(this._activeSessions.Values);
            this._activeSessions.Clear();
        }

        this._onDespawnAll?.Invoke(despawned, reasonCode);
        return despawned;
    }

    /// <summary>
    /// Attempts to register and start a Dev/QA bot session under the active lease bounds
    /// (<c>maxVisibleBots</c> <c>1..5</c>, <c>maxSwarmBots</c> <c>10..50</c>).
    /// Automatically despawns all bots if the active lease has expired.
    /// </summary>
    /// <param name="sessionId">Unique bot session identifier.</param>
    /// <param name="isVisible"><see langword="true"/> for visible in-world bot; <see langword="false"/> for headless swarm bot.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    /// <returns>A <see cref="DevQaSpawnDecision"/> indicating whether the spawn is permitted.</returns>
    public DevQaSpawnDecision TryStartBotSession(string sessionId, bool isVisible, DateTimeOffset nowUtc)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return DevQaSpawnDecision.Deny(
                "DQB_SESSION_ID_REQUIRED",
                "Bot session identifier is required.",
                "Thiếu mã phiên bot.");
        }

        var trimmedId = sessionId.Trim();
        var expired = false;
        DevQaSpawnDecision? decision = null;

        lock (this._sync)
        {
            if (this._activeLease is null || this._activeLease.Revoked)
            {
                return DevQaSpawnDecision.Deny(
                    "DQB_NO_ACTIVE_LEASE",
                    "No active Dev/QA lease; Bot Studio is disabled.",
                    "Không có giấy phép Dev/QA đang hoạt động; Bot Studio đang tắt.");
            }

            if (nowUtc >= this._activeLease.ExpiresAtUtc)
            {
                expired = true;
            }
            else if (this._activeSessions.ContainsKey(trimmedId))
            {
                return DevQaSpawnDecision.Deny(
                    "DQB_DUPLICATE_SESSION",
                    "Bot session is already active.",
                    "Phiên bot đã đang hoạt động.");
            }
            else
            {
                var clampedMaxVisible = Math.Clamp(
                    this._activeLease.MaxVisibleBots,
                    DevQaLeaseVerifier.MinVisibleBots,
                    DevQaLeaseVerifier.MaxVisibleBotsLimit);
                var clampedMaxSwarm = Math.Clamp(
                    this._activeLease.MaxSwarmBots,
                    DevQaLeaseVerifier.MinSwarmBots,
                    DevQaLeaseVerifier.MaxSwarmBotsLimit);

                if (isVisible)
                {
                    var currentVisible = 0;
                    foreach (var s in this._activeSessions.Values)
                    {
                        if (s.IsVisible)
                        {
                            currentVisible++;
                        }
                    }

                    if (currentVisible >= clampedMaxVisible)
                    {
                        decision = DevQaSpawnDecision.Deny(
                            "DQB_VISIBLE_CAP_REACHED",
                            $"Visible bot cap ({clampedMaxVisible}) reached.",
                            $"Đã đạt giới hạn bot hiển thị ({clampedMaxVisible}).");
                    }
                }
                else
                {
                    var currentSwarm = 0;
                    foreach (var s in this._activeSessions.Values)
                    {
                        if (!s.IsVisible)
                        {
                            currentSwarm++;
                        }
                    }

                    if (currentSwarm >= clampedMaxSwarm)
                    {
                        decision = DevQaSpawnDecision.Deny(
                            "DQB_SWARM_CAP_REACHED",
                            $"Swarm bot cap ({clampedMaxSwarm}) reached.",
                            $"Đã đạt giới hạn bot swarm ({clampedMaxSwarm}).");
                    }
                }

                if (decision is null)
                {
                    this._activeSessions[trimmedId] = new DevQaBotSession
                    {
                        SessionId = trimmedId,
                        LeaseId = this._activeLease.LeaseId,
                        IsVisible = isVisible,
                        StartedAtUtc = nowUtc,
                    };
                    decision = DevQaSpawnDecision.Allow();
                }
            }
        }

        if (expired)
        {
            this.RevokeAndDespawnAll("DQB_LEASE_EXPIRED");
            return DevQaSpawnDecision.Deny(
                "DQB_LEASE_EXPIRED",
                "Dev/QA lease has expired; all active bots were stopped.",
                "Giấy phép Dev/QA đã hết hạn; toàn bộ bot đã bị dừng.");
        }

        return decision!;
    }

    /// <summary>
    /// Stops and removes a single bot session by <paramref name="sessionId"/>.
    /// </summary>
    /// <param name="sessionId">Bot session identifier.</param>
    /// <returns><see langword="true"/> if the session existed and was removed.</returns>
    public bool StopBotSession(string sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return false;
        }

        lock (this._sync)
        {
            return this._activeSessions.Remove(sessionId.Trim());
        }
    }

    /// <summary>
    /// Returns whether the isolated test speed multiplier is permitted.
    /// Hard-locked <see langword="false"/> on production hosts regardless of lease flags.
    /// </summary>
    /// <param name="lease">Optional lease payload (uses active lease if <see langword="null"/>).</param>
    /// <returns><see langword="true"/> only when <see cref="IsIsolatedTestMode"/> is <see langword="true"/> and the lease permits it.</returns>
    public bool IsIsolatedTestSpeedMultiplierAllowed(DevQaLeasePayload? lease = null)
    {
        if (!this.IsIsolatedTestMode)
        {
            return false;
        }

        var effectiveLease = lease;
        if (effectiveLease is null)
        {
            lock (this._sync)
            {
                effectiveLease = this._activeLease;
            }
        }

        return effectiveLease is not null
            && !effectiveLease.Revoked
            && effectiveLease.AllowIsolatedTestSpeedMultiplier;
    }

    /// <summary>
    /// Computes the effective simulation speed multiplier.
    /// Always returns <c>1.0</c> on production hosts even if the lease sets <c>allowIsolatedTestSpeedMultiplier: true</c>
    /// and <paramref name="requestedMultiplier"/> &gt; 1.0.
    /// </summary>
    /// <param name="requestedMultiplier">Requested speed multiplier (clamped to <c>1.0..10.0</c> in isolated test mode).</param>
    /// <param name="lease">Optional lease payload (uses active lease if <see langword="null"/>).</param>
    /// <returns><c>1.0</c> on production hosts or when disallowed; otherwise the clamped multiplier.</returns>
    public double GetEffectiveSpeedMultiplier(double requestedMultiplier, DevQaLeasePayload? lease = null)
    {
        if (!this.IsIsolatedTestSpeedMultiplierAllowed(lease)
            || double.IsNaN(requestedMultiplier)
            || double.IsInfinity(requestedMultiplier)
            || requestedMultiplier <= 1.0)
        {
            return 1.0;
        }

        return Math.Clamp(requestedMultiplier, 1.0, 10.0);
    }
}
