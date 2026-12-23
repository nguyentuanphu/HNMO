// <copyright file="CountingAttributes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.NPC;

using HNMO.AttributeSystem;

/// <summary>Attributes whose elements count who listens to them.</summary>
/// <param name="attributes">The real attributes.</param>
internal sealed class CountingAttributes(IAttributeSystem attributes) : IAttributeSystem
{
    /// <summary>Gets what's given out for each attribute.</summary>
    public CountingElement Element { get; } = new();

    public float this[AttributeDefinition attributeDefinition]
    {
        get => attributes[attributeDefinition];
        set => attributes[attributeDefinition] = value;
    }

    public float GetValueOfAttribute(AttributeDefinition attributeDefinition) => attributes.GetValueOfAttribute(attributeDefinition);

    public void AddElement(IElement element, AttributeDefinition targetAttribute) => attributes.AddElement(element, targetAttribute);

    public void RemoveElement(IElement element, AttributeDefinition targetAttribute) => attributes.RemoveElement(element, targetAttribute);

    public void AddAttributeRelationship(AttributeRelationship relationship, IAttributeSystem sourceAttributeHolder, AggregateType aggregateType)
        => attributes.AddAttributeRelationship(relationship, sourceAttributeHolder, aggregateType);

    public IElement GetOrCreateAttribute(AttributeDefinition attributeDefinition) => this.Element;

    /// <summary>An element with the value 40.</summary>
    public sealed class CountingElement : IElement
    {
        public event EventHandler? ValueChanged
        {
            add
            {
                this.Added++;
                this.Listeners++;
            }

            remove => this.Listeners--;
        }

        /// <summary>Gets how many have ever listened.</summary>
        public int Added { get; private set; }

        /// <summary>Gets how many listen now.</summary>
        public int Listeners { get; private set; }

        public float Value => 40;

        public AggregateType AggregateType => AggregateType.AddRaw;
    }
}
