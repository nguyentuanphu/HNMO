// <copyright file="Attack.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// An attack and its circumstances.
/// </summary>
/// <param name="Realm">The realm.</param>
/// <param name="Attacker">The attacker.</param>
/// <param name="Defender">The defender.</param>
/// <param name="Skill">The skill; <c>null</c> for an attack with the weapon only.</param>
public sealed record Attack(RealmKind Realm, ICombatant Attacker, ICombatant Defender, AttackSkill? Skill = null)
{
    /// <summary>Gets a value indicating whether the skill completed a combo.</summary>
    public bool IsCombo { get; init; }

    /// <summary>Gets the damage factor, which multiplies the damage of a skill last.</summary>
    public double DamageFactor { get; init; } = 1.0;

    /// <summary>Gets a value indicating whether the two players have a duel with each other.</summary>
    public bool IsDuel { get; init; }

    /// <summary>Gets a value indicating whether the attacking player is in a chaos castle event.</summary>
    public bool IsInChaosCastle { get; init; }

    /// <summary>Gets the number of the map.</summary>
    public short MapNumber { get; init; }

    /// <summary>Gets the pentagrams. Only Season 9 has them.</summary>
    public PentagramClash? Pentagrams { get; init; }

    /// <summary>Gets the settings of the host which change the finished damage, in their order.</summary>
    public IReadOnlyList<IDamageAdjustment> Adjustments { get; init; } = [];

    /// <summary>Gets the attacking player, also when a pet attacks for the player.</summary>
    public ICombatant? AttackingPlayer => this.Attacker.Kind switch
    {
        CombatantKind.Player => this.Attacker,
        CombatantKind.Pet => this.Attacker.Owner,
        _ => null,
    };

    /// <summary>Gets a value indicating whether a player or the pet of a player attacks a player.</summary>
    public bool IsPvp => this.AttackingPlayer is not null && this.Defender.Kind == CombatantKind.Player;
}
