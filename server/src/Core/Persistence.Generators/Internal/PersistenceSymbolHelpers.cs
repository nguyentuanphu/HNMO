// <copyright file="PersistenceSymbolHelpers.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Generators.Internal;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

/// <summary>
/// Symbol traversal, naming, and built-in <c>JsonMetadataServices</c> mapping helpers for persistence generators.
/// </summary>
internal static class PersistenceSymbolHelpers
{
    public static readonly SymbolDisplayFormat CanonicalFullTypeFormat = new(
        typeQualificationStyle: SymbolDisplayTypeQualificationStyle.NameAndContainingTypesAndNamespaces,
        genericsOptions: SymbolDisplayGenericsOptions.IncludeTypeParameters);

    private const string MetadataServicesPrefix = "global::System.Text.Json.Serialization.Metadata.JsonMetadataServices.";

    public static string FormatWithoutGlobal(INamedTypeSymbol symbol)
    {
        var chain = new Stack<string>();
        for (INamedTypeSymbol? current = symbol; current is not null; current = current.ContainingType)
        {
            chain.Push(current.Name);
        }

        var joinedTypes = string.Join(".", chain);
        return symbol.ContainingNamespace.IsGlobalNamespace
            ? joinedTypes
            : symbol.ContainingNamespace.ToDisplayString() + "." + joinedTypes;
    }

    public static string BuildConverterClassName(INamedTypeSymbol entityType)
    {
        var names = new Stack<string>();
        for (INamedTypeSymbol? current = entityType; current is not null; current = current.ContainingType)
        {
            names.Push(current.Name);
        }

        return string.Join("_", names) + "ReferenceResolvingConverter";
    }

    public static string EscapeIfKeyword(string identifier)
    {
        return SyntaxFacts.GetKeywordKind(identifier) != SyntaxKind.None
            ? "@" + identifier
            : identifier;
    }

    public static bool IsValidNamespaceName(string? candidate)
    {
        if (string.IsNullOrEmpty(candidate))
        {
            return false;
        }

        var segments = candidate!.Split('.');
        for (var i = 0; i < segments.Length; i++)
        {
            if (!SyntaxFacts.IsValidIdentifier(segments[i]))
            {
                return false;
            }
        }

        return true;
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

    public static bool IsNonNullableValueType(ITypeSymbol typeSymbol)
    {
        return typeSymbol.IsValueType
            && typeSymbol.OriginalDefinition.SpecialType != SpecialType.System_Nullable_T;
    }

    public static IEnumerable<INamedTypeSymbol> EnumerateTypesInDefinitionOrder(INamespaceSymbol globalNamespace)
    {
        var nestedQueue = new Queue<INamedTypeSymbol>();
        var nsStack = new Stack<INamespaceSymbol>();
        nsStack.Push(globalNamespace);

        while (nsStack.Count > 0)
        {
            var currentNs = nsStack.Pop();
            foreach (var member in currentNs.GetMembers())
            {
                if (member is INamespaceSymbol childNs)
                {
                    nsStack.Push(childNs);
                }
                else if (member is INamedTypeSymbol topLevelType)
                {
                    yield return topLevelType;
                    foreach (var directNested in topLevelType.GetTypeMembers())
                    {
                        nestedQueue.Enqueue(directNested);
                    }
                }
            }
        }

        while (nestedQueue.Count > 0)
        {
            var nestedType = nestedQueue.Dequeue();
            yield return nestedType;
            foreach (var deeperNested in nestedType.GetTypeMembers())
            {
                nestedQueue.Enqueue(deeperNested);
            }
        }
    }

    public static string RenderBuiltInConverterFactoryExpression(ITypeSymbol valueType)
    {
        if (valueType is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullableType)
        {
            var underlyingDisplay = nullableType.TypeArguments[0].ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            return $"static options => {MetadataServicesPrefix}GetNullableConverter<{underlyingDisplay}>(options)";
        }

        if (valueType.TypeKind == TypeKind.Enum)
        {
            var enumDisplay = valueType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            return $"static options => {MetadataServicesPrefix}GetEnumConverter<{enumDisplay}>(options)";
        }

        if (valueType is IArrayTypeSymbol { IsSZArray: true, ElementType.SpecialType: SpecialType.System_Byte })
        {
            return $"static _ => {MetadataServicesPrefix}ByteArrayConverter";
        }

        var scalarConverterProperty = valueType.SpecialType switch
        {
            SpecialType.System_Boolean => "BooleanConverter",
            SpecialType.System_Byte => "ByteConverter",
            SpecialType.System_SByte => "SByteConverter",
            SpecialType.System_Char => "CharConverter",
            SpecialType.System_Int16 => "Int16Converter",
            SpecialType.System_UInt16 => "UInt16Converter",
            SpecialType.System_Int32 => "Int32Converter",
            SpecialType.System_UInt32 => "UInt32Converter",
            SpecialType.System_Int64 => "Int64Converter",
            SpecialType.System_UInt64 => "UInt64Converter",
            SpecialType.System_Single => "SingleConverter",
            SpecialType.System_Double => "DoubleConverter",
            SpecialType.System_Decimal => "DecimalConverter",
            SpecialType.System_String => "StringConverter",
            SpecialType.System_DateTime => "DateTimeConverter",
            _ => ResolveWellKnownSystemConverterProperty(valueType),
        };

        if (scalarConverterProperty is not null)
        {
            return $"static _ => {MetadataServicesPrefix}{scalarConverterProperty}";
        }

        return "null";
    }

    private static string? ResolveWellKnownSystemConverterProperty(ITypeSymbol typeSymbol)
    {
        if (typeSymbol is not INamedTypeSymbol named || named.ContainingType is not null)
        {
            return null;
        }

        if (named.ContainingNamespace.ToDisplayString() != "System")
        {
            return null;
        }

        return named.Name switch
        {
            "Guid" => "GuidConverter",
            "DateTimeOffset" => "DateTimeOffsetConverter",
            "TimeSpan" => "TimeSpanConverter",
            "DateOnly" => "DateOnlyConverter",
            "TimeOnly" => "TimeOnlyConverter",
            "Uri" => "UriConverter",
            "Version" => "VersionConverter",
            _ => null,
        };
    }
}
