// <copyright file="SelfDefenseNotice.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Tells two players that a self-defense started or ended.
/// </summary>
/// <typeparam name="TPlayer">The type of the players.</typeparam>
/// <param name="IsStart">Whether it started.</param>
/// <param name="Aggressor">The player who attacked.</param>
/// <param name="Victim">The player who may defend.</param>
public sealed record SelfDefenseNotice<TPlayer>(bool IsStart, TPlayer Aggressor, TPlayer Victim)
    where TPlayer : class
{
    /// <summary>Gets the receivers in the order in which they get the message.</summary>
    public IReadOnlyList<TPlayer> Receivers => [this.Victim, this.Aggressor];

    /// <summary>Gets the players for the parameters of the text, in this order.</summary>
    public IReadOnlyList<TPlayer> TextParameters => this.IsStart ? [this.Aggressor, this.Victim] : [this.Victim, this.Aggressor];
}
