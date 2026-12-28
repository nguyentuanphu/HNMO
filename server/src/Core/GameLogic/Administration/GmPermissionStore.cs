// <copyright file="GmPermissionStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Administration;

using System.Collections.Concurrent;
using System.Threading;

/// <summary>In-memory GM permission, daily item-creation quota, and audit store.</summary>
public sealed class GmPermissionStore
{
    private readonly ConcurrentDictionary<string, HashSet<GmPermission>> _delegatedPermissions = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, int> _dailyItemCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _hostAdmins = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _auditLog = [];
    private readonly Lock _sync = new();

    /// <summary>Gets or sets the daily item creation limit for delegated GMs.</summary>
    public int DailyItemCreationLimit { get; set; } = 20;

    /// <summary>Grants full host-administrator status to <paramref name="loginName"/>.</summary>
    /// <param name="loginName">The account login name.</param>
    public void AddHostAdmin(string loginName)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return;
        }

        lock (this._sync)
        {
            this._hostAdmins.Add(loginName.Trim());
        }
    }

    /// <summary>Grants <paramref name="permissions"/> to delegated GM <paramref name="loginName"/>.</summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="permissions">The permissions to grant.</param>
    public void SetDelegatedPermissions(string loginName, params GmPermission[] permissions)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return;
        }

        this._delegatedPermissions[loginName.Trim()] = [.. permissions];
    }

    /// <summary>Returns whether <paramref name="loginName"/> is a full host administrator.</summary>
    /// <param name="loginName">The account login name.</param>
    /// <returns><c>true</c> if host administrator.</returns>
    public bool IsFullHostAdmin(string? loginName)
    {
        if (string.IsNullOrWhiteSpace(loginName))
        {
            return false;
        }

        lock (this._sync)
        {
            return this._hostAdmins.Contains(loginName.Trim());
        }
    }

    /// <summary>Authorizes <paramref name="loginName"/> for <paramref name="commandKey"/> and records an audit entry.</summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="commandKey">The command key.</param>
    /// <param name="rawMessage">The raw command text.</param>
    /// <param name="requiredPermission">The resolved required permission.</param>
    /// <returns><c>true</c> if authorized; otherwise <c>false</c>.</returns>
    public bool AuthorizeAndAudit(string? loginName, string commandKey, string rawMessage, out GmPermission requiredPermission)
    {
        requiredPermission = GmCommandPermissionCatalog.Resolve(commandKey);
        if (string.IsNullOrWhiteSpace(loginName))
        {
            this.RecordAudit($"DENIED {commandKey} (missing login): {rawMessage}");
            return false;
        }

        var key = loginName.Trim();
        if (this.IsFullHostAdmin(key))
        {
            this.RecordAudit($"HOST {key} {commandKey}: {rawMessage}");
            return true;
        }

        if (this._delegatedPermissions.TryGetValue(key, out var perms) && perms.Contains(requiredPermission))
        {
            this.RecordAudit($"GM {key} {commandKey}: {rawMessage}");
            return true;
        }

        this.RecordAudit($"DENIED {key} {commandKey} (missing {requiredPermission}): {rawMessage}");
        return false;
    }

    /// <summary>Checks whether delegated GM <paramref name="loginName"/> can create another item on <paramref name="utcNow"/>.</summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns><c>true</c> if within quota.</returns>
    public bool CanCreateItemToday(string loginName, DateTime utcNow)
    {
        var dayKey = $"{loginName.Trim().ToUpperInvariant()}:{utcNow:yyyy-MM-dd}";
        var count = this._dailyItemCounts.GetValueOrDefault(dayKey);
        return this.DailyItemCreationLimit <= 0 || count < this.DailyItemCreationLimit;
    }

    /// <summary>Increments today's created item count for <paramref name="loginName"/>.</summary>
    /// <param name="loginName">The account login name.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    public void RecordCreatedItem(string loginName, DateTime utcNow)
    {
        var dayKey = $"{loginName.Trim().ToUpperInvariant()}:{utcNow:yyyy-MM-dd}";
        this._dailyItemCounts.AddOrUpdate(dayKey, 1, (_, c) => c + 1);
    }

    /// <summary>Appends an audit entry.</summary>
    /// <param name="entry">The audit entry text.</param>
    public void RecordAudit(string entry)
    {
        lock (this._sync)
        {
            this._auditLog.Add(entry);
        }
    }

    /// <summary>Gets a snapshot of recorded audit entries.</summary>
    /// <returns>The audit entries.</returns>
    public IReadOnlyList<string> GetAuditSnapshot()
    {
        lock (this._sync)
        {
            return [.. this._auditLog];
        }
    }
}
