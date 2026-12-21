// <copyright file="CombinedElement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Represents the uncached sum of two elements sharing the same <see cref="AggregateType"/>.
/// </summary>
public class CombinedElement : IElement
{
    private readonly IElement _first;
    private readonly IElement _second;

    /// <summary>
    /// Initializes a new instance of the <see cref="CombinedElement"/> class.
    /// </summary>
    /// <param name="element1">The first element.</param>
    /// <param name="element2">The second element.</param>
    /// <exception cref="ArgumentException">Thrown when the two elements have different <see cref="AggregateType"/> values.</exception>
    public CombinedElement(IElement element1, IElement element2)
    {
        if (element1.AggregateType != element2.AggregateType)
        {
            throw new ArgumentException("Combined elements must share the same AggregateType.");
        }

        this._first = element1;
        this._second = element2;
        this._first.ValueChanged += this.OnSourceValueChanged;
        this._second.ValueChanged += this.OnSourceValueChanged;
    }

    /// <inheritdoc />
    public event EventHandler? ValueChanged;

    /// <inheritdoc />
    public float Value => this._first.Value + this._second.Value;

    /// <inheritdoc />
    public AggregateType AggregateType => this._first.AggregateType;

    /// <inheritdoc />
    public override string ToString() => $"{this.Value} ({this.AggregateType})";

    private void OnSourceValueChanged(object? sender, EventArgs e) => this.ValueChanged?.Invoke(this, EventArgs.Empty);
}
