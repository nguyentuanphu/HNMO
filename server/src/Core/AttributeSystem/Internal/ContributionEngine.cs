// <copyright file="ContributionEngine.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

/// <summary>
/// Copy-on-write contributor buffer operations, composable reduction, and binary relationship evaluation.
/// </summary>
internal static class ContributionEngine
{
    /// <summary>
    /// Allocates a new immutable array containing <paramref name="existing"/> followed by <paramref name="addition"/>.
    /// </summary>
    internal static IElement[] AppendImmutable(IElement[] existing, IElement addition)
    {
        int priorLength = existing.Length;
        var expanded = new IElement[priorLength + 1];
        if (priorLength > 0)
        {
            existing.AsSpan().CopyTo(expanded);
        }

        expanded[priorLength] = addition;
        return expanded;
    }

    /// <summary>
    /// Allocates a new immutable array with the first occurrence of <paramref name="target"/> removed, if present.
    /// </summary>
    internal static bool TryDetachFirstImmutable(IElement[] existing, IElement target, out IElement[] updated)
    {
        int matchOffset = Array.IndexOf(existing, target);
        if (matchOffset < 0)
        {
            updated = existing;
            return false;
        }

        int shrunkLength = existing.Length - 1;
        if (shrunkLength == 0)
        {
            updated = [];
            return true;
        }

        var shrunk = new IElement[shrunkLength];
        ReadOnlySpan<IElement> sliceSource = existing;
        sliceSource[..matchOffset].CopyTo(shrunk);
        sliceSource[(matchOffset + 1)..].CopyTo(shrunk.AsSpan(matchOffset));
        updated = shrunk;
        return true;
    }

    /// <summary>
    /// Folds a contributor snapshot across all four <see cref="AggregateType"/> partitions and applies optional upper caps.
    /// </summary>
    internal static float ReduceSnapshot(ReadOnlySpan<IElement> contributors, float? innerCeiling, float? definitionCeiling)
    {
        if (contributors.IsEmpty)
        {
            return 0.0f;
        }

        double preScaleTotal = 0.0;
        double postScaleTotal = 0.0;
        float scaleProduct = 1.0f;
        float highestMax = 0.0f;
        bool hasMaxElement = false;
        bool onlyMultipliers = true;

        foreach (IElement item in contributors)
        {
            switch (item.AggregateType)
            {
                case AggregateType.AddRaw:
                    preScaleTotal += item.Value;
                    onlyMultipliers = false;
                    break;

                case AggregateType.Multiplicate:
                    scaleProduct *= item.Value;
                    break;

                case AggregateType.AddFinal:
                    postScaleTotal += item.Value;
                    onlyMultipliers = false;
                    break;

                case AggregateType.Maximum:
                    onlyMultipliers = false;
                    float candidate = item.Value;
                    if (!hasMaxElement || Comparer<float>.Default.Compare(candidate, highestMax) > 0)
                    {
                        highestMax = candidate;
                        hasMaxElement = true;
                    }

                    break;

                default:
                    onlyMultipliers = false;
                    break;
            }
        }

        float baseQuantity = onlyMultipliers
            ? 1.0f
            : (float)preScaleTotal + highestMax;

        float combinedTotal = (baseQuantity * scaleProduct) + (float)postScaleTotal;
        combinedTotal = ScalarMath.ClampByMin(combinedTotal, innerCeiling);
        return ScalarMath.ClampByMin(combinedTotal, definitionCeiling);
    }

    /// <summary>
    /// Evaluates a binary <see cref="InputOperator"/> formula over summed upstream inputs and a live operand element.
    /// </summary>
    internal static float EvaluateBinaryFormula(ReadOnlySpan<IElement> upstreamSources, IElement liveOperand, InputOperator opKind)
    {
        float aggregatedInput = ScalarMath.SumAsDoubleThenNarrow(upstreamSources);
        float operandSample = liveOperand.Value;

        switch (opKind)
        {
            case InputOperator.Multiply:
                return aggregatedInput * operandSample;

            case InputOperator.Add:
                return aggregatedInput + operandSample;

            case InputOperator.Exponentiate:
                return (float)Math.Pow((double)aggregatedInput, (double)operandSample);

            case InputOperator.ExponentiateByAttribute:
                return (float)Math.Pow((double)operandSample, (double)aggregatedInput);

            case InputOperator.Maximum:
                return Math.Max(aggregatedInput, operandSample);

            case InputOperator.Minimum:
                return Math.Min(aggregatedInput, operandSample);

            default:
                throw new InvalidOperationException($"Unrecognized InputOperator ordinal '{(int)opKind}'.");
        }
    }
}
