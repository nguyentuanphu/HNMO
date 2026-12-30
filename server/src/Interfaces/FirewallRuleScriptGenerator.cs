// <copyright file="FirewallRuleScriptGenerator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

#nullable enable

namespace HNMO.Interfaces;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

/// <summary>Result of generating safe Windows Firewall and Linux <c>ufw</c> scripts (<c>HVR-110-FIREWALL-GEN</c>).</summary>
public sealed record FirewallRuleScriptResult(
    bool Succeeded,
    IReadOnlyList<int> AllowedPublicPorts,
    string? PowerShellScript,
    string? UfwScript,
    string? ErrorCode,
    string MessageEn,
    string MessageVi);

/// <summary>
/// Deterministic generator of copy-paste PowerShell (<c>New-NetFirewallRule</c>) and Linux (<c>ufw allow</c>) rules
/// strictly for enabled public ports (Web HTTP + enabled ConnectServer/GameServer ports).
/// Explicitly refuses to open PostgreSQL (<c>5432</c>/custom DB port), AdminPanel (<c>127.0.0.1</c>), or internal WebBridge ports.
/// </summary>
public static class FirewallRuleScriptGenerator
{
    private static readonly HashSet<int> ForbiddenPublicPorts = [5432, 56932, 59932, 47390];

    /// <summary>
    /// Generates safe PowerShell and <c>ufw</c> scripts for <paramref name="settings"/> and <paramref name="requestedPublicPorts"/>.
    /// </summary>
    public static FirewallRuleScriptResult Generate(
        HostSettings settings,
        IReadOnlyList<int>? requestedPublicPorts = null)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var enabledSeasons = HnmoSeasonInstance.EnabledPlayableSeasons(settings);
        var forbidden = new HashSet<int>(ForbiddenPublicPorts)
        {
            settings.DatabasePort,
            settings.AdminPort,
        };

        var portsToOpen = new SortedSet<int>();
        if (requestedPublicPorts is { Count: > 0 })
        {
            foreach (var port in requestedPublicPorts)
            {
                if (port < 80 || port > 65535)
                {
                    return Fail(
                        "invalid_port",
                        string.Create(CultureInfo.InvariantCulture, $"Refused: port {port} is outside valid range."),
                        string.Create(CultureInfo.InvariantCulture, $"Từ chối: cổng {port} nằm ngoài khoảng hợp lệ."));
                }

                if (forbidden.Contains(port))
                {
                    return Fail(
                        "forbidden_internal_or_db_port",
                        string.Create(CultureInfo.InvariantCulture, $"Refused: port {port} is a PostgreSQL, AdminPanel, or internal WebBridge port and must never be opened to public 0.0.0.0/0."),
                        string.Create(CultureInfo.InvariantCulture, $"Từ chối: cổng {port} là cổng PostgreSQL, Trang Quản Trị hoặc WebBridge nội bộ, tuyệt đối không được mở công khai."));
                }

                portsToOpen.Add(port);
            }
        }
        else
        {
            portsToOpen.Add(settings.WebPort);
            var allocations = SeasonSlotAllocationPlanner.Allocate(enabledSeasons);
            foreach (var slot in allocations)
            {
                portsToOpen.Add(slot.ConnectServerPort);
                portsToOpen.Add(slot.GameServerStartPort);
            }
        }

        var ps = new StringBuilder();
        var ufw = new StringBuilder();

        foreach (var port in portsToOpen)
        {
            ps.AppendLine(string.Create(CultureInfo.InvariantCulture, $"New-NetFirewallRule -DisplayName \"HNMO TCP {port}\" -Direction Inbound -Protocol TCP -LocalPort {port} -Action Allow"));
            ufw.AppendLine(string.Create(CultureInfo.InvariantCulture, $"sudo ufw allow {port}/tcp comment 'HNMO'"));
        }

        var list = portsToOpen.ToArray();
        return new FirewallRuleScriptResult(
            Succeeded: true,
            AllowedPublicPorts: list,
            PowerShellScript: ps.ToString(),
            UfwScript: ufw.ToString(),
            ErrorCode: null,
            MessageEn: string.Create(CultureInfo.InvariantCulture, $"Generated firewall rules for {list.Length} public port(s) across {enabledSeasons.Count} enabled realm(s). DB/Admin/WebBridge ports kept private."),
            MessageVi: string.Create(CultureInfo.InvariantCulture, $"Đã tạo lệnh tường lửa cho {list.Length} cổng công khai ({enabledSeasons.Count} season đang bật). Các cổng DB/Admin/WebBridge được giữ riêng tư."));
    }

    private static FirewallRuleScriptResult Fail(string code, string en, string vi) =>
        new(false, [], null, null, code, en, vi);
}
