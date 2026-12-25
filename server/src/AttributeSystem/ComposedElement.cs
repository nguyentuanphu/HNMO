// <copyright file="ComposedElement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// An element which calculates its value like a <see cref="ComposableAttribute"/> from a constant part and from
/// attributes, for example the strength of a buff which depends on the energy of the player.
/// </summary>
public sealed class ComposedElement : OnDemandElement
{
    private readonly AttributeDefinition _definition;
    private readonly float? _maximumValue;
    private readonly IElement? _constantPart;
    private readonly IReadOnlyList<(IElement Input, IElement Operand, InputOperator Operator)> _relatedParts;

    /// <summary>The composition which follows the sources, as long as somebody listens.</summary>
    private volatile Composition? _live;

    /// <summary>
    /// Initializes a new instance of the <see cref="ComposedElement"/> class.
    /// </summary>
    /// <param name="definition">The definition of the attribute for which the element is meant.</param>
    /// <param name="aggregateType">The aggregate type of the element and of its related parts.</param>
    /// <param name="maximumValue">The maximum value.</param>
    /// <param name="constantPart">The constant part.</param>
    /// <param name="relatedParts">The parts which depend on attributes.</param>
    public ComposedElement(AttributeDefinition definition, AggregateType aggregateType, float? maximumValue, IElement? constantPart, IEnumerable<(IElement Input, IElement Operand, InputOperator Operator)> relatedParts)
    {
        this._definition = definition;
        this.AggregateType = aggregateType;
        this._maximumValue = maximumValue;
        this._constantPart = constantPart;
        this._relatedParts = relatedParts.ToList();
    }

    /// <inheritdoc />
    public override AggregateType AggregateType { get; }

    /// <inheritdoc />
    protected override float CalculateValue()
    {
        if (this._live is { } live)
        {
            return live.Attribute.Value;
        }

        using var composition = new Composition(this);
        return composition.Attribute.Value;
    }

    /// <inheritdoc />
    protected override void StartListening()
    {
        var live = new Composition(this);
        live.Attribute.ValueChanged += this.OnSourceChanged;
        this._live = live;
    }

    /// <inheritdoc />
    protected override void StopListening()
    {
        var live = this._live;
        this._live = null;
        if (live is not null)
        {
            live.Attribute.ValueChanged -= this.OnSourceChanged;
            live.Dispose();
        }
    }

    private sealed class Composition : IDisposable
    {
        private readonly List<AttributeRelationshipElement> _relations = [];

        public Composition(ComposedElement parent)
        {
            this.Attribute = new ComposableAttribute(parent._definition, parent.AggregateType, parent._maximumValue);
            foreach (var (input, operand, inputOperator) in parent._relatedParts)
            {
                var relation = new AttributeRelationshipElement([input], operand, inputOperator) { AggregateType = parent.AggregateType };
                this._relations.Add(relation);
                this.Attribute.AddElement(relation);
            }

            if (parent._constantPart is { } constantPart)
            {
                this.Attribute.AddElement(constantPart);
            }
        }

        public ComposableAttribute Attribute { get; }

        public void Dispose()
        {
            this.Attribute.Dispose();
            this._relations.ForEach(r => r.Dispose());
        }
    }
}
