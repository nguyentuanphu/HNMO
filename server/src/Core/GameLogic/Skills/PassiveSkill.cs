// <copyright file="PassiveSkill.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.ComponentModel;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bridge;

/// <summary>What a learned passive master skill adds to the attributes of its character. It follows the level of the skill.</summary>
/// <remarks>Unconfirmed: the additional effects of the definition count from the first level, and don't depend on the level.</remarks>
internal sealed class PassiveSkill : IDisposable
{
    private readonly Lock _lock = new();
    private readonly SkillEntry _skill;
    private readonly MasterSkillDefinition _definition;
    private readonly ItemAwareAttributeSystem _attributes;
    private List<ItemPowerUp> _powerUps = [];
    private bool _isDisposed;

    /// <summary>Initializes a new instance of the <see cref="PassiveSkill"/> class.</summary>
    /// <param name="skill">The learned skill.</param>
    /// <param name="definition">Its definition as a master skill.</param>
    /// <param name="attributes">The attributes of the character.</param>
    public PassiveSkill(SkillEntry skill, MasterSkillDefinition definition, ItemAwareAttributeSystem attributes)
    {
        this._skill = skill;
        this._definition = definition;
        this._attributes = attributes;
        this.Update();
        skill.PropertyChanged += this.OnPropertyChanged;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        this._skill.PropertyChanged -= this.OnPropertyChanged;
        lock (this._lock)
        {
            this._isDisposed = true;
            this.Replace([]);
        }
    }

    private void OnPropertyChanged(object? sender, PropertyChangedEventArgs e) => this.Update();

    private void Update()
    {
        lock (this._lock)
        {
            if (!this._isDisposed)
            {
                this.Replace(this._skill.Level > 0 ? [.. this.Create()] : []);
            }
        }
    }

    private IEnumerable<ItemPowerUp> Create()
    {
        if (this._definition.TargetAttribute is { } target && this._skill.FindValue() is { } value)
        {
            yield return new(target, new ConstantElement(value, this._definition.Aggregation));
        }

        foreach (var powerUp in this._definition.PassivePowerUps.Select(x => x.ToEffect()).OfType<PowerUpEffect>().SelectMany(x => ItemPowerUps.Create(x, 1, x.AggregateType, this._attributes)))
        {
            yield return powerUp;
        }
    }

    private void Replace(List<ItemPowerUp> powerUps)
    {
        // The new values come before the old ones go, so that for example the maximum health doesn't drop in between.
        foreach (var (target, element) in powerUps)
        {
            this._attributes.AddElement(element, target);
        }

        foreach (var (target, element) in this._powerUps)
        {
            this._attributes.RemoveElement(element, target);
            (element as IDisposable)?.Dispose();
        }

        this._powerUps = powerUps;
    }
}
