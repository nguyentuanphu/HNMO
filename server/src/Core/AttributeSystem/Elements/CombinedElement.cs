// <copyright file="CombinedElement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Computes the live, uncached sum of a pair of elements sharing an identical <see cref="AggregateType"/>.
/// </summary>
public class CombinedElement : IElement
{
    private readonly IElement _leftTerm;
    private readonly IElement _rightTerm;

    /// <summary>
    /// Initializes a new instance of the <see cref="CombinedElement"/> class.
    /// </summary>
    /// <param name="element1">The first contributing element.</param>
    /// <param name="element2">The second contributing element.</param>
    /// <exception cref="ArgumentException">Thrown when <paramref name="element1"/> and <paramref name="element2"/> differ in <see cref="IElement.AggregateType"/>.</exception>
    public CombinedElement(IElement element1, IElement element2)
    {
        AggregateType leftRole = element1.AggregateType;
        if (leftRole != element2.AggregateType)
        {
            throw new ArgumentException("Cannot combine elements that have distinct aggregation roles.");
        }

        this._leftTerm = element1;
        this._rightTerm = element2;
        this._leftTerm.ValueChanged += this.RelayTermNotification;
        this._rightTerm.ValueChanged += this.RelayTermNotification;
    }

    /// <inheritdoc />
    public event EventHandler? ValueChanged;

    /// <inheritdoc />
    public float Value
    {
        get
        {
            float combined = this._leftTerm.Value + this._rightTerm.Value;
            return combined;
        }
    }

    /// <inheritdoc />
    public AggregateType AggregateType => this._leftTerm.AggregateType;

    /// <inheritdoc />
    public override string ToString()
    {
        return DiagnosticFormatter.FormatElementLabel(this.Value, this.AggregateType);
    }

    private void RelayTermNotification(object? source, EventArgs args)
    {
        EventHandler? subscribers = this.ValueChanged;
        if (subscribers is not null)
        {
            subscribers(this, EventArgs.Empty);
        }
    }
}
