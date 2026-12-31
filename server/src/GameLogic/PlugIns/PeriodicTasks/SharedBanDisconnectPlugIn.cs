// <copyright file="SharedBanDisconnectPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.ComponentModel.DataAnnotations;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.GameLogic.Views.Login;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// Periodically checks <see cref="SharedAccountStore.Current"/> so accounts banned in another season are disconnected here too.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.SharedBanDisconnectPlugIn_Name), Description = nameof(PlugInResources.SharedBanDisconnectPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B3A9F4E2-7C1D-4E8A-9F2B-6D3C1E8A4B5C")]
public sealed class SharedBanDisconnectPlugIn : IPeriodicTaskPlugIn
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(15);

    private readonly ConditionalWeakTable<GameContext, LastCheckState> _lastChecks = new();

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var nowUtc = DateTime.UtcNow;
        var state = this._lastChecks.GetOrCreateValue(gameContext);
        lock (state)
        {
            if (nowUtc - state.LastCheckUtc < CheckInterval)
            {
                return;
            }

            state.LastCheckUtc = nowUtc;
        }

        await this.CheckOnceAsync(gameContext, nowUtc).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public void ForceStart()
    {
        this._lastChecks.Clear();
    }

    /// <summary>
    /// Runs a single cross-season ban check against <see cref="SharedAccountStore.Current"/>.
    /// </summary>
    /// <param name="gameContext">The game context to inspect.</param>
    /// <param name="nowUtc">Current UTC timestamp.</param>
    internal async ValueTask CheckOnceAsync(GameContext gameContext, DateTime nowUtc)
    {
        var store = SharedAccountStore.Current;
        if (store is null)
        {
            return;
        }

        var banService = BanManagerService.SharedDefault;

        await gameContext.ForEachPlayerAsync(async player =>
        {
            if (player.PlayerState.CurrentState.IsDisconnectedOrFinished()
                || player.Account is not { } account
                || string.IsNullOrWhiteSpace(account.LoginName))
            {
                return;
            }

            var (isBanned, sharedState, activeRecord) = await EvaluateSharedBanAsync(store, banService, account.LoginName, nowUtc).ConfigureAwait(false);
            if (!isBanned)
            {
                return;
            }

            account.State = sharedState;
            if (activeRecord is not null)
            {
                await player.InvokeViewPlugInAsync<IHnmoBanNoticeViewPlugIn>(
                    v => v.SendBanNoticeAsync(BanManagerService.BuildNoticeJson(activeRecord))).ConfigureAwait(false);
            }

            await player.DisconnectAsync().ConfigureAwait(false);
        }).ConfigureAwait(false);

        var offlineLoginsToStop = new List<string>();
        foreach (var offlinePlayer in gameContext.OfflinePlayerManager.OfflinePlayers)
        {
            var loginName = offlinePlayer.AccountLoginName;
            if (string.IsNullOrWhiteSpace(loginName))
            {
                continue;
            }

            var (isBanned, _, _) = await EvaluateSharedBanAsync(store, banService, loginName, nowUtc).ConfigureAwait(false);
            if (isBanned)
            {
                offlineLoginsToStop.Add(loginName);
            }
        }

        foreach (var loginName in offlineLoginsToStop)
        {
            await gameContext.OfflinePlayerManager.StopAsync(loginName).ConfigureAwait(false);
        }
    }

    private static async ValueTask<(bool IsBanned, AccountState State, BanRecord? ActiveRecord)> EvaluateSharedBanAsync(
        ISharedAccountStore store,
        BanManagerService banService,
        string loginName,
        DateTime nowUtc)
    {
        var shared = await store.FindAsync(loginName).ConfigureAwait(false);
        if (shared is null)
        {
            return (false, AccountState.Normal, null);
        }

        if (shared.State == AccountState.Banned)
        {
            var active = banService.FindActiveLoginBlock(loginName, null, null, nowUtc);
            return (true, AccountState.Banned, active);
        }

        if (shared.State == AccountState.TemporarilyBanned)
        {
            var active = banService.FindActiveLoginBlock(loginName, null, null, nowUtc);
            if (active is null && banService.HasExpiredAccountBanOnly(loginName, nowUtc))
            {
                await store.SetAccountStateAsync(loginName, AccountState.Normal).ConfigureAwait(false);
                return (false, AccountState.Normal, null);
            }

            return (true, AccountState.TemporarilyBanned, active);
        }

        return (false, shared.State, null);
    }

    private sealed class LastCheckState
    {
        public DateTime LastCheckUtc { get; set; }
    }
}
