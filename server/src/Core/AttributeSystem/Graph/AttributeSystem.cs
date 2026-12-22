// <copyright file="AttributeSystem.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

using System.Collections;
using System.Threading;

/// <summary>
/// Thread-safe reactive attribute graph hosting base stats, composable attributes, and directed relationships.
/// </summary>
public class AttributeSystem : IAttributeSystem, IEnumerable<IAttribute>, IDisposable
{
    private readonly Lock _registryGate = new();
    private readonly Dictionary<AttributeDefinition, IAttribute> _nodeDirectory = new();
    private readonly List<AttributeRelationshipElement> _managedLinks = [];
    private bool _disposalCompleted;

    /// <summary>
    /// Initializes a new instance of the <see cref="AttributeSystem"/> class.
    /// </summary>
    /// <param name="statAttributes">Stat attributes registered directly by definition.</param>
    /// <param name="baseAttributes">Seed attributes attached via composable wrappers.</param>
    /// <param name="attributeRelationships">Self-referential relationships wired onto this container.</param>
    public AttributeSystem(
        IEnumerable<StatAttribute> statAttributes,
        IEnumerable<IAttribute> baseAttributes,
        IEnumerable<AttributeRelationship> attributeRelationships)
    {
        foreach (StatAttribute statEntry in statAttributes)
        {
            this._nodeDirectory.Add(statEntry.Definition, statEntry);
        }

        foreach (IAttribute seedEntry in baseAttributes)
        {
            this.AddElement(seedEntry, seedEntry.Definition);
        }

        foreach (AttributeRelationship linkSpec in attributeRelationships)
        {
            this.AddAttributeRelationship(linkSpec, this, linkSpec.AggregateType);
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

        IAttribute? locatedNode;
        lock (this._registryGate)
        {
            this._nodeDirectory.TryGetValue(attributeDefinition, out locatedNode);
        }

        if (locatedNode is null)
        {
            return 0.0f;
        }

        AttributeDefinition effectiveMetadata = locatedNode is BaseAttribute baseNode && baseNode.Definition is not null
            ? baseNode.Definition
            : attributeDefinition;

        float rawReading = locatedNode.Value;
        return ScalarMath.CapWhenGreater(rawReading, effectiveMetadata.MaximumValue);
    }

    /// <summary>
    /// Assigns a new raw value when <paramref name="attributeDefinition"/> resolves to a registered <see cref="StatAttribute"/>.
    /// </summary>
    /// <param name="attributeDefinition">The stat definition key.</param>
    /// <param name="value">The proposed raw stat value.</param>
    /// <returns><c>true</c> if a matching <see cref="StatAttribute"/> existed; otherwise <c>false</c>.</returns>
    public bool SetStatAttribute(AttributeDefinition attributeDefinition, float value)
    {
        if (attributeDefinition is null)
        {
            return false;
        }

        StatAttribute? targetStat;
        lock (this._registryGate)
        {
            this._nodeDirectory.TryGetValue(attributeDefinition, out IAttribute? found);
            targetStat = found as StatAttribute;
        }

        if (targetStat is null)
        {
            return false;
        }

        targetStat.Value = value;
        return true;
    }

    /// <summary>
    /// Looks up the <see cref="IComposableAttribute"/> registered under <paramref name="attributeDefinition"/>, if any.
    /// </summary>
    /// <param name="attributeDefinition">The attribute definition key.</param>
    /// <returns>The registered <see cref="IComposableAttribute"/>, or <c>null</c> when absent or non-composable.</returns>
    public IComposableAttribute? GetComposableAttribute(AttributeDefinition attributeDefinition)
    {
        lock (this._registryGate)
        {
            this._nodeDirectory.TryGetValue(attributeDefinition, out IAttribute? found);
            return found as IComposableAttribute;
        }
    }

    /// <inheritdoc />
    public IElement GetOrCreateAttribute(AttributeDefinition attributeDefinition)
    {
        return this.ResolveOrAllocateSlot(attributeDefinition, requireComposable: false);
    }

    /// <inheritdoc />
    public void AddElement(IElement element, AttributeDefinition targetAttribute)
    {
        var compositeTarget = (IComposableAttribute)this.ResolveOrAllocateSlot(targetAttribute, requireComposable: true);
        compositeTarget.AddElement(element);
    }

    /// <inheritdoc />
    public void RemoveElement(IElement element, AttributeDefinition targetAttribute)
    {
        IComposableAttribute? compositeTarget;
        lock (this._registryGate)
        {
            if (!this._nodeDirectory.TryGetValue(targetAttribute, out IAttribute? registered))
            {
                return;
            }

            compositeTarget = registered as IComposableAttribute
                ?? throw new ArgumentException($"Attribute '{targetAttribute.Designation}' does not accept dynamic elements.", nameof(targetAttribute));
        }

        compositeTarget.RemoveElement(element);

        lock (this._registryGate)
        {
            if (IsComposableDepleted(compositeTarget)
                && this._nodeDirectory.TryGetValue(targetAttribute, out IAttribute? latest)
                && ReferenceEquals(latest, compositeTarget))
            {
                this._nodeDirectory.Remove(targetAttribute);
            }
        }
    }

    /// <inheritdoc />
    public void AddAttributeRelationship(
        AttributeRelationship relationship,
        IAttributeSystem sourceAttributeHolder,
        AggregateType aggregateType)
    {
        IElement resolvedTarget = this.GetOrCreateAttribute(relationship.GetTargetAttribute());
        if (resolvedTarget is not IComposableAttribute compositeTarget)
        {
            return;
        }

        AttributeRelationshipElement linkNode = this.CreateRelatedAttribute(relationship, sourceAttributeHolder, aggregateType);
        lock (this._registryGate)
        {
            this._managedLinks.Add(linkNode);
        }

        compositeTarget.AddElement(linkNode);
    }

    /// <summary>
    /// Constructs an unowned <see cref="AttributeRelationshipElement"/> bound to <paramref name="sourceAttributeHolder"/>.
    /// </summary>
    /// <param name="relationship">The relationship formula descriptor.</param>
    /// <param name="sourceAttributeHolder">The source container providing input and operand attributes.</param>
    /// <param name="aggregateType">The aggregation role assigned to the created relationship element.</param>
    /// <returns>A newly wired <see cref="AttributeRelationshipElement"/> whose lifetime is managed by the caller.</returns>
    public AttributeRelationshipElement CreateRelatedAttribute(
        AttributeRelationship relationship,
        IAttributeSystem sourceAttributeHolder,
        AggregateType aggregateType)
    {
        IElement upstreamInput = sourceAttributeHolder.GetOrCreateAttribute(relationship.GetInputAttribute());
        IElement liveOperand = relationship.GetOperandElement(sourceAttributeHolder);
        var linkNode = new AttributeRelationshipElement([upstreamInput], liveOperand, relationship.InputOperator);
        linkNode.AggregateType = aggregateType;
        return linkNode;
    }

    /// <inheritdoc />
    public IEnumerator<IAttribute> GetEnumerator()
    {
        IAttribute[] snapshot = this.CaptureDirectorySnapshot();
        return ((IEnumerable<IAttribute>)snapshot).GetEnumerator();
    }

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator()
    {
        return this.GetEnumerator();
    }

    /// <summary>
    /// Detaches subscriptions across all currently registered composable attributes and owned relationship elements.
    /// </summary>
    public void Dispose()
    {
        IAttribute[] nodesToRelease;
        AttributeRelationshipElement[] linksToRelease;
        lock (this._registryGate)
        {
            if (this._disposalCompleted)
            {
                return;
            }

            this._disposalCompleted = true;
            nodesToRelease = new IAttribute[this._nodeDirectory.Count];
            this._nodeDirectory.Values.CopyTo(nodesToRelease, 0);
            linksToRelease = [.. this._managedLinks];
            this._managedLinks.Clear();
        }

        foreach (IAttribute entry in nodesToRelease)
        {
            if (entry is ComposableAttribute compositeEntry)
            {
                compositeEntry.Dispose();
            }
        }

        foreach (AttributeRelationshipElement link in linksToRelease)
        {
            link.Dispose();
        }
    }

    /// <inheritdoc />
    public override string ToString()
    {
        IAttribute[] snapshot = this.CaptureDirectorySnapshot();
        return DiagnosticFormatter.FormatRegistryReport(snapshot);
    }

    /// <summary>
    /// Notification hook invoked outside the registry lock when a new <see cref="ComposableAttribute"/> is allocated.
    /// </summary>
    /// <param name="attribute">The newly added composable attribute.</param>
    protected virtual void OnAttributeAdded(IAttribute attribute)
    {
    }

    /// <summary>
    /// Notification hook reserved for explicit attribute removal.
    /// </summary>
    /// <param name="attribute">The removed attribute.</param>
    protected virtual void OnAttributeRemoved(IAttribute attribute)
    {
    }

    private static bool IsComposableDepleted(IComposableAttribute candidate)
    {
        return candidate is ComposableAttribute concreteNode
            ? concreteNode.HasNoContributors
            : !candidate.Elements.Any();
    }

    private IAttribute ResolveOrAllocateSlot(AttributeDefinition definition, bool requireComposable)
    {
        IAttribute? resultNode;
        ComposableAttribute? newlyAllocated = null;
        lock (this._registryGate)
        {
            if (this._nodeDirectory.TryGetValue(definition, out resultNode))
            {
                if (requireComposable && resultNode is not IComposableAttribute)
                {
                    throw new ArgumentException($"Attribute '{definition.Designation}' does not accept dynamic elements.", nameof(definition));
                }
            }
            else
            {
                newlyAllocated = new ComposableAttribute(definition);
                resultNode = newlyAllocated;
                this._nodeDirectory.Add(definition, newlyAllocated);
            }
        }

        if (newlyAllocated is not null)
        {
            this.OnAttributeAdded(newlyAllocated);
        }

        return resultNode;
    }

    private IAttribute[] CaptureDirectorySnapshot()
    {
        lock (this._registryGate)
        {
            var buffer = new IAttribute[this._nodeDirectory.Count];
            this._nodeDirectory.Values.CopyTo(buffer, 0);
            return buffer;
        }
    }
}
