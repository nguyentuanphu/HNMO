// <copyright file="PortConflictResolutionHelper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

/// <summary>A single detected port collision with bilingual guidance.</summary>
public sealed record PortConflictDetail(
    int Port,
    string ServiceRole,
    string SeasonKey,
    string MessageEn,
    string MessageVi);

/// <summary>Result of evaluating port conflicts and suggesting the next non-overlapping port block (<c>HVR-110-PORT-WIZARD</c>).</summary>
public sealed record PortConflictPlan(
    bool HasConflicts,
    IReadOnlyList<PortConflictDetail> Conflicts,
    int? SuggestedBaseOffset,
    int? SuggestedConnectServerPort,
    int? SuggestedGameServerStartPort,
    string GuidanceEn,
    string GuidanceVi);

/// <summary>
/// Port-conflict diagnostic and safe port-block planner across AdminPanel, ConnectServer (<c>44405..44706</c>),
/// and GameServer (<c>45901..45980</c>, <c>55901+</c>) ports.
/// </summary>
public static class PortConflictResolutionHelper
{
    /// <summary>Lowest unprivileged port allowed for suggestions.</summary>
    public const int MinAllowedPort = 1024;

    /// <summary>Highest valid TCP/UDP port.</summary>
    public const int MaxAllowedPort = 65535;

    /// <summary>Default GameServer block width reserved per realm.</summary>
    public const int DefaultGameServerSpan = 80;

    /// <summary>
    /// Evaluates <paramref name="requestedPorts"/> (each tagged with role and season) against <paramref name="occupiedPorts"/>
    /// and multi-realm duplicates, computing the next safe non-overlapping port block within <c>1024..65535</c>.
    /// </summary>
    public static PortConflictPlan Analyze(
        string seasonKey,
        IReadOnlyDictionary<string, int> requestedPorts,
        IReadOnlySet<int> occupiedPorts,
        int baseConnectServerPort = 44405,
        int baseGameServerStartPort = 45901,
        int gameServerSpan = DefaultGameServerSpan)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(seasonKey);
        ArgumentNullException.ThrowIfNull(requestedPorts);
        ArgumentNullException.ThrowIfNull(occupiedPorts);
        ArgumentOutOfRangeException.ThrowIfLessThan(gameServerSpan, 1);

        var conflicts = new List<PortConflictDetail>();
        var seenRequested = new Dictionary<int, string>(requestedPorts.Count);

        foreach (var (role, port) in requestedPorts.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            if (port < MinAllowedPort || port > MaxAllowedPort)
            {
                conflicts.Add(new PortConflictDetail(
                    port,
                    role,
                    seasonKey,
                    string.Create(CultureInfo.InvariantCulture, $"{role} port {port} for {seasonKey} is outside the valid range ({MinAllowedPort}..{MaxAllowedPort})."),
                    string.Create(CultureInfo.InvariantCulture, $"Cổng {role} ({port}) cho {seasonKey} nằm ngoài khoảng hợp lệ ({MinAllowedPort}..{MaxAllowedPort}).")));
                continue;
            }

            if (seenRequested.TryGetValue(port, out var firstRole))
            {
                conflicts.Add(new PortConflictDetail(
                    port,
                    role,
                    seasonKey,
                    string.Create(CultureInfo.InvariantCulture, $"Port {port} is assigned to both {firstRole} and {role} in {seasonKey}."),
                    string.Create(CultureInfo.InvariantCulture, $"Cổng {port} bị trùng giữa {firstRole} và {role} trong {seasonKey}.")));
                continue;
            }

            seenRequested[port] = role;

            if (occupiedPorts.Contains(port))
            {
                conflicts.Add(new PortConflictDetail(
                    port,
                    role,
                    seasonKey,
                    string.Create(CultureInfo.InvariantCulture, $"{role} port {port} for {seasonKey} is already in use by another process or realm."),
                    string.Create(CultureInfo.InvariantCulture, $"Cổng {role} ({port}) cho {seasonKey} đang được tiến trình hoặc season khác sử dụng.")));
            }
        }

        if (conflicts.Count == 0)
        {
            return new PortConflictPlan(
                HasConflicts: false,
                Conflicts: [],
                SuggestedBaseOffset: null,
                SuggestedConnectServerPort: null,
                SuggestedGameServerStartPort: null,
                GuidanceEn: string.Create(CultureInfo.InvariantCulture, $"All requested ports for {seasonKey} are clear."),
                GuidanceVi: string.Create(CultureInfo.InvariantCulture, $"Tất cả các cổng yêu cầu cho {seasonKey} đều trống."));
        }

        var allBlocked = new HashSet<int>(occupiedPorts);
        foreach (var p in requestedPorts.Values)
        {
            allBlocked.Add(p);
        }

        int? suggestedOffset = null;
        int? suggestedCs = null;
        int? suggestedGs = null;

        for (var offset = 100; baseGameServerStartPort + offset + gameServerSpan - 1 <= MaxAllowedPort; offset += 100)
        {
            var csCandidate = baseConnectServerPort + offset;
            var gsCandidate = baseGameServerStartPort + offset;
            if (csCandidate < MinAllowedPort || csCandidate > MaxAllowedPort || gsCandidate < MinAllowedPort)
            {
                continue;
            }

            if (allBlocked.Contains(csCandidate))
            {
                continue;
            }

            var blockClear = true;
            for (var p = gsCandidate; p < gsCandidate + gameServerSpan; p++)
            {
                if (allBlocked.Contains(p))
                {
                    blockClear = false;
                    break;
                }
            }

            if (blockClear)
            {
                suggestedOffset = offset;
                suggestedCs = csCandidate;
                suggestedGs = gsCandidate;
                break;
            }
        }

        var guidanceEn = suggestedOffset is { } off
            ? string.Create(CultureInfo.InvariantCulture, $"Detected {conflicts.Count} port conflict(s) for {seasonKey}. Switch to offset +{off} (ConnectServer {suggestedCs}, GameServer {suggestedGs}..{suggestedGs + gameServerSpan - 1}).")
            : string.Create(CultureInfo.InvariantCulture, $"Detected {conflicts.Count} port conflict(s) for {seasonKey} and no free block remains in {MinAllowedPort}..{MaxAllowedPort}. Stop the conflicting instance first.");

        var guidanceVi = suggestedOffset is { } offVi
            ? string.Create(CultureInfo.InvariantCulture, $"Phát hiện {conflicts.Count} xung đột cổng cho {seasonKey}. Hãy chuyển sang offset +{offVi} (ConnectServer {suggestedCs}, GameServer {suggestedGs}..{suggestedGs + gameServerSpan - 1}).")
            : string.Create(CultureInfo.InvariantCulture, $"Phát hiện {conflicts.Count} xung đột cổng cho {seasonKey} và không còn dải cổng trống trong {MinAllowedPort}..{MaxAllowedPort}. Hãy dừng phiên bản đang chiếm cổng trước.");

        return new PortConflictPlan(
            HasConflicts: true,
            Conflicts: conflicts,
            SuggestedBaseOffset: suggestedOffset,
            SuggestedConnectServerPort: suggestedCs,
            SuggestedGameServerStartPort: suggestedGs,
            GuidanceEn: guidanceEn,
            GuidanceVi: guidanceVi);
    }
}
