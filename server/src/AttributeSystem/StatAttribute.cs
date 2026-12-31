// <copyright file="StatAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

using System.Threading;

/// <summary>
/// An attribute which represents an increasable stat attribute (e.g. by level-up points).
/// </summary>
public class StatAttribute : BaseStatAttribute
{
    private float _statValue;

    /// <summary>
    /// Initializes a new instance of the <see cref="StatAttribute"/> class.
    /// </summary>
    public StatAttribute()
        : base(null!, AggregateType.AddRaw)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="StatAttribute"/> class.
    /// </summary>
    /// <param name="definition">The definition.</param>
    /// <param name="baseValue">The base value.</param>
    public StatAttribute(AttributeDefinition definition, float baseValue)
        : base(definition, AggregateType.AddRaw)
    {
        this._statValue = baseValue;
    }

    /// <summary>
    /// Gets or sets the value.
    /// </summary>
    /// <value>
    /// The value.
    /// </value>
    public new virtual float Value
    {
        get
        {
            if (this.Definition?.MaximumValue is { } maxValue)
            {
                return Math.Min(maxValue, this._statValue);
            }

            return this._statValue;
        }

        set
        {
            // Written this way, a value which isn't a number (NaN) can be replaced.
            if (!(Math.Abs(this._statValue - value) <= 0.01f))
            {
                this._statValue = value;
                this.RaiseValueChanged();
            }
        }
    }

    /// <summary>
    /// Changes the value depending on its current value, without losing a change which another thread makes at the same time.
    /// </summary>
    /// <param name="update">Calculates the new value of the current one. It's called again when another thread was faster.</param>
    /// <returns>The value before and after this change.</returns>
    /// <remarks>
    /// Works without a lock, so the <see cref="BaseAttribute.ValueChanged"/> handlers are free to change other
    /// attributes and can't cause a deadlock.
    /// </remarks>
    public (float Previous, float Current) Update(Func<float, float> update)
    {
        while (true)
        {
            var rawValue = Volatile.Read(ref this._statValue);
            var previous = Math.Min(rawValue, this.Definition?.MaximumValue ?? float.PositiveInfinity);
            var current = Math.Min(update(previous), this.Definition?.MaximumValue ?? float.PositiveInfinity);
            if (Math.Abs(previous - current) <= 0.01f)
            {
                return (previous, previous);
            }

            var foundValue = Interlocked.CompareExchange(ref this._statValue, current, rawValue);
            if (BitConverter.SingleToInt32Bits(foundValue) == BitConverter.SingleToInt32Bits(rawValue))
            {
                this.RaiseValueChanged();
                return (previous, current);
            }
        }
    }

    /// <inheritdoc/>
    protected override float ValueGetter => this._statValue;
}