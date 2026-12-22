// <copyright file="RealmAttributes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// Shows the attributes of a player as the rules of a realm change them.
/// </summary>
public sealed class RealmAttributes : ICombatAttributes
{
    private readonly RealmKind _realm;
    private readonly ICombatAttributes _attributes;
    private readonly float _damageFactor;
    private readonly float _receivedDamageFactor;

    /// <summary>
    /// Initializes a new instance of the <see cref="RealmAttributes"/> class.
    /// </summary>
    /// <param name="realm">The realm.</param>
    /// <param name="attributes">The attributes of the player.</param>
    /// <param name="arenaDamagePercent">The damage of the class in the arena.</param>
    /// <param name="arenaDefensePercent">The defense of the class in the arena.</param>
    public RealmAttributes(RealmKind realm, ICombatAttributes attributes, int arenaDamagePercent = 100, int arenaDefensePercent = 100)
    {
        this._realm = realm;
        this._attributes = attributes;
        this._damageFactor = arenaDamagePercent / 100f;
        this._receivedDamageFactor = 100f / arenaDefensePercent;
    }

    /// <inheritdoc />
    public float this[CombatAttribute attribute] => (this._realm, attribute) switch
    {
        (RealmKind.Classic, CombatAttribute.AttackRatePvp) => this._attributes[CombatAttribute.AttackRatePvm],
        (RealmKind.Classic, CombatAttribute.DefenseRatePvp) => this._attributes[CombatAttribute.DefenseRatePvm],
        (RealmKind.Classic, CombatAttribute.MaximumShield or CombatAttribute.CurrentShield) => 0,
        (RealmKind.Arena, CombatAttribute.AttackDamageIncrease) => this._attributes[attribute] * this._damageFactor,
        (RealmKind.Arena, CombatAttribute.DamageReceiveDecrement) => this._attributes[attribute] * this._receivedDamageFactor,
        _ => this._attributes[attribute],
    };
}
