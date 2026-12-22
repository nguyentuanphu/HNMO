// <copyright file="ResourceState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// One of the values which regenerate, with the rates that apply at this moment.
/// </summary>
/// <param name="Current">The current value.</param>
/// <param name="Maximum">The maximum value.</param>
/// <param name="Multiplier">The share of the maximum which is recovered.</param>
/// <param name="Absolute">The amount which is recovered in addition.</param>
public readonly record struct ResourceState(float Current, float Maximum, float Multiplier, float Absolute)
{
    /// <summary>Changes of this size or smaller have no effect.</summary>
    public const float IgnoredChange = 0.01f;

    /// <summary>Decides which value is kept when the current value is set.</summary>
    /// <param name="value">The new value.</param>
    /// <returns>The new value, or the old one when both are nearly the same.</returns>
    internal float ChangeTo(float value) => Math.Abs(value - this.Current) <= IgnoredChange ? this.Current : value;
}
