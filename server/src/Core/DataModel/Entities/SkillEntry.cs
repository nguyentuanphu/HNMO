// <copyright file="SkillEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

using System.ComponentModel;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;

/// <summary>
/// A skill which a character has learned.
/// </summary>
public class SkillEntry : INotifyPropertyChanged
{
    private int _level;

    /// <inheritdoc />
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Gets or sets the skill.</summary>
    [Required]
    public virtual Skill? Skill { get; set; }

    /// <summary>Gets or sets the level.</summary>
    public int Level
    {
        get => this._level;
        set
        {
            if (this._level != value)
            {
                this._level = value;
                this.PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(this.Level)));
            }
        }
    }

    /// <summary>Gets or sets the power-ups.</summary>
    [Transient]
    public (AttributeDefinition Target, IElement BuffPowerUp)[]? PowerUps { get; set; }

    /// <summary>Gets or sets the power-ups for PvP.</summary>
    [Transient]
    public (AttributeDefinition Target, IElement BuffPowerUp)[]? PowerUpsPvp { get; set; }

    /// <summary>Gets or sets the duration of the power-ups.</summary>
    [Transient]
    public IElement? PowerUpDuration { get; set; }

    /// <summary>Gets or sets the duration of the power-ups for PvP.</summary>
    [Transient]
    public IElement? PowerUpDurationPvp { get; set; }

    /// <summary>Gets or sets the chance of the power-ups.</summary>
    [Transient]
    public IElement? PowerUpChance { get; set; }

    /// <summary>Gets or sets the chance of the power-ups for PvP.</summary>
    [Transient]
    public IElement? PowerUpChancePvp { get; set; }

    /// <summary>Gets or sets the attribute system.</summary>
    [Transient]
    public IAttributeSystem? Attributes { get; set; }

    /// <inheritdoc />
    public override string ToString() => this.Level > 0 ? $"{this.Skill?.Name}, Level: {this.Level}" : $"{this.Skill?.Name}";
}
