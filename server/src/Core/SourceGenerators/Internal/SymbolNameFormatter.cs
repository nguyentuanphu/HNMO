// <copyright file="SymbolNameFormatter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.SourceGenerators.Internal;

using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

/// <summary>
/// Shared Roslyn symbol formatting, identifier escaping, and attribute constant rendering utilities.
/// </summary>
internal static class SymbolNameFormatter
{
    public static readonly SymbolDisplayFormat GlobalNullableFormat =
        SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(
            SymbolDisplayFormat.FullyQualifiedFormat.MiscellaneousOptions | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    public static string FormatWithoutGlobal(INamedTypeSymbol typeSymbol)
    {
        var segments = new Stack<string>();
        for (INamedTypeSymbol? current = typeSymbol; current is not null; current = current.ContainingType)
        {
            segments.Push(current.Name);
        }

        var nestedChain = string.Join(".", segments);
        return typeSymbol.ContainingNamespace.IsGlobalNamespace
            ? nestedChain
            : typeSymbol.ContainingNamespace.ToDisplayString() + "." + nestedChain;
    }

    public static string FormatRuntimeMetadataFullName(INamedTypeSymbol typeSymbol)
    {
        var nestedParts = new Stack<string>();
        for (INamedTypeSymbol? current = typeSymbol; current is not null; current = current.ContainingType)
        {
            nestedParts.Push(current.MetadataName);
        }

        var typeChain = string.Join("+", nestedParts);
        return typeSymbol.ContainingNamespace.IsGlobalNamespace
            ? typeChain
            : typeSymbol.ContainingNamespace.ToDisplayString() + "." + typeChain;
    }

    public static bool IsValidNamespaceName(string? assemblyOrNamespaceName)
    {
        if (string.IsNullOrEmpty(assemblyOrNamespaceName))
        {
            return false;
        }

        var parts = assemblyOrNamespaceName!.Split('.');
        for (var i = 0; i < parts.Length; i++)
        {
            if (!SyntaxFacts.IsValidIdentifier(parts[i]))
            {
                return false;
            }
        }

        return true;
    }

    public static string EscapeIfKeyword(string identifier)
    {
        return SyntaxFacts.GetKeywordKind(identifier) != SyntaxKind.None
            ? "@" + identifier
            : identifier;
    }

    public static bool HasEnclosingGenericType(INamedTypeSymbol symbol)
    {
        for (INamedTypeSymbol? outer = symbol.ContainingType; outer is not null; outer = outer.ContainingType)
        {
            if (outer.IsGenericType)
            {
                return true;
            }
        }

        return false;
    }

    public static IEnumerable<INamedTypeSymbol> EnumerateAllNamedTypes(INamespaceSymbol rootNamespace)
    {
        var nsWorklist = new Stack<INamespaceSymbol>();
        nsWorklist.Push(rootNamespace);

        while (nsWorklist.Count > 0)
        {
            var currentNs = nsWorklist.Pop();
            foreach (var member in currentNs.GetMembers())
            {
                if (member is INamespaceSymbol childNs)
                {
                    nsWorklist.Push(childNs);
                }
                else if (member is INamedTypeSymbol topType)
                {
                    foreach (var item in EnumerateTypeTree(topType))
                    {
                        yield return item;
                    }
                }
            }
        }
    }

    public static string RenderAttributeCreation(AttributeData attribute)
    {
        var attrType = attribute.AttributeClass!.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
        var builder = new StringBuilder();
        builder.Append("new ");
        builder.Append(attrType);
        builder.Append('(');

        for (var i = 0; i < attribute.ConstructorArguments.Length; i++)
        {
            if (i > 0)
            {
                builder.Append(", ");
            }

            builder.Append(RenderTypedConstant(attribute.ConstructorArguments[i]));
        }

        builder.Append(')');

        if (attribute.NamedArguments.Length > 0)
        {
            builder.Append(" { ");
            for (var i = 0; i < attribute.NamedArguments.Length; i++)
            {
                if (i > 0)
                {
                    builder.Append(", ");
                }

                var named = attribute.NamedArguments[i];
                builder.Append(EscapeIfKeyword(named.Key));
                builder.Append(" = ");
                builder.Append(RenderTypedConstant(named.Value));
            }

            builder.Append(" }");
        }

        return builder.ToString();
    }

    private static IEnumerable<INamedTypeSymbol> EnumerateTypeTree(INamedTypeSymbol rootType)
    {
        var stack = new Stack<INamedTypeSymbol>();
        stack.Push(rootType);
        while (stack.Count > 0)
        {
            var current = stack.Pop();
            yield return current;
            var children = current.GetTypeMembers();
            for (var i = children.Length - 1; i >= 0; i--)
            {
                stack.Push(children[i]);
            }
        }
    }

    private static string RenderTypedConstant(TypedConstant constant)
    {
        if (constant.IsNull)
        {
            return "null";
        }

        switch (constant.Kind)
        {
            case TypedConstantKind.Array:
                var arraySymbol = (IArrayTypeSymbol)constant.Type!;
                var elemDisplay = arraySymbol.ElementType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                var renderedItems = new string[constant.Values.Length];
                for (var i = 0; i < constant.Values.Length; i++)
                {
                    renderedItems[i] = RenderTypedConstant(constant.Values[i]);
                }

                return $"new {elemDisplay}[] {{ {string.Join(", ", renderedItems)} }}";

            case TypedConstantKind.Type:
                var targetType = (ITypeSymbol)constant.Value!;
                return $"typeof({targetType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)})";

            case TypedConstantKind.Enum:
                var enumType = constant.Type!.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                return $"({enumType}){RenderPrimitiveValue(constant.Value!)}";

            default:
                return RenderPrimitiveValue(constant.Value!);
        }
    }

    private static string RenderPrimitiveValue(object rawValue)
    {
        return rawValue switch
        {
            bool flag => flag ? "true" : "false",
            string text => SymbolDisplay.FormatLiteral(text, quote: true),
            char ch => SymbolDisplay.FormatLiteral(ch, quote: true),
            byte u8 => "(byte)" + u8.ToString(CultureInfo.InvariantCulture),
            sbyte i8 => "(sbyte)" + i8.ToString(CultureInfo.InvariantCulture),
            short i16 => "(short)" + i16.ToString(CultureInfo.InvariantCulture),
            ushort u16 => "(ushort)" + u16.ToString(CultureInfo.InvariantCulture),
            int i32 => i32.ToString(CultureInfo.InvariantCulture),
            uint u32 => u32.ToString(CultureInfo.InvariantCulture) + "U",
            long i64 => i64.ToString(CultureInfo.InvariantCulture) + "L",
            ulong u64 => u64.ToString(CultureInfo.InvariantCulture) + "UL",
            float f32 => float.IsNaN(f32)
                ? "float.NaN"
                : float.IsPositiveInfinity(f32)
                    ? "float.PositiveInfinity"
                    : float.IsNegativeInfinity(f32)
                        ? "float.NegativeInfinity"
                        : f32.ToString("R", CultureInfo.InvariantCulture) + "F",
            double f64 => double.IsNaN(f64)
                ? "double.NaN"
                : double.IsPositiveInfinity(f64)
                    ? "double.PositiveInfinity"
                    : double.IsNegativeInfinity(f64)
                        ? "double.NegativeInfinity"
                        : f64.ToString("R", CultureInfo.InvariantCulture) + "D",
            decimal dec => dec.ToString(CultureInfo.InvariantCulture) + "M",
            _ => SymbolDisplay.FormatPrimitive(rawValue, quoteStrings: true, useHexadecimalNumbers: false),
        };
    }
}
