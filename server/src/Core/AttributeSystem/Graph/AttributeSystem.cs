// <copyright file="AttributeSystem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System.Collections;

namespace HNMO.AttributeSystem;

/// <summary>
/// Default thread-safe container managing stat attributes, composable attributes, and owned attribute relationships.
/// </summary>
public class AttributeSystem : IAttributeSystem, IEnumerable<IAttribute>, IDisposable
{
    private readonly object _sync = new();
    private readonly Dictionary<AttributeDefinition, IAttribute> _attributes = new();
    private readonly List<AttributeRelationshipElement> _ownedRelationships = new();
    private bool _isDisposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="AttributeSystem"/> class.
    /// </summary>
    /// <param name="statAttributes">The mutable base stat attributes inserted directly without wrapping.</param>
    /// <param name="baseAttributes">The constant base attributes added as composable elements.</param>
    /// <param name="attributeRelationships">The intra-system relationships wired onto this instance.</param>
    public AttributeSystem(
        IEnumerable<StatAttribute> statAttributes,
        IEnumerable<IAttribute> baseAttributes,
        IEnumerable<AttributeRelationship> attributeRelationships)
    {
        foreach (var stat in statAttributes)
        {
            this._attributes.Add(stat.Definition, stat);
        }

        foreach (var baseAttribute in baseAttributes)
        {
            this.AddElement(baseAttribute, baseAttribute.Definition);
        }

        foreach (var relationship in attributeRelationships)
        {
            this.AddAttributeRelationship(relationship, this, relationship.AggregateType);
        }
    }

    /// <inheritdoc />
    public float this[AttributeDefinition attributeDefinition]
    {
        get => this.GetValueOfAttribute(attributeDefinition);
        set => this.SetStatAttribute(attributeDefinition, value);
    }

    /// <inheritdoc />
    public float GetValueOfAttribute(AttributeDefinition attributeDefinition)
    {
        if (attributeDefinition is null)
        {
            return 0.0f;
        }

        IAttribute? attribute;
        lock (this._sync)
        {
            this._attributes.TryGetValue(attributeDefinition, out attribute);
        }

        if (attribute is null)
        {
            return 0.0f;
        }

        var actualDefinition = (attribute as BaseAttribute)?.Definition ?? attributeDefinition;
        var value = attribute.Value;
        if (actualDefinition.MaximumValue is { } max && value > max)
        {
            return max;
        }

        return value;
    }

    /// <summary>
    /// Sets the value of an existing <see cref="StatAttribute"/> matching <paramref name="attributeDefinition"/>.
    /// </summary>
    /// <param name="attributeDefinition">The stat attribute definition.</param>
    /// <param name="value">The new raw value to assign.</param>
    /// <returns><c>true</c> if a matching <see cref="StatAttribute"/> was found; otherwise <c>false</c>.</returns>
    public bool SetStatAttribute(AttributeDefinition attributeDefinition, float value)
    {
        if (attributeDefinition is null)
        {
            return false;
        }

        StatAttribute? stat;
        lock (this._sync)
        {
            if (!this._attributes.TryGetValue(attributeDefinition, out var attribute) || attribute is not StatAttribute statAttribute)
            {
                return false;
            }

            stat = statAttribute;
        }

        stat.Value = value;
        return true;
    }

    /// <summary>
    /// Gets the composable attribute for the specified definition, or null if absent or non-composable.
    /// </summary>
    /// <param name="attributeDefinition">The attribute definition.</param>
    /// <returns>The matching <see cref="IComposableAttribute"/>, or null.</returns>
    public IComposableAttribute? GetComposableAttribute(AttributeDefinition attributeDefinition)
    {
        lock (this._sync)
        {
            return this._attributes.TryGetValue(attributeDefinition, out var attribute)
                ? attribute as IComposableAttribute
                : null;
        }
    }

    /// <inheritdoc />
    public IElement GetOrCreateAttribute(AttributeDefinition attributeDefinition)
    {
        IAttribute? attribute;
        ComposableAttribute? created = null;
        lock (this._sync)
        {
            if (!this._attributes.TryGetValue(attributeDefinition, out attribute))
            {
                created = new ComposableAttribute(attributeDefinition);
                attribute = created;
                this._attributes.Add(attributeDefinition, created);
            }
        }

        if (created is not null)
        {
            this.OnAttributeAdded(created);
        }

        return attribute;
    }

    /// <inheritdoc />
    public void AddElement(IElement element, AttributeDefinition targetAttribute)
    {
        IComposableAttribute composable;
        ComposableAttribute? created = null;
        lock (this._sync)
        {
            if (this._attributes.TryGetValue(targetAttribute, out var existing))
            {
                if (existing is not IComposableAttribute existingComposable)
                {
                    throw new ArgumentException($"Target attribute '{targetAttribute.Designation}' is not composable.", nameof(targetAttribute));
                }

                composable = existingComposable;
            }
            else
            {
                created = new ComposableAttribute(targetAttribute);
                composable = created;
                this._attributes.Add(targetAttribute, created);
            }
        }

        if (created is not null)
        {
            this.OnAttributeAdded(created);
        }

        composable.AddElement(element);
    }

