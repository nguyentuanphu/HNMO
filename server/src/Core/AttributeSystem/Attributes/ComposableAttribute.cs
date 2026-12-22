// <copyright file="ComposableAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

using System.Collections.ObjectModel;
using System.Threading;

/// <summary>
/// Dynamically aggregates contributor elements using copy-on-write snapshots and an epoch-stamped memoization slot.
/// </summary>
public class ComposableAttribute : BaseAttribute, IComposableAttribute, IDisposable
{
    private readonly Lock _mutationGate = new();
    private readonly float? _localCap;
    private IElement[] _contributors = [];
    private StampedMemoSlot _memoSlot;

    /// <summary>
    /// Initializes a new instance of the <see cref="ComposableAttribute"/> class.
    /// </summary>
    /// <param name="definition">The attribute definition.</param>
    /// <param name="aggregateType">The aggregation role when used as an upstream contributor.</param>
    /// <param name="maximumValue">An optional inner upper bound applied prior to <see cref="AttributeDefinition.MaximumValue"/>.</param>
    public ComposableAttribute(
        AttributeDefinition definition,
        AggregateType aggregateType = AggregateType.AddRaw,
        float? maximumValue = null)
        : base(definition, aggregateType)
    {
        this._localCap = maximumValue;
    }

    /// <inheritdoc />
    public IEnumerable<IElement> Elements
    {
        get
        {
            IElement[] captured = Volatile.Read(ref this._contributors);
            return new ReadOnlyCollection<IElement>(captured);
        }
    }

    /// <inheritdoc />
    public override float Value
    {
        get
        {
            if (this._memoSlot.TryReadWarm(out float hit))
            {
                return hit;
            }

            IElement[] capturedItems;
            ulong observedEpoch;
            lock (this._mutationGate)
            {
                if (this._memoSlot.TryReadWarm(out hit))
                {
                    return hit;
                }

                capturedItems = this._contributors;
                observedEpoch = this._memoSlot.CurrentEpoch;
            }

            float reduced = ContributionEngine.ReduceSnapshot(
                capturedItems,
                this._localCap,
                this.Definition?.MaximumValue);

            lock (this._mutationGate)
            {
                this._memoSlot.StoreIfEpochMatches(observedEpoch, reduced);
            }

            return reduced;
        }
    }

    /// <summary>
    /// Gets a value indicating whether zero contributors are currently attached.
    /// </summary>
    internal bool HasNoContributors => Volatile.Read(ref this._contributors).Length == 0;

    /// <inheritdoc />
    public IComposableAttribute AddElement(IElement element)
    {
        lock (this._mutationGate)
        {
            IElement[] expanded = ContributionEngine.AppendImmutable(this._contributors, element);
            Volatile.Write(ref this._contributors, expanded);

            if (!this._memoSlot.IsDetached)
            {
                element.ValueChanged += this.HandleContributorSignal;
            }

            this._memoSlot.InvalidateUnderGate();
        }

        this.RaiseValueChanged();
        return this;
    }

    /// <inheritdoc />
    public void RemoveElement(IElement element)
    {
        bool detached = false;
        lock (this._mutationGate)
        {
            if (ContributionEngine.TryDetachFirstImmutable(this._contributors, element, out IElement[] remaining))
            {
                Volatile.Write(ref this._contributors, remaining);
                element.ValueChanged -= this.HandleContributorSignal;
                this._memoSlot.InvalidateUnderGate();
                detached = true;
            }
        }

        if (detached)
        {
            this.RaiseValueChanged();
        }
    }

    /// <summary>
    /// Detaches event listeners from all currently held contributors while preserving existing elements and warm cache state.
    /// </summary>
    public void Dispose()
    {
        IElement[] activeContributors;
        lock (this._mutationGate)
        {
            if (!this._memoSlot.TryBeginDetachUnderGate())
            {
                return;
            }

            activeContributors = this._contributors;
        }

        foreach (IElement item in activeContributors)
        {
            item.ValueChanged -= this.HandleContributorSignal;
        }
    }

    private void HandleContributorSignal(object? source, EventArgs args)
    {
        lock (this._mutationGate)
        {
            this._memoSlot.InvalidateUnderGate();
        }

        this.RaiseValueChanged();
    }
}
