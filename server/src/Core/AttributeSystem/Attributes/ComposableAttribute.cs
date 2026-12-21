// <copyright file="ComposableAttribute.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Aggregates a dynamic set of child elements using a version-guarded lazy cache.
/// </summary>
public class ComposableAttribute : BaseAttribute, IComposableAttribute, IDisposable
{
    private readonly object _sync = new();
    private readonly float? _innerMaximumValue;
    private IElement[] _elements = Array.Empty<IElement>();
    private float? _cachedValue;
    private long _version;
    private bool _isDisposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="ComposableAttribute"/> class.
    /// </summary>
    /// <param name="definition">The attribute definition.</param>
    /// <param name="aggregateType">The aggregation role of this composable attribute when used as an element elsewhere.</param>
    /// <param name="maximumValue">An optional inner upper cap applied before <see cref="AttributeDefinition.MaximumValue"/>.</param>
    public ComposableAttribute(
        AttributeDefinition definition,
        AggregateType aggregateType = AggregateType.AddRaw,
        float? maximumValue = null)
        : base(definition, aggregateType)
    {
        this._innerMaximumValue = maximumValue;
    }

    /// <inheritdoc />
    public IEnumerable<IElement> Elements
    {
        get
        {
            IElement[] snapshot;
            lock (this._sync)
            {
                snapshot = this._elements;
            }

            return Array.AsReadOnly(snapshot);
        }
    }

    /// <inheritdoc />
    public override float Value
    {
        get
        {
            if (this._cachedValue is { } cached)
            {
                return cached;
            }

            IElement[] snapshot;
            long versionAtStart;
            lock (this._sync)
            {
                if (this._cachedValue is { } cachedUnderLock)
                {
                    return cachedUnderLock;
                }

                snapshot = this._elements;
                versionAtStart = this._version;
            }

            var computed = this.Evaluate(snapshot);

            lock (this._sync)
            {
                if (this._version == versionAtStart)
                {
                    this._cachedValue = computed;
                }
            }

            return computed;
        }
    }

    /// <inheritdoc />
    public IComposableAttribute AddElement(IElement element)
    {
        lock (this._sync)
        {
            var next = new IElement[this._elements.Length + 1];
            Array.Copy(this._elements, next, this._elements.Length);
            next[^1] = element;
            this._elements = next;

            if (!this._isDisposed)
            {
                element.ValueChanged += this.OnElementValueChanged;
            }

            this._version++;
            this._cachedValue = null;
        }

        this.RaiseValueChanged();
        return this;
    }

    /// <inheritdoc />
    public void RemoveElement(IElement element)
    {
        bool removed = false;
        lock (this._sync)
        {
            var index = Array.IndexOf(this._elements, element);
            if (index >= 0)
            {
                var next = new IElement[this._elements.Length - 1];
                if (index > 0)
                {
                    Array.Copy(this._elements, 0, next, 0, index);
                }

                if (index < this._elements.Length - 1)
                {
                    Array.Copy(this._elements, index + 1, next, index, this._elements.Length - index - 1);
                }

                this._elements = next;
                element.ValueChanged -= this.OnElementValueChanged;
                this._version++;
                this._cachedValue = null;
                removed = true;
            }
        }

        if (removed)
        {
            this.RaiseValueChanged();
        }
    }

    /// <summary>
    /// Unsubscribes from all currently attached elements without removing them or clearing any cached value.
    /// </summary>
    public void Dispose()
    {
        IElement[] toUnsubscribe;
        lock (this._sync)
        {
            if (this._isDisposed)
            {
                return;
            }

            this._isDisposed = true;
            toUnsubscribe = this._elements;
        }

        for (int i = 0; i < toUnsubscribe.Length; i++)
        {
            toUnsubscribe[i].ValueChanged -= this.OnElementValueChanged;
        }
    }

    private float Evaluate(IElement[] snapshot)
    {
        if (snapshot.Length == 0)
        {
            return 0.0f;
        }

        double rawSum = 0.0;
        for (int i = 0; i < snapshot.Length; i++)
        {
            if (snapshot[i].AggregateType == AggregateType.AddRaw)
            {
                rawSum += snapshot[i].Value;
            }
        }

        float raw = (float)rawSum;

        float mult = 1.0f;
        for (int i = 0; i < snapshot.Length; i++)
        {
            if (snapshot[i].AggregateType == AggregateType.Multiplicate)
            {
                mult *= snapshot[i].Value;
            }
        }

        double finalSum = 0.0;
        for (int i = 0; i < snapshot.Length; i++)
        {
            if (snapshot[i].AggregateType == AggregateType.AddFinal)
            {
                finalSum += snapshot[i].Value;
            }
        }

        float final = (float)finalSum;

        float maxVal = 0.0f;
        bool hasMax = false;
        var floatComparer = Comparer<float>.Default;
        for (int i = 0; i < snapshot.Length; i++)
        {
            if (snapshot[i].AggregateType == AggregateType.Maximum)
            {
                var candidate = snapshot[i].Value;
                if (!hasMax || floatComparer.Compare(candidate, maxVal) > 0)
                {
                    maxVal = candidate;
                    hasMax = true;
                }
            }
        }

        raw = raw + maxVal;

        bool multiplierOnly = true;
        for (int i = 0; i < snapshot.Length; i++)
        {
            if (snapshot[i].AggregateType != AggregateType.Multiplicate)
            {
                multiplierOnly = false;
                break;
            }
        }

        if (multiplierOnly)
        {
            raw = 1.0f;
        }

        float result = (raw * mult) + final;

        if (this._innerMaximumValue is { } innerMax)
        {
            result = Math.Min(innerMax, result);
        }

        if (this.Definition?.MaximumValue is { } defMax)
        {
            result = Math.Min(defMax, result);
        }

        return result;
    }

    private void OnElementValueChanged(object? sender, EventArgs e)
    {
        lock (this._sync)
        {
            this._version++;
            this._cachedValue = null;
        }

        this.RaiseValueChanged();
    }
}
