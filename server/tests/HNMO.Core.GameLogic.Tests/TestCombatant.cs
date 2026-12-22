// <copyright file="TestCombatant.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests;

/// <summary>
/// Somebody who fights. Without other values, every factor is 1, everything else 0, and attacks from level 1 hit always.
/// </summary>
internal sealed class TestCombatant : ICombatTarget
{
    public TestCombatant(CombatantKind kind, TestAttributes? attributes = null)
    {
        this.Kind = kind;
        this.Values = new()
        {
            { CombatAttribute.AttackDamageIncrease, 1 },
            { CombatAttribute.WizardryAttackDamageIncrease, 1 },
            { CombatAttribute.CurseAttackDamageIncrease, 1 },
            { CombatAttribute.SkillMultiplier, 1 },
            { CombatAttribute.DefenseDecrement, 1 },
            { CombatAttribute.DamageReceiveDecrement, 1 },
            { CombatAttribute.AttackRatePvm, 1 },
        };
        foreach (KeyValuePair<CombatAttribute, float> pair in attributes ?? [])
        {
            this.Values[pair.Key] = pair.Value;
        }
    }

    public CombatantKind Kind { get; }

    public TestAttributes Values { get; }

    public ICombatAttributes Attributes => this.RealmView ?? this.Values;

    /// <summary>Gets or sets the attributes as a realm shows them.</summary>
    public ICombatAttributes? RealmView { get; set; }

    public ICombatant? Owner { get; init; }

    public HashSet<short> Effects { get; } = [];

    public bool IsAlive { get; set; } = true;

    public bool IsInSafezone { get; set; }

    public List<(HitResult Hit, ICombatant Attacker)> Hits { get; } = [];

    public List<uint> Heals { get; } = [];

    /// <summary>Gets or sets the task which ends when a hit has taken effect.</summary>
    public Task HitEnd { get; set; } = Task.CompletedTask;

    /// <summary>Gets or sets what happens when a hit arrives.</summary>
    public Action<HitResult>? OnHit { get; set; }

    public static TestCombatant Player(TestAttributes? attributes = null) => new(CombatantKind.Player, attributes);

    public static TestCombatant Monster(TestAttributes? attributes = null) => new(CombatantKind.Monster, attributes);

    public static TestCombatant Pet(TestCombatant owner, TestAttributes? attributes = null) => new(CombatantKind.Pet, attributes) { Owner = owner };

    public bool HasEffect(short number) => this.Effects.Contains(number);

    public void Heal(uint amount)
    {
        this.Heals.Add(amount);
        if (this.IsAlive)
        {
            this.Values[CombatAttribute.CurrentHealth] = Math.Min(this.Values[CombatAttribute.MaximumHealth], this.Values[CombatAttribute.CurrentHealth] + amount);
        }
    }

    public ValueTask TakeHitAsync(HitResult hit, ICombatant attacker)
    {
        this.Hits.Add((hit, attacker));
        this.OnHit?.Invoke(hit);
        return new(this.HitEnd);
    }
}
