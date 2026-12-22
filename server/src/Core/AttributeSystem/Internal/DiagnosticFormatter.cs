// <copyright file="DiagnosticFormatter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.AttributeSystem;

using System.Globalization;
using System.Text;

/// <summary>
/// Diagnostic text formatters for elements, attributes, relationships, and attribute containers.
/// </summary>
internal static class DiagnosticFormatter
{
    private static readonly string[] OperatorGlyphTable = ["*", "+", "^", "^", "<max>", "<min>"];

    /// <summary>
    /// Maps an <see cref="InputOperator"/> ordinal to its diagnostic symbol, or <see cref="string.Empty"/> when out of range.
    /// </summary>
    internal static string MapOperatorSymbol(InputOperator opKind)
    {
        int ordinal = (int)opKind;
        return (uint)ordinal < (uint)OperatorGlyphTable.Length
            ? OperatorGlyphTable[ordinal]
            : string.Empty;
    }

    /// <summary>
    /// Formats a leaf or composite element as <c>"&lt;value&gt; (&lt;role&gt;)"</c>.
    /// </summary>
    internal static string FormatElementLabel(float currentScalar, AggregateType role)
    {
        return string.Concat(currentScalar.ToString(), " (", role.ToString(), ")");
    }

    /// <summary>
    /// Formats a named attribute as <c>"&lt;designation&gt;: &lt;value&gt;"</c>.
    /// </summary>
    internal static string FormatNamedAttribute(string? designation, float currentScalar)
    {
        return string.Concat(designation, ": ", currentScalar.ToString());
    }

    /// <summary>
    /// Formats a constant attribute as <c>"&lt;designation&gt;: &lt;value&gt; (&lt;role&gt;)"</c>.
    /// </summary>
    internal static string FormatConstAttribute(string? designation, float currentScalar, AggregateType role)
    {
        return string.Concat(designation, ": ", currentScalar.ToString(), " (", role.ToString(), ")");
    }

    /// <summary>
    /// Formats an <see cref="AttributeRelationship"/> diagnostic expression.
    /// </summary>
    internal static string FormatRelationshipFormula(
        AttributeDefinition? targetDef,
        AttributeDefinition? inputDef,
        AttributeDefinition? operandDef,
        float literalOperand,
        InputOperator opKind,
        AggregateType targetRole)
    {
        string symbol = MapOperatorSymbol(opKind);
        string? rhsText = operandDef is not null
            ? operandDef.ToString()
            : literalOperand.ToString(CultureInfo.InvariantCulture);

        if (targetDef is null)
        {
            return string.Concat(inputDef?.ToString(), " ", symbol, " ", rhsText);
        }

        string combiner = targetRole == AggregateType.Multiplicate ? "*=" : "+=";
        string? lhsTerm = opKind == InputOperator.ExponentiateByAttribute ? rhsText : inputDef?.ToString();
        string? rhsTerm = opKind == InputOperator.ExponentiateByAttribute ? inputDef?.ToString() : rhsText;
        return string.Concat(targetDef.ToString(), " ", combiner, " ", lhsTerm, " ", symbol, " ", rhsTerm);
    }

    /// <summary>
    /// Formats an <see cref="AttributeSystem"/> snapshot into <c>Stat Attributes:</c> and <c>Others:</c> sections.
    /// </summary>
    internal static string FormatRegistryReport(ReadOnlySpan<IAttribute> snapshot)
    {
        var output = new StringBuilder();
        output.AppendLine("Stat Attributes:");
        foreach (IAttribute entry in snapshot)
        {
            if (entry is StatAttribute statNode)
            {
                output.Append("  ")
                    .Append(statNode.Definition?.Designation)
                    .Append(": ")
                    .AppendLine(statNode.Value.ToString());
            }
        }

        output.AppendLine("Others:");
        foreach (IAttribute entry in snapshot)
        {
            if (entry is IComposableAttribute compositeNode)
            {
                output.Append("  ")
                    .Append(compositeNode.Definition?.Designation)
                    .Append(": ")
                    .AppendLine(compositeNode.Value.ToString());
            }
        }

        return output.ToString();
    }
}
