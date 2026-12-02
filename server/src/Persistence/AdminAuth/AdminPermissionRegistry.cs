// <copyright file="AdminPermissionRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.AdminAuth;

using System.Security.Claims;

/// <summary>Access level for an admin permission category.</summary>
public enum AdminPermissionLevel
{
    /// <summary>No access.</summary>
    None = 0,

    /// <summary>Read-only access.</summary>
    View = 1,

    /// <summary>Read and write/execute access.</summary>
    Change = 2,
}

/// <summary>Describes one permission in the unified RBAC registry.</summary>
/// <param name="Id">Stable permission identifier.</param>
/// <param name="Category">Menu category key.</param>
/// <param name="NameEn">English label.</param>
/// <param name="NameVi">Vietnamese label.</param>
public sealed record AdminPermissionDefinition(
    string Id,
    string Category,
    string NameEn,
    string NameVi);

/// <summary>Describes a copyable role template.</summary>
/// <param name="Key">Template key.</param>
/// <param name="NameEn">English name.</param>
/// <param name="NameVi">Vietnamese name.</param>
/// <param name="Grants">Permission grants.</param>
public sealed record AdminRoleTemplate(
    string Key,
    string NameEn,
    string NameVi,
    IReadOnlyDictionary<string, AdminPermissionLevel> Grants);

/// <summary>
/// Single source of truth for all admin permissions, built-in roles, and starter templates.
/// </summary>
public static class AdminPermissionRegistry
{
    /// <summary>Server status, start/stop, configuration, and worlds.</summary>
    public const string Server = "server";

    /// <summary>Accounts, characters, bans, and player management.</summary>
    public const string Players = "players";

    /// <summary>Money pages: Market, Escrow, Bank top-ups, VIP, Milestones.</summary>
    public const string Economy = "economy";

    /// <summary>CashShop coin grants and website coin bridge.</summary>
    public const string CashShop = "cashshop";

    /// <summary>Server control, updates, crash watch, and backup/restore.</summary>
    public const string Control = "control";

    /// <summary>Activity logs, chat logs, retention, and error reports.</summary>
    public const string Logs = "logs";

    /// <summary>Team members, roles, permissions, and API keys.</summary>
    public const string Team = "team";

    /// <summary>Claim type storing effective RBAC permissions as <c>{permissionId}:{level}</c>.</summary>
    public const string PermissionClaimType = "hnmo:perm";

    /// <summary>All defined permission categories.</summary>
    public static IReadOnlyList<AdminPermissionDefinition> All { get; } =
    [
        new(Server, "Operations", "Server & worlds", "Máy chủ & thế giới"),
        new(Players, "Players", "Players & accounts", "Người chơi & tài khoản"),
        new(Economy, "Economy", "Economy & money pages", "Kinh tế & thanh toán"),
        new(CashShop, "Economy", "CashShop coin grants", "Cấp coin CashShop"),
        new(Control, "System", "Server control & updates", "Điều khiển & cập nhật"),
        new(Logs, "Audit", "Logs & error reports", "Nhật ký & báo lỗi"),
        new(Team, "Security", "Team & permissions", "Nhóm & phân quyền"),
    ];

    /// <summary>Built-in role permission maps (Viewer, Operator, Administrator, CashShop).</summary>
    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, AdminPermissionLevel>> BuiltInRoleGrants { get; } =
        new Dictionary<string, IReadOnlyDictionary<string, AdminPermissionLevel>>(StringComparer.OrdinalIgnoreCase)
        {
            [AdminRoles.Viewer] = new Dictionary<string, AdminPermissionLevel>(StringComparer.Ordinal)
            {
                [Server] = AdminPermissionLevel.View,
                [Players] = AdminPermissionLevel.View,
                [Economy] = AdminPermissionLevel.View,
                [Logs] = AdminPermissionLevel.View,
            },
            [AdminRoles.Operator] = new Dictionary<string, AdminPermissionLevel>(StringComparer.Ordinal)
            {
                [Server] = AdminPermissionLevel.Change,
                [Players] = AdminPermissionLevel.Change,
                [Economy] = AdminPermissionLevel.View,
                [Logs] = AdminPermissionLevel.Change,
            },
            [AdminRoles.Administrator] = All.ToDictionary(p => p.Id, _ => AdminPermissionLevel.Change, StringComparer.Ordinal),
            [AdminRoles.CashShop] = new Dictionary<string, AdminPermissionLevel>(StringComparer.Ordinal)
            {
                [CashShop] = AdminPermissionLevel.Change,
            },
        };