    /// <inheritdoc />
    public void RemoveElement(IElement element, AttributeDefinition targetAttribute)
    {
        IComposableAttribute composable;
        lock (this._sync)
        {
            if (!this._attributes.TryGetValue(targetAttribute, out var existing))
            {
                return;
            }

            if (existing is not IComposableAttribute existingComposable)
            {
                throw new ArgumentException($"Target attribute '{targetAttribute.Designation}' is not composable.", nameof(targetAttribute));
            }

            composable = existingComposable;
        }

        composable.RemoveElement(element);

        lock (this._sync)
        {
            if (!composable.Elements.Any()
                && this._attributes.TryGetValue(targetAttribute, out var current)
                && ReferenceEquals(current, composable))
            {
                this._attributes.Remove(targetAttribute);
            }
        }
    }

    /// <inheritdoc />
    public void AddAttributeRelationship(AttributeRelationship relationship, IAttributeSystem sourceAttributeHolder, AggregateType aggregateType)
    {
        var target = this.GetOrCreateAttribute(relationship.GetTargetAttribute());
        if (target is not IComposableAttribute composable)
        {
            return;
        }

        var relationshipElement = this.CreateRelatedAttribute(relationship, sourceAttributeHolder, aggregateType);
        lock (this._sync)
        {
            this._ownedRelationships.Add(relationshipElement);
        }

        composable.AddElement(relationshipElement);
    }

    /// <summary>
    /// Creates an untracked <see cref="AttributeRelationshipElement"/> wired to <paramref name="sourceAttributeHolder"/>. The caller is responsible for disposing the returned element.
    /// </summary>
    /// <param name="relationship">The relationship specification.</param>
    /// <param name="sourceAttributeHolder">The source attribute system.</param>
    /// <param name="aggregateType">The aggregation role for the created element.</param>
    /// <returns>A newly created <see cref="AttributeRelationshipElement"/>.</returns>
    public AttributeRelationshipElement CreateRelatedAttribute(
        AttributeRelationship relationship,
        IAttributeSystem sourceAttributeHolder,
        AggregateType aggregateType)
    {
        var inputElement = sourceAttributeHolder.GetOrCreateAttribute(relationship.GetInputAttribute());
        var operandElement = relationship.GetOperandElement(sourceAttributeHolder);
        return new AttributeRelationshipElement([inputElement], operandElement, relationship.InputOperator)
        {
            AggregateType = aggregateType,
        };
    }

    /// <inheritdoc />
    public IEnumerator<IAttribute> GetEnumerator()
    {
        IAttribute[] snapshot;
        lock (this._sync)
        {
            snapshot = this._attributes.Values.ToArray();
        }

        return ((IEnumerable<IAttribute>)snapshot).GetEnumerator();
    }

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => this.GetEnumerator();

    /// <summary>
    /// Disposes all currently stored <see cref="ComposableAttribute"/> instances and all owned <see cref="AttributeRelationshipElement"/> instances.
    /// </summary>
    public void Dispose()
    {
        IAttribute[] attributesSnapshot;
        AttributeRelationshipElement[] relationshipsSnapshot;
        lock (this._sync)
        {
            if (this._isDisposed)
            {
                return;
            }

            this._isDisposed = true;
            attributesSnapshot = this._attributes.Values.ToArray();
            relationshipsSnapshot = this._ownedRelationships.ToArray();
            this._ownedRelationships.Clear();
        }

        for (int i = 0; i < attributesSnapshot.Length; i++)
        {
            if (attributesSnapshot[i] is ComposableAttribute composable)
            {
                composable.Dispose();
            }
        }

        for (int i = 0; i < relationshipsSnapshot.Length; i++)
        {
            relationshipsSnapshot[i].Dispose();
        }
    }

    /// <inheritdoc />
    public override string ToString()
    {
        IAttribute[] snapshot;
        lock (this._sync)
        {
            snapshot = this._attributes.Values.ToArray();
        }

        var builder = new StringBuilder();
        builder.AppendLine("Stat Attributes:");
        for (int i = 0; i < snapshot.Length; i++)
        {
            if (snapshot[i] is StatAttribute stat)
            {
                builder.Append("  ").Append(stat.Definition?.Designation).Append(": ").AppendLine(stat.Value.ToString());
            }
        }

        builder.AppendLine("Others:");
        for (int i = 0; i < snapshot.Length; i++)
        {
            if (snapshot[i] is IComposableAttribute composable)
            {
                builder.Append("  ").Append(composable.Definition?.Designation).Append(": ").AppendLine(composable.Value.ToString());
            }
        }

        return builder.ToString();
    }

    /// <summary>
    /// Invoked outside the internal lock whenever a new <see cref="ComposableAttribute"/> is created and inserted into the system.
    /// </summary>
    /// <param name="attribute">The newly added attribute.</param>
    protected virtual void OnAttributeAdded(IAttribute attribute)
    {
    }

    /// <summary>
    /// Extension hook invoked when an attribute is explicitly removed.
    /// </summary>
    /// <param name="attribute">The removed attribute.</param>
    protected virtual void OnAttributeRemoved(IAttribute attribute)
    {
    }
}
