// <copyright file="PlayerKilling.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Globalization;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;

/// <summary>What follows when players fight each other: the right of self-defense and the penalty for a kill.</summary>
/// <remarks>Not here yet: duels, guilds, gens, mini games, the castle siege and maps without a penalty.</remarks>
internal static class PlayerKilling
{
    /// <summary>Notes a hit. The victim may defend then.</summary>
    /// <param name="victim">The player who was hit.</param>
    /// <param name="attacker">What hit it.</param>
    /// <param name="hit">The hit.</param>
    public static void OnHit(Player victim, ICombatant attacker, HitInfo hit)
    {
        if ((attacker as Player ?? attacker.Owner as Player) is not { } aggressor)
        {
            return;
        }

        var notice = victim.GameContext.SelfDefense.OnHit(
            new(attacker.Kind, aggressor),
            new(CombatantKind.Player, victim),
            GetSituation(aggressor, victim),
            hit.HealthDamage,
            hit.ShieldDamage,
            (hit.Attributes & DamageAttributes.Reflected) != 0);
        if (notice is not null)
        {
            Tell(notice);
        }
    }

    /// <summary>Makes the killer of a player an outlaw, unless it was justified.</summary>
    /// <param name="killed">The killed player.</param>
    /// <param name="killer">The killer.</param>
    public static void OnKilled(Player killed, ICombatant killer)
    {
        if (killer is not Player player || player == killed)
        {
            return;
        }

        var state = killed.SelectedCharacter?.State ?? default;
        if (!GetSituation(player, killed).IsKillWithoutPenalty(player.GameContext.SelfDefense.IsJustifiedKill(player, killed, state)))
        {
            player.ChangeHeroStatus(player.GameContext.OutlawRules.AddUnprovokedKill);
        }

        Show(killed, string.Format(CultureInfo.InvariantCulture, PlayerMessage.YouGotKilledBy, player.SelectedCharacter?.Name));
    }

    /// <summary>Tells both players that a self-defense begins or ends.</summary>
    /// <param name="notice">The notice.</param>
    public static void Tell(SelfDefenseNotice<Player> notice)
    {
        var format = notice.IsStart ? PlayerMessage.SelfDefenseInitiatedFormat : PlayerMessage.SelfDefenseDiminishesFormat;
        var text = string.Format(CultureInfo.InvariantCulture, format, notice.Victim.SelectedCharacter?.Name, notice.Aggressor.SelectedCharacter?.Name);
        foreach (var receiver in notice.Receivers)
        {
            Show(receiver, text);
        }
    }

    private static PvpSituation GetSituation(Player aggressor, Player victim)
        => new(GetParticipant(aggressor), GetParticipant(victim));

    private static PvpParticipant GetParticipant(Player player) => new(player.SelectedCharacter?.State ?? default)
    {
        // The last kill can end the duel before it's looked at.
        Duel = player.DuelRoom is { State: DuelState.DuelStarted or DuelState.DuelFinished } room && room.GetOpponent(player) is not null ? room : null,
    };

    private static void Show(Player player, string text)
        => _ = player.RunLoggedAsync(() => player.ShowAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(text, MessageType.BlueNormal)));
}