    /// <summary>Starter templates that can be copied and edited in Team &amp; permissions.</summary>
    public static IReadOnlyList<AdminRoleTemplate> Templates { get; } =
    [
        new(
            "support",
            "Support",
            "Hỗ trợ",
            new Dictionary<string, AdminPermissionLevel>(StringComparer.Ordinal)
            {
                [Server] = AdminPermissionLevel.View,
                [Players] = AdminPermissionLevel.Change,
                [Economy] = AdminPermissionLevel.View,
                [Logs] = AdminPermissionLevel.View,
            }),
        new(
            "moderator",
            "Moderator",
            "Điều hành viên",
            new Dictionary<string, AdminPermissionLevel>(StringComparer.Ordinal)
            {
                [Server] = AdminPermissionLevel.View,
                [Players] = AdminPermissionLevel.Change,
                [Logs] = AdminPermissionLevel.View,
            }),
        new(
            "event-manager",
            "Event manager",
            "Quản lý sự kiện",
            new Dictionary<string, AdminPermissionLevel>(StringComparer.Ordinal)
            {
                [Server] = AdminPermissionLevel.Change,
                [Players] = AdminPermissionLevel.View,
            }),
        new(
            "accountant",
            "Accountant",
            "Kế toán",
            new Dictionary<string, AdminPermissionLevel>(StringComparer.Ordinal)
            {
                [Players] = AdminPermissionLevel.View,
                [Economy] = AdminPermissionLevel.Change,
                [CashShop] = AdminPermissionLevel.Change,
                [Logs] = AdminPermissionLevel.View,
            }),
    ];

    /// <summary>Computes additive effective permissions across a set of grant maps (highest level wins).</summary>
    /// <param name="grantMaps">Grant maps from all assigned roles.</param>
    /// <returns>Merged permission map.</returns>
    public static IReadOnlyDictionary<string, AdminPermissionLevel> MergeAdditive(
        IEnumerable<IReadOnlyDictionary<string, AdminPermissionLevel>> grantMaps)
    {
        var merged = new Dictionary<string, AdminPermissionLevel>(StringComparer.Ordinal);
        foreach (var map in grantMaps)
        {
            foreach (var (perm, level) in map)
            {
                if (!merged.TryGetValue(perm, out var current) || level > current)
                {
                    merged[perm] = level;
                }
            }
        }

        return merged;
    }

    /// <summary>Resolves effective permissions directly from a legacy CSV roles string.</summary>
    /// <param name="csvRoles">Comma-separated role names.</param>
    /// <returns>Merged permission map.</returns>
    public static IReadOnlyDictionary<string, AdminPermissionLevel> FromCsvRoles(string? csvRoles)
    {
        if (string.IsNullOrWhiteSpace(csvRoles))
        {
            return new Dictionary<string, AdminPermissionLevel>(StringComparer.Ordinal);
        }

        var maps = new List<IReadOnlyDictionary<string, AdminPermissionLevel>>();
        foreach (var raw in csvRoles.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            foreach (var effective in AdminRoles.GetEffectiveRoles(raw))
            {
                if (BuiltInRoleGrants.TryGetValue(effective, out var map))
                {
                    maps.Add(map);
                }
            }
        }

        return MergeAdditive(maps);
    }

    /// <summary>Creates claims representing an effective permission map.</summary>
    /// <param name="permissions">Effective permissions.</param>
    /// <returns>Permission claims.</returns>
    public static IEnumerable<Claim> CreatePermissionClaims(IReadOnlyDictionary<string, AdminPermissionLevel> permissions) =>
        permissions
            .Where(kv => kv.Value != AdminPermissionLevel.None)
            .OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => new Claim(PermissionClaimType, $"{kv.Key}:{(int)kv.Value}"));

    /// <summary>Parses effective permissions from a principal's claims, falling back to role claims when no permission claims exist.</summary>
    /// <param name="principal">The claims principal.</param>
    /// <returns>Merged permission map.</returns>
    public static IReadOnlyDictionary<string, AdminPermissionLevel> GetPermissions(ClaimsPrincipal? principal)
    {
        if (principal?.Identity?.IsAuthenticated is not true)
        {
            return new Dictionary<string, AdminPermissionLevel>(StringComparer.Ordinal);
        }

        var permClaims = principal.FindAll(PermissionClaimType).ToList();
        if (permClaims.Count > 0)
        {
            var map = new Dictionary<string, AdminPermissionLevel>(StringComparer.Ordinal);
            foreach (var claim in permClaims)
            {
                var sep = claim.Value.IndexOf(':', StringComparison.Ordinal);
                if (sep <= 0 || !int.TryParse(claim.Value.AsSpan(sep + 1), out var rawLevel))
                {
                    continue;
                }

                var permId = claim.Value[..sep];
                var level = (AdminPermissionLevel)rawLevel;
                if (level != AdminPermissionLevel.None && (!map.TryGetValue(permId, out var cur) || level > cur))
                {
                    map[permId] = level;
                }
            }

            return map;
        }

        // Only fall back to role claims when the principal has no explicit permission claims marker.
        if (principal.HasClaim(c => c.Type == PermissionClaimType + ":empty"))
        {
            return new Dictionary<string, AdminPermissionLevel>(StringComparer.Ordinal);
        }

        var roles = principal.FindAll(ClaimTypes.Role).Select(c => c.Value);
        return FromCsvRoles(string.Join(',', roles));
    }

    /// <summary>Checks whether a permission map satisfies the required permission and minimum level.</summary>
    /// <param name="permissions">Effective permission map.</param>
    /// <param name="permissionId">Permission id.</param>
    /// <param name="requiredLevel">Required minimum level.</param>
    /// <returns><c>true</c> if allowed.</returns>
    public static bool HasPermission(
        IReadOnlyDictionary<string, AdminPermissionLevel> permissions,
        string permissionId,
        AdminPermissionLevel requiredLevel) =>
        permissions.TryGetValue(permissionId, out var held) && held >= requiredLevel;
}
