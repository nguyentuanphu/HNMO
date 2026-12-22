// <copyright file="PvpSituation.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;

/// <summary>
/// The circumstances of a fight between two players.
/// </summary>
/// <param name="Aggressor">The player who attacks.</param>
/// <param name="Victim">The player who is attacked.</param>
public sealed record PvpSituation(PvpParticipant Aggressor, PvpParticipant Victim)
{
    /// <summary>Gets a value indicating whether the guilds of the players are rivals.</summary>
    public bool AreRivalGuilds { get; init; }

    /// <summary>Gets a value indicating whether the players are opponents in a running arena battle.</summary>
    public bool AreArenaOpponents { get; init; }

    /// <summary>Gets a value indicating whether the map is a battle zone of the gens.</summary>
    public bool IsGensBattleZone { get; init; }

    /// <summary>Gets a value indicating whether kills on this map have no penalty.</summary>
    public bool IsMapWithoutPenalty { get; init; }

    /// <summary>Gets a value indicating whether the aggressor is exempt from the penalty for killing a player.</summary>
    public bool IsExemptFromPenalty
        => this.IsMapWithoutPenalty
           || this.AreArenaOpponents
           || this.Aggressor.IsInPlayerKillingGame
           || (this.Aggressor.Duel is { } duel && duel.Equals(this.Victim.Duel))
           || AreOpposed(this.Aggressor.SiegeSide, this.Victim.SiegeSide)
           || (this.IsGensBattleZone && AreOpposed(this.Aggressor.Gens, this.Victim.Gens));

    /// <summary>Gets a value indicating whether an attack gives the victim the right of self-defense.</summary>
    public bool AllowsSelfDefense
        => !this.IsExemptFromPenalty && !this.AreRivalGuilds && this.Victim.State < HeroState.PlayerKiller1stStage;

    /// <summary>
    /// Determines whether the aggressor may kill the victim without a penalty. Any other kill raises the outlaw points and the
    /// number of killed players.
    /// </summary>
    /// <param name="isSelfDefense">Whether it's self-defense; see <see cref="SelfDefenseRegister{TPlayer}.IsJustifiedKill"/>.</param>
    /// <returns><c>true</c> if there is no penalty.</returns>
    public bool IsKillWithoutPenalty(bool isSelfDefense) => isSelfDefense || !this.AllowsSelfDefense;

    private static bool AreOpposed(int? first, int? second) => first is not null && second is not null && first != second;
}
