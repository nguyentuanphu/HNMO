// <copyright file="VipPlugIn.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Vip;

using System.Runtime.InteropServices;
using System.Threading;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.PlugIns;

/// <summary>Opt-in VIP configuration and live account bonus refresh; entering the world never purchases a plan.</summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.VipPlugIn_Name), Description = nameof(PlugInResources.VipPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("B5EE9346-9ED8-4CC0-8CA2-2D0E27CA2081")]
public sealed class VipPlugIn : IPlayerStateChangedPlugIn, IPeriodicTaskPlugIn, ISupportCustomConfiguration<VipConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    private readonly VipNotices _notices = new();

    /// <summary>The time of the next run, for each game server: they share this instance.</summary>
    private readonly PerServerSchedule _schedule = new();

    /// <inheritdoc />
    public VipConfiguration? Configuration { get; set; }

    /// <summary>Gets a value indicating whether VIP is allowed in the current realm (OFF by default on Classic 0.97d).</summary>
    public bool IsActiveForCurrentRealm => !ClassicRules.Active || ClassicOptInMigration.IsUncertain(typeof(VipPlugIn).GUID) || (this.Configuration ?? new VipConfiguration()).ClassicOptIn;

    /// <summary>Gets whether VIP perks are allowed in a game context (always true outside Classic; requires <see cref="VipConfiguration.ClassicOptIn"/> on Classic).</summary>
    /// <param name="context">The game context.</param>
    /// <returns><c>true</c> when VIP perks apply; otherwise <c>false</c>.</returns>
    public static bool ArePerksAllowed(IGameContext? context)
        => !ClassicRules.Active || (context is not null && Get(context) is not null);

    /// <summary>Finds the explicitly enabled VIP plug-in for a game context.</summary>
    /// <param name="context">The game context.</param>
    /// <returns>The active plug-in, if enabled by the host.</returns>
    public static VipPlugIn? Get(IGameContext context)
        => context.PlugInManager.GetActivePlugInsOf<IPlayerStateChangedPlugIn>().OfType<VipPlugIn>().FirstOrDefault(p => p.IsActiveForCurrentRealm);

    /// <inheritdoc />
    public object CreateDefaultConfig() => new VipConfiguration();

    /// <summary>Creates an own-session adapter sharing this plug-in's ephemeral notice tracking.</summary>
    /// <returns>The adapter; new purchases remain disabled unless configured.</returns>
    public VipGameActions CreateActions() => new(this.Configuration ?? new(), VipStateStore.OpenHost(), notices: this._notices);

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (this.Configuration is not null && this.IsActiveForCurrentRealm && currentState == PlayerState.EnteredWorld && player.Attributes?[Stats.IsVip] > 0)
        {
            await this.CheckAsync(player).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public async ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        if (this.Configuration is null || !this.IsActiveForCurrentRealm || !this._schedule.TryStartRun(gameContext, TimeSpan.FromMinutes(1)))
        {
            return;
        }

        foreach (var player in await gameContext.GetPlayersAsync().ConfigureAwait(false))
        {
            if (player.Attributes?[Stats.IsVip] > 0)
            {
                await this.CheckAsync(player).ConfigureAwait(false);
            }
        }
    }

    /// <inheritdoc />
    public void ForceStart() => this._schedule.ForceStart();

    private ValueTask CheckAsync(Player player)
        => player.RunPersistenceExclusiveAsync(async () =>
        {
            if (player.Account is null || player.PlayerState.CurrentState != PlayerState.EnteredWorld || VipWallet.HasUnconfirmed(player.PersistenceContext))
            {
                return;
            }

            player.RefreshAccountAttributeGrants();
            await UltimateAutoPlayPlugIn.SendPolicyAsync(player).ConfigureAwait(false);
            await this._notices.ShowOwnedAsync(player, this.Configuration ?? new(), VipStateStore.OpenHost()).ConfigureAwait(false);
        });
}
