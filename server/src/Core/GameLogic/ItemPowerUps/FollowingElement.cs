// <copyright file="FollowingElement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.AttributeSystem;

/// <summary>
/// A value which is calculated from another one and changes with it.
/// </summary>
internal sealed class FollowingElement : IElement, IDisposable
{
    private readonly IElement _source;
    private readonly Func<float, float> _calculate;

    /// <summary>Initializes a new instance of the <see cref="FollowingElement"/> class.</summary>
    /// <param name="source">The other value.</param>
    /// <param name="aggregateType">How this value is added.</param>
    /// <param name="calculate">Calculates this value from the other one. Without it, both are the same.</param>
    public FollowingElement(IElement source, AggregateType aggregateType, Func<float, float>? calculate = null)
    {
        this._source = source;
        this._calculate = calculate ?? (value => value);
        this.AggregateType = aggregateType;
        source.ValueChanged += this.OnSourceChanged;
    }

    /// <inheritdoc />
    public event EventHandler? ValueChanged;

    /// <inheritdoc />
    public float Value => this._calculate(this._source.Value);

    /// <inheritdoc />
    public AggregateType AggregateType { get; }

    /// <inheritdoc />
    public void Dispose() => this._source.ValueChanged -= this.OnSourceChanged;

    private void OnSourceChanged(object? sender, EventArgs e) => this.ValueChanged?.Invoke(this, EventArgs.Empty);
}
