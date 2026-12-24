// <copyright file="PlayerKilling.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Globalization;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Gens;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;

/// <summary>What follows when players fight each other: the right of self-defense and the penalty for a kill.</summary>
internal static class PlayerKilling
{
    /// <summary>Notes a hit. The victim may defend then: the player who was hit, or the owner of a summoned monster which was hit.</summary>
    /// <param name="target">What was hit.</param>
    /// <param name="attacker">What hit it.</param>
    /// <param name="hit">The hit.</param>
    public static void OnHit(ICombatant target, ICombatant attacker, HitInfo hit)
    {
        if ((attacker as Player ?? attacker.Owner as Player) is not { } aggressor
            || (target as Player ?? target.Owner as Player) is not { } victim
            || PlugIns.SelfDefensePlugIn.GetTimeout(victim.GameContext) is not { } timeout)
        {
            return;
        }

        var notice = victim.GameContext.SelfDefense.OnHit(
            new(attacker.Kind, aggressor),
            new(target.Kind, victim),
            GetSituation(aggressor, victim),
            hit.HealthDamage,
            hit.ShieldDamage,
            (hit.Attributes & DamageAttributes.Reflected) != 0,
            timeout);
        if (notice is not null)
        {
            Tell(notice);
        }
    }

    /// <summary>Determines whether a kill makes the killer an outlaw. It has to be asked at the deadly hit, because both players can leave right after it.</summary>
    /// <param name="killed">The killed player.</param>
    /// <param name="killer">The killer.</param>
    /// <returns><c>false</c> if the killer isn't a player, or if it was justified. It waits for no lock of a player or of a duel.</returns>
    public static bool IsUnprovoked(Player killed, ICombatant killer)
        => killer is Player player
           && player != killed
           && !GetSituation(player, killed).IsKillWithoutPenalty(player.GameContext.SelfDefense.IsJustifiedKill(player, killed, GetState(killed)));

    /// <summary>Determines whether a player can kill another one here without a penalty, whatever the other one has done before.</summary>
    /// <param name="aggressor">The player who attacks.</param>
    /// <param name="victim">The other player.</param>
    /// <returns><c>true</c>, for example in a duel.</returns>
    public static bool IsExemptFromPenalty(Player aggressor, Player victim) => GetSituation(aggressor, victim).IsExemptFromPenalty;

    /// <summary>Makes the killer of a player an outlaw, unless it was justified. The killed one is told who it was.</summary>
    /// <param name="killed">The killed player.</param>
    /// <param name="killer">The killer.</param>
    /// <param name="isUnprovoked">The result of <see cref="IsUnprovoked"/>.</param>
    public static void OnKilled(Player killed, ICombatant killer, bool isUnprovoked)
    {
        if (killer is not Player player || player == killed)
        {
            return;
        }

        if (isUnprovoked)
        {
            player.ChangeHeroStatus(player.GameContext.OutlawRules.AddUnprovokedKill);
        }

        Show(killed, () => string.Format(CultureInfo.InvariantCulture, PlayerMessage.YouGotKilledBy, player.Name));
    }

    /// <summary>Tells both players that a self-defense begins or ends.</summary>
    /// <param name="notice">The notice.</param>
    public static void Tell(SelfDefenseNotice<Player> notice)
    {
        foreach (var receiver in notice.Receivers)
        {
            Show(receiver, () => string.Format(
                CultureInfo.InvariantCulture,
                notice.IsStart ? PlayerMessage.SelfDefenseInitiatedFormat : PlayerMessage.SelfDefenseDiminishesFormat,
                [.. notice.TextParameters.Select(x => x.Name)]));
        }
    }

    private static HeroState GetState(Player player) => player.SelectedCharacter?.State ?? default;

    private static PvpSituation GetSituation(Player aggressor, Player victim)
        => new(GetParticipant(aggressor), GetParticipant(victim))
        {
            AreRivalGuilds = aggressor.IsGuildRival(victim),
            IsGensBattleZone = victim.CurrentMap is { } map && GensRegister.IsBattleZone(victim.GameContext, map.Definition.Number),
            IsMapWithoutPenalty = IsExempted(aggressor, victim),
        };

    private static bool IsExempted(Player aggressor, Player victim)
    {
        if (victim.GameContext.PlugInManager.GetPlugInPoint<PlugIns.IPlayerKillPenaltyExemptionPlugIn>() is not { } exemptions)
        {
            return false;
        }

        var args = new PlugIns.PlayerKillPenaltyExemptionArgs(aggressor, victim);
        exemptions.CheckExemption(args);
        return args.IsExempted;
    }

    private static PvpParticipant GetParticipant(Player player) => new(GetState(player))
    {
        IsInPlayerKillingGame = player.CurrentMiniGame?.AllowPlayerKilling is true,

        // Also while the result of the duel is shown.
        Duel = player.DuelRoom is { State: DuelState.DuelStarted or DuelState.DuelFinished } room && room.GetOpponent(player) is not null ? room : null,
        SiegeSide = PlugIns.CastleSiegePlugIn.GetContext(player.GameContext)?.Battle is { IsRunning: true } battle && battle.GetSide(player) is not CastleSiegeJoinSide.None and var side ? (int)side : null,
        Gens = GensRegister.GetGens(player) is not GensType.None and var gens ? (int)gens : null,
    };

    private static void Show(Player player, Func<string> make)
    {
        var text = player.GetText(make);
        _ = player.RunLoggedAsync(() => player.ShowAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(text, MessageType.BlueNormal)));
    }
}
