// <copyright file="CharacterTimedEffect.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// A timed effect of a consumed item (an elixir, a seal, a scroll) which a character keeps across a logout and a server
/// restart, like the period items of the classic game.
/// </summary>
/// <remarks>
/// The time keeps running while the character is offline: <see cref="ExpiresAtUtc"/> is an absolute point in time, so
/// loading the character again never extends the effect, and an effect which ran out while offline is dropped.
/// </remarks>
public class CharacterTimedEffect
{
    /// <summary>
    /// Gets or sets the number of the magic effect (<see cref="Configuration.MagicEffectDefinition.Number"/>).
    /// </summary>
    public short EffectNumber { get; set; }

    /// <summary>
    /// Gets or sets the point in time (UTC) at which the effect ends.
    /// </summary>
    public DateTime ExpiresAtUtc { get; set; }

    /// <summary>
    /// Gets or sets the value of the effect's first power-up when it was saved, for information; the power-ups of a
    /// loaded effect come from its definition, so that per-level boosts follow the character.
    /// </summary>
    public float Value { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the effect was bought for a time in the cash shop. Such an effect stays
    /// after a death, and a consumed item doesn't replace it.
    /// </summary>
    public bool IsPurchased { get; set; }

    /// <inheritdoc />
    public override string ToString()
    {
        return $"Effect {this.EffectNumber} until {this.ExpiresAtUtc:u}";
    }
}
