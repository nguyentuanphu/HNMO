// <copyright file="AttributeRelationshipElement.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

using System.Collections.ObjectModel;
using System.Threading;

/// <summary>
/// Evaluates a memoized binary formula over snapshotted upstream input elements and a live operand element.
/// </summary>
public class AttributeRelationshipElement : SimpleElement, IDisposable
{
    private readonly Lock _evaluationGate = new();
    private readonly IElement[] _upstreamNodes;
    private readonly ReadOnlyCollection<IElement> _upstreamView;
    private IElement _operandNode;
    private InputOperator _binaryOp;
    private StampedMemoSlot _memoSlot;

    /// <summary>
    /// Initializes a new instance of the <see cref="AttributeRelationshipElement"/> class.
    /// </summary>
    /// <param name="inputElements">The upstream elements snapshotted at construction time.</param>
    /// <param name="inputOperand">The operand element evaluated on demand.</param>
    /// <param name="inputOperator">The binary operator combining the summed inputs and operand.</param>
    public AttributeRelationshipElement(
        IEnumerable<IElement> inputElements,
        IElement inputOperand,
        InputOperator inputOperator)
    {
        this._upstreamNodes = [.. inputElements];
        this._upstreamView = new ReadOnlyCollection<IElement>(this._upstreamNodes);
        this._operandNode = inputOperand;
        this._binaryOp = inputOperator;

        foreach (IElement upstream in this._upstreamNodes)
        {
            upstream.ValueChanged += this.HandleUpstreamSignal;
        }

        this._operandNode.ValueChanged += this.HandleUpstreamSignal;
    }

    /// <summary>
    /// Gets a read-only view of the upstream input elements captured at construction.
    /// </summary>
    public IEnumerable<IElement> InputElements => this._upstreamView;

    /// <summary>
    /// Gets or sets the operand element. Post-construction reassignment neither rewires event subscriptions nor clears the memoized result.
    /// </summary>
    public IElement InputOperand
    {
        get => this._operandNode;
        set => this._operandNode = value;
    }

    /// <summary>
    /// Gets or sets the binary operator. Post-construction reassignment does not clear the memoized result.
    /// </summary>
    public InputOperator InputOperator
    {
        get => this._binaryOp;
        set => this._binaryOp = value;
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

            ulong observedEpoch;
            lock (this._evaluationGate)
            {
                if (this._memoSlot.TryReadWarm(out hit))
                {
                    return hit;
                }

                observedEpoch = this._memoSlot.CurrentEpoch;
            }

            float evaluated = ContributionEngine.EvaluateBinaryFormula(
                this._upstreamNodes,
                this._operandNode,
                this._binaryOp);

            lock (this._evaluationGate)
            {
                this._memoSlot.StoreIfEpochMatches(observedEpoch, evaluated);
            }

            return evaluated;
        }
    }

    /// <summary>
    /// Detaches event subscriptions from all snapshotted upstream elements and the current <see cref="InputOperand"/>.
    /// </summary>
    public void Dispose()
    {
        lock (this._evaluationGate)
        {
            if (!this._memoSlot.TryBeginDetachUnderGate())
            {
                return;
            }
        }

        foreach (IElement upstream in this._upstreamNodes)
        {
            upstream.ValueChanged -= this.HandleUpstreamSignal;
        }

        this._operandNode.ValueChanged -= this.HandleUpstreamSignal;
    }

    private void HandleUpstreamSignal(object? source, EventArgs args)
    {
        lock (this._evaluationGate)
        {
            this._memoSlot.InvalidateUnderGate();
        }

        this.RaiseValueChanged();
    }
}
