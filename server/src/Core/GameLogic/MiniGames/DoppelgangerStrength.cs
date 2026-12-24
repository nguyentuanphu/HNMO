// <copyright file="DoppelgangerStrength.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;

/// <summary>How strong the monsters of a Doppelganger event or of the Imperial Guardian are, compared with their definitions.</summary>
/// <param name="Level">The factor of the level.</param>
/// <param name="Health">The factor of the health.</param>
/// <param name="Damage">The factor of the damage.</param>
/// <param name="Defense">The factor of the defense.</param>
public readonly record struct DoppelgangerStrength(float Level, float Health, float Damage, float Defense)
{
    private const int MaximumPlayers = 5;

    /// <summary>Finds the strength for some players.</summary>
    /// <param name="scalings">The settings.</param>
    /// <param name="highestLevel">The highest level of a player, together with its master level.</param>
    /// <param name="playerCount">The number of players.</param>
    /// <returns>The strength.</returns>
    /// <remarks>Above the highest stored level the settings of that one count. Without any settings the monsters are as they are.</remarks>
    public static DoppelgangerStrength Find(IEnumerable<DoppelgangerMonsterScaling> scalings, int highestLevel, int playerCount)
    {
        var sorted = scalings.OrderBy(x => x.MaximumPlayerLevel).ToList();
        return (sorted.Find(x => x.MaximumPlayerLevel >= highestLevel) ?? sorted.LastOrDefault()) is { } scaling
            ? new(Get(scaling.LevelMultipliers), Get(scaling.HealthMultipliers), Get(scaling.DamageMultipliers), Get(scaling.DefenseMultipliers))
            : new(1, 1, 1, 1);

        float Get(IList<float> multipliers) => multipliers.Count == 0 ? 1 : multipliers[Math.Min(Math.Clamp(playerCount, 1, MaximumPlayers), multipliers.Count) - 1];
    }

    /// <summary>Makes the monsters stronger, but not higher in level.</summary>
    /// <param name="factor">The factor.</param>
    /// <returns>The new strength.</returns>
    public DoppelgangerStrength Raise(float factor) => new(this.Level, this.Health * factor, this.Damage * factor, this.Defense * factor);

    /// <summary>Changes a monster.</summary>
    /// <param name="monster">The monster.</param>
    internal void ApplyTo(AttackableNpcBase monster)
    {
        foreach (var (attribute, factor) in new[]
        {
            (Stats.Level, this.Level),
            (Stats.MaximumHealth, this.Health),
            (Stats.MinimumPhysBaseDmg, this.Damage),
            (Stats.MaximumPhysBaseDmg, this.Damage),
            (Stats.DefenseBase, this.Defense),
        })
        {
            // A factor of a value which isn't there would become the value.
            if (monster.Definition.Attributes.Any(x => x.AttributeDefinition == attribute))
            {
                monster.Attributes.AddElement(new ConstantElement(factor, AggregateType.Multiplicate), attribute);
            }
        }
    }
}
