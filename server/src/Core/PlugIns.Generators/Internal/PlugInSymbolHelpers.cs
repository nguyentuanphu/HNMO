// <copyright file="PlugInSymbolHelpers.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.PlugIns.Generators.Internal;

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;

/// <summary>
/// Symbol traversal, naming, and identifier validation helpers for plug-in incremental generators.
/// </summary>
internal static class PlugInSymbolHelpers
{
    public static readonly SymbolDisplayFormat GlobalNullableFormat =
        SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(
            SymbolDisplayFormat.FullyQualifiedFormat.MiscellaneousOptions | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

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

    public static string BuildProxyClassName(INamedTypeSymbol interfaceSymbol)
    {
        var outerNames = new Stack<string>();
        for (INamedTypeSymbol? outer = interfaceSymbol.ContainingType; outer is not null; outer = outer.ContainingType)
        {
            outerNames.Push(outer.Name);
        }

        var strippedInterfaceName = StripSingleLeadingI(interfaceSymbol.Name);
        if (outerNames.Count == 0)
        {
            return strippedInterfaceName + "Proxy";
        }

        return string.Join("_", outerNames) + "_" + strippedInterfaceName + "Proxy";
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

    private static string StripSingleLeadingI(string rawInterfaceName)
    {
        if (rawInterfaceName.Length > 1 && rawInterfaceName[0] == 'I' && !char.IsLower(rawInterfaceName[1]))
        {
            return rawInterfaceName.Substring(1);
        }

        return rawInterfaceName;
    }
}
