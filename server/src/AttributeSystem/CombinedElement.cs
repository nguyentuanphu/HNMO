// <copyright file="CombinedElement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// An element which combines two elements into one.
/// </summary>
public class CombinedElement : OnDemandElement
{
    private readonly IElement _element1;
    private readonly IElement _element2;

    /// <summary>
    /// Initializes a new instance of the <see cref="CombinedElement"/> class.
    /// </summary>
    /// <param name="element1">The first element.</param>
    /// <param name="element2">The second element.</param>
    /// <exception cref="ArgumentException">The aggregate type of both elements need to match.</exception>
    public CombinedElement(IElement element1, IElement element2)
    {
        if (element1.AggregateType != element2.AggregateType)
        {
            throw new ArgumentException($"The aggregate type of both elements need to match. Element1: {element1.AggregateType}, Element2: {element2.AggregateType}");
        }

        this._element1 = element1;
        this._element2 = element2;
    }

    /// <inheritdoc />
    public override AggregateType AggregateType => this._element1.AggregateType;

    /// <inheritdoc />
    protected override float CalculateValue() => this._element1.Value + this._element2.Value;

    /// <inheritdoc />
    protected override void StartListening()
    {
        this._element1.ValueChanged += this.OnSourceChanged;
        this._element2.ValueChanged += this.OnSourceChanged;
    }

    /// <inheritdoc />
    protected override void StopListening()
    {
        this._element1.ValueChanged -= this.OnSourceChanged;
        this._element2.ValueChanged -= this.OnSourceChanged;
    }
}
