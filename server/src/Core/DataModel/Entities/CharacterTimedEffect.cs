// <copyright file="CharacterTimedEffect.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// An effect of a character which ends at a certain time.
/// </summary>
public class CharacterTimedEffect
{
    /// <summary>Gets or sets the number of the effect.</summary>
    public short EffectNumber { get; set; }

    /// <summary>Gets or sets the time of the end, in UTC.</summary>
    public DateTime ExpiresAtUtc { get; set; }

    /// <summary>Gets or sets the value.</summary>
    public float Value { get; set; }

    /// <summary>Gets or sets a value indicating whether this timed effect came from a purchased product.</summary>
    public virtual bool IsPurchased { get; set; }

    /// <inheritdoc />
    public override string ToString() => $"Effect {this.EffectNumber} until {this.ExpiresAtUtc:u}";
}
