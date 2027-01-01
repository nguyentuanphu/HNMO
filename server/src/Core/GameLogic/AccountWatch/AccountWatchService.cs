// <copyright file="AccountWatchService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.AccountWatch;

using System.Collections.Concurrent;

/// <summary>
/// Host-policy-gated account watch service for absent players.
/// Turned off by default, responds only to the signed-in owner of the account,
/// provides read-only live status, four quick actions, and five alert kinds.
/// </summary>
public sealed class AccountWatchService
{
    private const int MaxAlertsPerAccount = 50;

    private readonly ConcurrentDictionary<string, AccountState> _states = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Recommended client retry interval during outage or disabled state (30 seconds).</summary>
    public static TimeSpan RetryInterval { get; } = TimeSpan.FromSeconds(30);

    /// <summary>Gets or sets a value indicating whether account watch is enabled by the host (off by default).</summary>
    public bool Enabled { get; set; }

    /// <summary>Gets or sets a value indicating whether host policy allows account watch (false by default).</summary>
    public bool HostPolicyAllowed { get; set; }

    /// <summary>Gets a value indicating whether account watch is currently available.</summary>
    public bool IsAvailable => this.Enabled && this.HostPolicyAllowed;

    /// <summary>Gets a read-only live status snapshot strictly for the signed-in owner.</summary>
    /// <param name="authenticatedAccount">The signed-in caller account name.</param>
    /// <param name="targetAccount">The requested target account name.</param>
    /// <returns>Status code (200, 403, or 503) and optional snapshot.</returns>
    public (int StatusCode, AccountWatchSnapshot? Snapshot, string ErrorEn, string ErrorVi) GetSnapshot(string? authenticatedAccount, string? targetAccount)
    {
        if (!this.IsAvailable)
        {
            return (503, null, "Account watch is currently unavailable.", "Theo dõi tài khoản hiện chưa khả dụng.");
        }

        if (!IsOwner(authenticatedAccount, targetAccount))
        {
            return (403, null, "Only the signed-in owner may view this account.", "Chỉ chủ tài khoản đang đăng nhập mới được xem thông tin này.");
        }

        var state = this._states.GetOrAdd(targetAccount!.Trim(), static key => new AccountState(key));
        return (200, state.ToSnapshot(), string.Empty, string.Empty);
    }

    /// <summary>Executes one of the four quick actions strictly for the signed-in owner.</summary>
    /// <param name="authenticatedAccount">The signed-in caller account name.</param>
    /// <param name="targetAccount">The requested target account name.</param>
    /// <param name="action">The quick action to perform.</param>
    /// <param name="lootFilterProfile">Optional profile key when <paramref name="action"/> is <see cref="AccountWatchActionKind.SwitchLootFilter"/>.</param>
    /// <returns>Status code (200, 400, 403, or 503) and updated snapshot.</returns>
    public (int StatusCode, AccountWatchSnapshot? Snapshot, string ErrorEn, string ErrorVi) ExecuteAction(
        string? authenticatedAccount,
        string? targetAccount,
        AccountWatchActionKind action,
        string? lootFilterProfile = null)
    {
        if (!this.IsAvailable)
        {
            return (503, null, "Account watch is currently unavailable.", "Theo dõi tài khoản hiện chưa khả dụng.");
        }

        if (!IsOwner(authenticatedAccount, targetAccount))
        {
            return (403, null, "Only the signed-in owner may act on this account.", "Chỉ chủ tài khoản đang đăng nhập mới được thao tác.");
        }

        var state = this._states.GetOrAdd(targetAccount!.Trim(), static key => new AccountState(key));
        lock (state.Gate)
        {
            switch (action)
            {
                case AccountWatchActionKind.ToggleAutoPlay:
                    state.AutoPlayPaused = !state.AutoPlayPaused;
                    break;
                case AccountWatchActionKind.ReturnToTown:
                    state.MapName = "Lorencia";
                    state.AutoPlayPaused = true;
                    break;
                case AccountWatchActionKind.ToggleOfflineLeveling:
                    state.OfflineLevelingActive = !state.OfflineLevelingActive;
                    break;
                case AccountWatchActionKind.SwitchLootFilter:
                    if (string.IsNullOrWhiteSpace(lootFilterProfile))
                    {
                        return (400, null, "Loot filter profile is required.", "Vui lòng chọn cấu hình lọc đồ.");
                    }

                    state.LootFilterProfile = lootFilterProfile.Trim();
                    break;
                default:
                    return (400, null, "Unknown action.", "Thao tác không hợp lệ.");
            }

            return (200, state.ToSnapshotUnsafe(), string.Empty, string.Empty);
        }
    }

    /// <summary>Updates live presence details for <paramref name="accountName"/>.</summary>
    /// <param name="accountName">Target account name.</param>
    /// <param name="characterName">Active character name.</param>
    /// <param name="online">Whether online.</param>
    /// <param name="mapName">Current map name.</param>
    public void UpdateStatus(string accountName, string characterName, bool online, string mapName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountName);
        var state = this._states.GetOrAdd(accountName.Trim(), static key => new AccountState(key));
        lock (state.Gate)
        {
            state.CharacterName = characterName ?? string.Empty;
            state.Online = online;
            state.MapName = mapName ?? string.Empty;
        }
    }

    /// <summary>Records one of the five supported alerts for <paramref name="accountName"/>.</summary>
    /// <param name="accountName">Target account name.</param>
    /// <param name="kind">Alert kind.</param>
    /// <param name="timestampUtc">Alert timestamp.</param>
    /// <param name="messageEn">English message.</param>
    /// <param name="messageVi">Vietnamese message.</param>
    public void RecordAlert(string accountName, AccountWatchAlertKind kind, DateTimeOffset timestampUtc, string messageEn, string messageVi)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountName);
        var state = this._states.GetOrAdd(accountName.Trim(), static key => new AccountState(key));
        lock (state.Gate)
        {
            state.Alerts.Add(new AccountWatchAlert(kind, timestampUtc, messageEn, messageVi));
            if (state.Alerts.Count > MaxAlertsPerAccount)
            {
                state.Alerts.RemoveAt(0);
            }
        }
    }

    private static bool IsOwner(string? authenticatedAccount, string? targetAccount)
        => !string.IsNullOrWhiteSpace(authenticatedAccount)
            && !string.IsNullOrWhiteSpace(targetAccount)
            && string.Equals(authenticatedAccount.Trim(), targetAccount.Trim(), StringComparison.OrdinalIgnoreCase);

    private sealed class AccountState(string accountName)
    {
        public object Gate { get; } = new();

        public string CharacterName { get; set; } = string.Empty;

        public bool Online { get; set; }

        public bool AutoPlayPaused { get; set; }

        public bool OfflineLevelingActive { get; set; }

        public string LootFilterProfile { get; set; } = "default";

        public string MapName { get; set; } = string.Empty;

        public List<AccountWatchAlert> Alerts { get; } = [];

        public AccountWatchSnapshot ToSnapshot()
        {
            lock (this.Gate)
            {
                return this.ToSnapshotUnsafe();
            }
        }

        public AccountWatchSnapshot ToSnapshotUnsafe()
            => new(
                accountName,
                this.CharacterName,
                this.Online,
                this.AutoPlayPaused,
                this.OfflineLevelingActive,
                this.LootFilterProfile,
                this.MapName,
                [.. this.Alerts]);
    }
}
