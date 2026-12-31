// <copyright file="MultiVpsTopologyValidator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

/// <summary>TLS mode for PostgreSQL connections across VPS nodes.</summary>
public enum PgSslMode
{
    /// <summary>Unencrypted plaintext PostgreSQL connection.</summary>
    Disable = 0,

    /// <summary>Prefer TLS when available (not strict).</summary>
    Prefer = 1,

    /// <summary>Require TLS encryption.</summary>
    Require = 2,

    /// <summary>Require TLS and verify server certificate against CA and hostname.</summary>
    VerifyFull = 3,
}

/// <summary>Descriptor of one VPS node in a multi-node HNMO deployment (<c>HVR-110-MULTI-VPS-VALIDATOR</c>).</summary>
public sealed record VpsNodeTopologySpec(
    string NodeName,
    string HostAddress,
    string DatabaseHost,
    PgSslMode DatabaseSslMode,
    IReadOnlyList<int> GameServerIds,
    int ConnectServerPort,
    int GameServerStartPort,
    int GameServerPortCount,
    int RealmCount);

/// <summary>Deterministic validation issue for multi-VPS topology.</summary>
public sealed record TopologyValidationIssue(
    string Code,
    string MessageEn,
    string MessageVi);

/// <summary>Result of validating a multi-VPS HNMO topology.</summary>
public sealed record MultiVpsValidationResult(
    bool IsValid,
    IReadOnlyList<TopologyValidationIssue> Issues,
    Pg16PoolBudgetResult PoolBudget);

/// <summary>
/// Validates multi-node HNMO deployments (Primary DB + Hub/Admin + Secondary GameServer nodes):
/// enforces <c>SslMode=Require/VerifyFull</c> on non-loopback PG hosts, detects duplicate GameServer IDs
/// and overlapping port ranges on the same host, and validates cross-node PG16 pool budgeting.
/// </summary>
public static class MultiVpsTopologyValidator
{
    /// <summary>Validates <paramref name="nodes"/> against <paramref name="pgMaxConnections"/>.</summary>
    public static MultiVpsValidationResult Validate(
        IReadOnlyList<VpsNodeTopologySpec> nodes,
        int pgMaxConnections)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentOutOfRangeException.ThrowIfLessThan(pgMaxConnections, 1);

        var issues = new List<TopologyValidationIssue>();
        var seenServerIds = new Dictionary<int, string>();
        var portsByHost = new Dictionary<string, HashSet<int>>(StringComparer.OrdinalIgnoreCase);

        var totalRealms = 0;

        foreach (var node in nodes)
        {
            totalRealms += Math.Max(0, node.RealmCount);

            // 1. Enforce TLS/SSL on non-loopback PostgreSQL hosts
            if (!IsLoopbackHost(node.DatabaseHost)
                && node.DatabaseSslMode is not (PgSslMode.Require or PgSslMode.VerifyFull))
            {
                issues.Add(new TopologyValidationIssue(
                    "remote_pg_tls_required",
                    string.Create(CultureInfo.InvariantCulture, $"Node '{node.NodeName}' connects to remote PostgreSQL '{node.DatabaseHost}' without SslMode=Require/VerifyFull."),
                    string.Create(CultureInfo.InvariantCulture, $"Node '{node.NodeName}' kết nối tới PostgreSQL từ xa '{node.DatabaseHost}' nhưng chưa bật SslMode=Require/VerifyFull.")));
            }

            // 2. Detect duplicate GameServer IDs across all nodes
            foreach (var gsId in node.GameServerIds)
            {
                if (seenServerIds.TryGetValue(gsId, out var ownerNode))
                {
                    issues.Add(new TopologyValidationIssue(
                        "duplicate_gameserver_id",
                        string.Create(CultureInfo.InvariantCulture, $"Duplicate GameServer ID {gsId} on '{node.NodeName}' (already assigned to '{ownerNode}')."),
                        string.Create(CultureInfo.InvariantCulture, $"Trùng GameServer ID {gsId} trên '{node.NodeName}' (đã gán cho '{ownerNode}').")));
                }
                else
                {
                    seenServerIds[gsId] = node.NodeName;
                }
            }

            // 3. Detect overlapping ports on the same HostAddress
            if (!portsByHost.TryGetValue(node.HostAddress, out var hostPorts))
            {
                hostPorts = new HashSet<int>();
                portsByHost[node.HostAddress] = hostPorts;
            }

            if (node.ConnectServerPort > 0 && !hostPorts.Add(node.ConnectServerPort))
            {
                issues.Add(new TopologyValidationIssue(
                    "overlapping_port_range",
                    string.Create(CultureInfo.InvariantCulture, $"ConnectServer port {node.ConnectServerPort} on '{node.HostAddress}' overlaps with another node."),
                    string.Create(CultureInfo.InvariantCulture, $"Cổng ConnectServer {node.ConnectServerPort} trên '{node.HostAddress}' bị trùng với node khác.")));
            }

            for (var p = node.GameServerStartPort; p < node.GameServerStartPort + node.GameServerPortCount; p++)
            {
                if (!hostPorts.Add(p))
                {
                    issues.Add(new TopologyValidationIssue(
                        "overlapping_port_range",
                        string.Create(CultureInfo.InvariantCulture, $"GameServer port {p} on '{node.HostAddress}' ({node.NodeName}) overlaps with another node."),
                        string.Create(CultureInfo.InvariantCulture, $"Cổng GameServer {p} trên '{node.HostAddress}' ({node.NodeName}) bị trùng với node khác.")));
                    break;
                }
            }
        }

        // 4. Cross-node PG16 connection pool budget
        var poolBudget = DatabaseConnectionLimits.EvaluatePg16PoolBudget(totalRealms, pgMaxConnections, includeSharedHost: true);
        if (poolBudget.ExceedsCapacity)
        {
            issues.Add(new TopologyValidationIssue(
                "cross_node_pg16_pool_exhaustion",
                poolBudget.WarningEn ?? "Cross-node PG16 pool budget exceeded.",
                poolBudget.WarningVi ?? "Vượt quá ngân sách kết nối PG16 liên node."));
        }

        return new MultiVpsValidationResult(issues.Count == 0, issues, poolBudget);
    }

    private static bool IsLoopbackHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host))
        {
            return false;
        }

        var trimmed = host.Trim();
        return trimmed.Equals("localhost", StringComparison.OrdinalIgnoreCase)
               || trimmed.Equals("127.0.0.1", StringComparison.Ordinal)
               || trimmed.Equals("::1", StringComparison.Ordinal);
    }
}
