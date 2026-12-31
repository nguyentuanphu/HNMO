// <copyright file="ArenaTeamRulesPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Arena;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Arena;
using HNMO.GameLogic.Limits;
using HNMO.GameLogic.Properties;
using Microsoft.Extensions.Logging;

/// <summary>Enforces Arena battle attack restrictions, PK penalty exemptions, respawn gates, and kill forwarding.</summary>
[Guid("3F9B6E14-27C8-4A5D-B0E1-8C4D7A2F6B93")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ArenaTeamRulesPlugIn_Name), Description = nameof(PlugInResources.ArenaTeamRulesPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class ArenaTeamRulesPlugIn : IPlayerAttackRestrictionPlugIn, IPlayerKillPenaltyExemptionPlugIn, IPlayerSpawnGateSelectionPlugIn, IAttackableGotKilledPlugIn
{
    private readonly Func<Player, Player, bool>? _canAttackInBattle;
    private readonly Func<Player, ExitGate?>? _respawnGateOf;
    private readonly Func<Player, Player, ValueTask>? _onPlayerKilledAsync;

    /// <summary>Initializes a new instance of the <see cref="ArenaTeamRulesPlugIn"/> class.</summary>
    public ArenaTeamRulesPlugIn()
        : this(null, null, null)
    {
    }

    /// <summary>Initializes a new instance of the <see cref="ArenaTeamRulesPlugIn"/> class wired directly to <paramref name="battleService"/>.</summary>
    /// <param name="battleService">The Arena battle service handling combat rules, spawn gates, and scoring.</param>
    public ArenaTeamRulesPlugIn(ArenaBattleService battleService)
    {
        ArgumentNullException.ThrowIfNull(battleService);
        this.BattleService = battleService;
        this._canAttackInBattle = battleService.CanAttack;
        this._respawnGateOf = battleService.GetRespawnGate;
        this._onPlayerKilledAsync = battleService.HandlePlayerKilledAsync;
    }

    /// <summary>Initializes a new instance of the <see cref="ArenaTeamRulesPlugIn"/> class.</summary>
    /// <param name="canAttackInBattle">Optional battle attack predicate.</param>
    /// <param name="respawnGateOf">Optional battle respawn gate selector.</param>
    /// <param name="onPlayerKilledAsync">Optional battle kill callback.</param>
    public ArenaTeamRulesPlugIn(
        Func<Player, Player, bool>? canAttackInBattle,
        Func<Player, ExitGate?>? respawnGateOf,
        Func<Player, Player, ValueTask>? onPlayerKilledAsync)
    {
        this._canAttackInBattle = canAttackInBattle;
        this._respawnGateOf = respawnGateOf;
        this._onPlayerKilledAsync = onPlayerKilledAsync;
    }

    /// <summary>Gets or sets the attached Arena battle service.</summary>
    public ArenaBattleService? BattleService { get; set; }

    /// <summary>Refunds any unresolved Arena Honor Shop pending purchases for <paramref name="player"/> on login.</summary>
    /// <param name="player">The entering player.</param>
    /// <returns>The number of pending purchases refunded.</returns>
    public static int RefundPendingOnLogin(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var login = player.Account?.LoginName;
        if (string.IsNullOrWhiteSpace(login))
        {
            return 0;
        }

        var refunded = 0;
        var seen = new HashSet<ArenaRankingStore>(ReferenceEqualityComparer.Instance);
        foreach (var rules in player.GameContext.PlugInManager.GetActivePlugInsOf<IPlayerAttackRestrictionPlugIn>().OfType<ArenaTeamRulesPlugIn>())
        {
            if (rules.BattleService?.RankingStore is not { } store || !seen.Add(store))
            {
                continue;
            }

            try
            {
                refunded += store.RefundPendingPurchasesForLogin(login, player.GameContext.Clock.UtcNow);
            }
#pragma warning disable CA1031 // Login must proceed even if a transient state-store error delays recovery refund.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                player.Logger.LogWarning(ex, "Could not refund pending Arena shop purchases for {Login} on login.", login);
            }
        }

        if (refunded > 0)
        {
            player.ShowMessage(() => player.GetText(
                "Your unresolved Arena shop purchase points have been refunded.",
                "Điểm của giao dịch cửa hàng Arena chưa hoàn tất đã được hoàn lại."));
        }

        return refunded;
    }

    /// <inheritdoc />
    public void PlayerAttacking(PlayerAttackingArgs args)
    {
        if (args.Attacker.GameContext.Realm != RealmKind.Arena)
        {
            return;
        }

        var canAttack = this._canAttackInBattle ?? (this.BattleService is { } svc ? svc.CanAttack : null);
        if (canAttack is not null && !canAttack(args.Attacker, args.Target))
        {
            args.Cancel = true;
        }
    }

    /// <inheritdoc />
    public void CheckExemption(PlayerKillPenaltyExemptionArgs args)
    {
        if (args.Victim.GameContext.Realm == RealmKind.Arena)
        {
            args.IsExempted = true;
        }
    }

    /// <inheritdoc />
    public ValueTask SelectSpawnGateAsync(Player player, SpawnGateSelectionArgs args)
    {
        if (player.GameContext.Realm != RealmKind.Arena)
        {
            return default;
        }

        var gateSelector = this._respawnGateOf ?? (this.BattleService is { } svc ? svc.GetRespawnGate : null);
        if (gateSelector?.Invoke(player) is { } gate)
        {
            args.Gate = gate;
            return default;
        }

        if (player.CurrentMap is { } map && map.Definition.ExitGates.FirstOrDefault(g => g.IsSpawnGate) is { } homeGate)
        {
            args.Gate = homeGate;
        }

        return default;
    }

    /// <inheritdoc />
    public async ValueTask AttackableGotKilledAsync(IAttackable killed, ICombatant killer)
    {
        if (killed is not Player victim || victim.GameContext.Realm != RealmKind.Arena)
        {
            return;
        }

        var killerPlayer = (killer as IPlayerSurrogate)?.Owner ?? killer as Player;
        var callback = this._onPlayerKilledAsync ?? (this.BattleService is { } svc ? svc.HandlePlayerKilledAsync : null);
        if (killerPlayer is not null && callback is not null)
        {
            await callback(victim, killerPlayer).ConfigureAwait(false);
        }
    }
}
