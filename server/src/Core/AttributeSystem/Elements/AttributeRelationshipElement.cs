// <copyright file="AttributeRelationshipElement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Evaluates a lazily cached formula over a snapshot of input elements and an operand element.
/// </summary>
public class AttributeRelationshipElement : SimpleElement, IDisposable
{
    private readonly object _sync = new();
    private readonly IElement[] _inputElements;
    private float? _cachedValue;
    private long _version;
    private bool _isDisposed;

    /// <summary>
    /// Initializes a new instance of the <see cref="AttributeRelationshipElement"/> class.
    /// </summary>
    /// <param name="inputElements">The input elements to snapshot and sum in double precision.</param>
    /// <param name="inputOperand">The live operand element.</param>
    /// <param name="inputOperator">The operator applied to the input sum and operand.</param>
    public AttributeRelationshipElement(
        IEnumerable<IElement> inputElements,
        IElement inputOperand,
        InputOperator inputOperator)
    {
        this._inputElements = inputElements.ToArray();
        this.InputOperand = inputOperand;
        this.InputOperator = inputOperator;

        for (int i = 0; i < this._inputElements.Length; i++)
        {
            this._inputElements[i].ValueChanged += this.OnDependencyValueChanged;
        }

        this.InputOperand.ValueChanged += this.OnDependencyValueChanged;
    }

    /// <summary>
    /// Gets the snapshotted input elements feeding this relationship.
    /// </summary>
    public IEnumerable<IElement> InputElements => Array.AsReadOnly(this._inputElements);

    /// <summary>
    /// Gets or sets the operand element. Changing this property post-construction does not re-subscribe or invalidate the cache.
    /// </summary>
    public IElement InputOperand { get; set; }

    /// <summary>
    /// Gets or sets the operator. Changing this property post-construction does not invalidate the cache.
    /// </summary>
    public InputOperator InputOperator { get; set; }

    /// <inheritdoc />
    public override float Value
    {
        get
        {
            if (this._cachedValue is { } cached)
            {
                return cached;
            }

            long versionAtStart;
            lock (this._sync)
            {
                if (this._cachedValue is { } cachedUnderLock)
                {
                    return cachedUnderLock;
                }

                versionAtStart = this._version;
            }

            var computed = this.Evaluate();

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

    /// <summary>
    /// Unsubscribes from the snapshotted input elements and the current <see cref="InputOperand"/>.
    /// </summary>
    public void Dispose()
    {
        lock (this._sync)
        {
            if (this._isDisposed)
            {
                return;
            }

            this._isDisposed = true;
        }

        for (int i = 0; i < this._inputElements.Length; i++)
        {
            this._inputElements[i].ValueChanged -= this.OnDependencyValueChanged;
        }

        this.InputOperand.ValueChanged -= this.OnDependencyValueChanged;
    }

    private float Evaluate()
    {
        double sum = 0.0;
        for (int i = 0; i < this._inputElements.Length; i++)
        {
            sum += this._inputElements[i].Value;
        }

        var inputSum = (float)sum;
        var operand = this.InputOperand.Value;

        return this.InputOperator switch
        {
            InputOperator.Multiply => inputSum * operand,
            InputOperator.Add => inputSum + operand,
            InputOperator.Exponentiate => (float)Math.Pow(inputSum, operand),
            InputOperator.ExponentiateByAttribute => (float)Math.Pow(operand, inputSum),
            InputOperator.Maximum => Math.Max(inputSum, operand),
            InputOperator.Minimum => Math.Min(inputSum, operand),
            _ => throw new InvalidOperationException($"Unsupported InputOperator value: {this.InputOperator}."),
        };
    }

    private void OnDependencyValueChanged(object? sender, EventArgs e)
    {
        lock (this._sync)
        {
            this._version++;
            this._cachedValue = null;
        }

        this.RaiseValueChanged();
    }
}
