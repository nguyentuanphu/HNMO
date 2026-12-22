// <copyright file="SkillEntry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

using System.ComponentModel;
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
}
