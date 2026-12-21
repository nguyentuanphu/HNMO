// <copyright file="ChatCommandArgumentsGenerator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.SourceGenerators;

using System.Threading;
using HNMO.SourceGenerators.Internal;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

/// <summary>
/// Incremental Roslyn source generator that emits compile-time property metadata and static
/// setter delegates for chat command <c>ArgumentsBase</c> types.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class ChatCommandArgumentsGenerator : IIncrementalGenerator
{
    private const string ArgumentsBaseMetadataName = "HNMO.GameLogic.PlugIns.ChatCommands.ArgumentsBase";
    private const string ArgumentAttrMetadataName = "HNMO.GameLogic.PlugIns.ChatCommands.ArgumentAttribute";
    private const string ValidValuesAttrMetadataName = "HNMO.GameLogic.PlugIns.ChatCommands.ValidValuesAttribute";
    private const string RangeAttrMetadataName = "System.ComponentModel.DataAnnotations.RangeAttribute";
    private const string ValueRefAttrMetadataName = "HNMO.GameLogic.PlugIns.ChatCommands.ValueReferenceAttribute";

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var catalogProvider = context.CompilationProvider
            .Select(static (compilation, cancellationToken) => BuildArgumentsCatalog(compilation, cancellationToken));

        context.RegisterSourceOutput(
            catalogProvider,
            static (productionContext, catalog) =>
            {
                if (catalog is not null)
                {
                    var code = RenderArgumentsInitializer(catalog);
                    productionContext.AddSource("GeneratedChatCommandArguments.g.cs", SourceText.From(code, Encoding.UTF8));
                }
            });
    }

    private static ChatCommandCatalogBlueprint? BuildArgumentsCatalog(
        Compilation compilation,
        CancellationToken cancellationToken)
    {
        var argumentsBaseSymbol = compilation.GetTypeByMetadataName(ArgumentsBaseMetadataName);
        var argumentAttrSymbol = compilation.GetTypeByMetadataName(ArgumentAttrMetadataName);
        var validValuesAttrSymbol = compilation.GetTypeByMetadataName(ValidValuesAttrMetadataName);
        var rangeAttrSymbol = compilation.GetTypeByMetadataName(RangeAttrMetadataName);
        var valueRefAttrSymbol = compilation.GetTypeByMetadataName(ValueRefAttrMetadataName);

        if (argumentsBaseSymbol is null
            || argumentAttrSymbol is null
            || validValuesAttrSymbol is null
            || rangeAttrSymbol is null
            || valueRefAttrSymbol is null)
        {
            return null;
        }

        var entries = new List<ChatArgsTypeEntry>();
        foreach (var candidate in SymbolNameFormatter.EnumerateAllNamedTypes(compilation.Assembly.GlobalNamespace))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (candidate.TypeKind != TypeKind.Class
                || candidate.IsStatic
                || candidate.IsGenericType
                || SymbolNameFormatter.HasEnclosingGenericType(candidate))
            {
                continue;
            }

            if (!compilation.IsSymbolAccessibleWithin(candidate, compilation.Assembly)
                || !IsOrInheritsFrom(candidate, argumentsBaseSymbol))
            {
                continue;
            }

            if (!TryExtractWritableProperties(
                    compilation,
                    candidate,
                    argumentAttrSymbol,
                    validValuesAttrSymbol,
                    rangeAttrSymbol,
                    valueRefAttrSymbol,
                    out var propEntries))
            {
                continue;
            }

            var sortKey = SymbolNameFormatter.FormatWithoutGlobal(candidate);
            var globalTypeName = candidate.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            entries.Add(new ChatArgsTypeEntry(sortKey, globalTypeName, new StructuralList<ChatArgsPropertyEntry>(propEntries)));
        }

        if (entries.Count == 0)
        {
            return null;
        }

        entries.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.SortKey, right.SortKey));

        var targetNamespace = SymbolNameFormatter.IsValidNamespaceName(compilation.AssemblyName)
            ? compilation.AssemblyName!
            : string.Empty;

        return new ChatCommandCatalogBlueprint(
            targetNamespace,
            new StructuralList<ChatArgsTypeEntry>(entries.ToArray()));
    }

    private static bool IsOrInheritsFrom(INamedTypeSymbol candidate, INamedTypeSymbol targetBase)
    {
        for (INamedTypeSymbol? current = candidate; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, targetBase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryExtractWritableProperties(
        Compilation compilation,
        INamedTypeSymbol argsClass,
        INamedTypeSymbol argumentAttrSymbol,
        INamedTypeSymbol validValuesAttrSymbol,
        INamedTypeSymbol rangeAttrSymbol,
        INamedTypeSymbol valueRefAttrSymbol,
        out ChatArgsPropertyEntry[] result)
    {
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        var collected = new List<ChatArgsPropertyEntry>();

        for (INamedTypeSymbol? current = argsClass;
             current is not null && current.SpecialType != SpecialType.System_Object;
             current = current.BaseType)
        {
            foreach (var member in current.GetMembers())
            {
                if (member is not IPropertySymbol prop || prop.IsIndexer || !seenNames.Add(prop.Name))
                {
                    continue;
                }

                var isPublicProp = prop.GetMethod?.DeclaredAccessibility == Accessibility.Public
                    || prop.SetMethod?.DeclaredAccessibility == Accessibility.Public;
                if (!isPublicProp || prop.SetMethod is null)
                {
                    continue;
                }

                if (prop.IsStatic
                    || prop.SetMethod.IsInitOnly
                    || !compilation.IsSymbolAccessibleWithin(prop.SetMethod, compilation.Assembly)
                    || !compilation.IsSymbolAccessibleWithin(prop.Type, compilation.Assembly))
                {
                    result = Array.Empty<ChatArgsPropertyEntry>();
                    return false;
                }

                var propTypeDisplay = prop.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
                var argumentExpr = ResolveInheritedAttributeExpr(prop, argumentAttrSymbol);
                var validValuesExpr = ResolveInheritedAttributeExpr(prop, validValuesAttrSymbol);
                var rangeExpr = ResolveInheritedAttributeExpr(prop, rangeAttrSymbol);
                var valueRefExpr = ResolveInheritedAttributeExpr(prop, valueRefAttrSymbol);

                collected.Add(new ChatArgsPropertyEntry(
                    prop.Name,
                    SymbolNameFormatter.EscapeIfKeyword(prop.Name),
                    propTypeDisplay,
                    argumentExpr,
                    validValuesExpr,
                    rangeExpr,
                    valueRefExpr));
            }
        }

        result = collected.ToArray();
        return true;
    }

    private static string ResolveInheritedAttributeExpr(IPropertySymbol property, INamedTypeSymbol expectedAttributeType)
    {
        for (IPropertySymbol? current = property; current is not null; current = current.OverriddenProperty)
        {
            foreach (var attr in current.GetAttributes())
            {
                if (attr.AttributeClass is not null && IsOrInheritsFrom(attr.AttributeClass, expectedAttributeType))
                {
                    return SymbolNameFormatter.RenderAttributeCreation(attr);
                }
            }
        }

        return "null";
    }

    private static string RenderArgumentsInitializer(ChatCommandCatalogBlueprint catalog)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("#nullable enable");

        if (catalog.TargetNamespace.Length > 0)
        {
            sb.Append("namespace ").Append(catalog.TargetNamespace).AppendLine(";");
            sb.AppendLine();
        }

        sb.AppendLine("[global::System.CodeDom.Compiler.GeneratedCode(\"HNMO.SourceGenerators\", \"1.0\")]");
        sb.AppendLine("internal static class GeneratedChatCommandArguments");
        sb.AppendLine("{");
        sb.AppendLine("    [global::System.Runtime.CompilerServices.ModuleInitializer]");
        sb.AppendLine("    internal static void Register()");
        sb.AppendLine("    {");

        for (var i = 0; i < catalog.Entries.Count; i++)
        {
            var entry = catalog.Entries[i];
            sb.Append("        global::HNMO.GameLogic.PlugIns.ChatCommands.ChatCommandArguments.Register(typeof(")
                .Append(entry.GlobalTypeName)
                .Append("), ");

            if (entry.Properties.Count == 0)
            {
                sb.AppendLine("[]);");
                continue;
            }

            sb.AppendLine("[");
            for (var pIdx = 0; pIdx < entry.Properties.Count; pIdx++)
            {
                var prop = entry.Properties[pIdx];
                sb.Append("            new(")
                    .Append(SymbolDisplay.FormatLiteral(prop.RawName, quote: true))
                    .Append(", typeof(")
                    .Append(prop.GlobalPropertyType)
                    .Append("), ")
                    .Append(prop.ArgumentAttrExpression)
                    .Append(", ")
                    .Append(prop.ValidValuesAttrExpression)
                    .Append(", ")
                    .Append(prop.RangeAttrExpression)
                    .Append(", ")
                    .Append(prop.ValueRefAttrExpression)
                    .Append(", static (instance, value) => ((")
                    .Append(entry.GlobalTypeName)
                    .Append(")instance).")
                    .Append(prop.EscapedName)
                    .Append(" = (")
                    .Append(prop.GlobalPropertyType)
                    .AppendLine(")value!),");
            }

            sb.AppendLine("        ]);");
        }

        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private readonly struct ChatArgsPropertyEntry : IEquatable<ChatArgsPropertyEntry>
    {
        public ChatArgsPropertyEntry(
            string rawName,
            string escapedName,
            string globalPropertyType,
            string argumentAttrExpression,
            string validValuesAttrExpression,
            string rangeAttrExpression,
            string valueRefAttrExpression)
        {
            this.RawName = rawName;
            this.EscapedName = escapedName;
            this.GlobalPropertyType = globalPropertyType;
            this.ArgumentAttrExpression = argumentAttrExpression;
            this.ValidValuesAttrExpression = validValuesAttrExpression;
            this.RangeAttrExpression = rangeAttrExpression;
            this.ValueRefAttrExpression = valueRefAttrExpression;
        }

        public string RawName { get; }

        public string EscapedName { get; }

        public string GlobalPropertyType { get; }

        public string ArgumentAttrExpression { get; }

        public string ValidValuesAttrExpression { get; }

        public string RangeAttrExpression { get; }

        public string ValueRefAttrExpression { get; }

        public bool Equals(ChatArgsPropertyEntry other)
        {
            return string.Equals(this.RawName, other.RawName, StringComparison.Ordinal)
                && string.Equals(this.EscapedName, other.EscapedName, StringComparison.Ordinal)
                && string.Equals(this.GlobalPropertyType, other.GlobalPropertyType, StringComparison.Ordinal)
                && string.Equals(this.ArgumentAttrExpression, other.ArgumentAttrExpression, StringComparison.Ordinal)
                && string.Equals(this.ValidValuesAttrExpression, other.ValidValuesAttrExpression, StringComparison.Ordinal)
                && string.Equals(this.RangeAttrExpression, other.RangeAttrExpression, StringComparison.Ordinal)
                && string.Equals(this.ValueRefAttrExpression, other.ValueRefAttrExpression, StringComparison.Ordinal);
        }

        public override bool Equals(object? obj)
        {
            return obj is ChatArgsPropertyEntry other && this.Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(this.RawName);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.GlobalPropertyType);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.ArgumentAttrExpression);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.ValidValuesAttrExpression);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.RangeAttrExpression);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.ValueRefAttrExpression);
                return hash;
            }
        }
    }

    private readonly struct ChatArgsTypeEntry : IEquatable<ChatArgsTypeEntry>
    {
        public ChatArgsTypeEntry(string sortKey, string globalTypeName, StructuralList<ChatArgsPropertyEntry> properties)
        {
            this.SortKey = sortKey;
            this.GlobalTypeName = globalTypeName;
            this.Properties = properties;
        }

        public string SortKey { get; }

        public string GlobalTypeName { get; }

        public StructuralList<ChatArgsPropertyEntry> Properties { get; }

        public bool Equals(ChatArgsTypeEntry other)
        {
            return string.Equals(this.SortKey, other.SortKey, StringComparison.Ordinal)
                && string.Equals(this.GlobalTypeName, other.GlobalTypeName, StringComparison.Ordinal)
                && this.Properties.Equals(other.Properties);
        }

        public override bool Equals(object? obj)
        {
            return obj is ChatArgsTypeEntry other && this.Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(this.SortKey);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.GlobalTypeName);
                hash = (hash * 397) ^ this.Properties.GetHashCode();
                return hash;
            }
        }
    }

    private sealed class ChatCommandCatalogBlueprint : IEquatable<ChatCommandCatalogBlueprint>
    {
        public ChatCommandCatalogBlueprint(string targetNamespace, StructuralList<ChatArgsTypeEntry> entries)
        {
            this.TargetNamespace = targetNamespace;
            this.Entries = entries;
        }

        public string TargetNamespace { get; }

        public StructuralList<ChatArgsTypeEntry> Entries { get; }

        public bool Equals(ChatCommandCatalogBlueprint? other)
        {
            if (other is null)
            {
                return false;
            }

            if (ReferenceEquals(this, other))
            {
                return true;
            }

            return string.Equals(this.TargetNamespace, other.TargetNamespace, StringComparison.Ordinal)
                && this.Entries.Equals(other.Entries);
        }

        public override bool Equals(object? obj)
        {
            return this.Equals(obj as ChatCommandCatalogBlueprint);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return (StringComparer.Ordinal.GetHashCode(this.TargetNamespace) * 397) ^ this.Entries.GetHashCode();
            }
        }
    }
}
