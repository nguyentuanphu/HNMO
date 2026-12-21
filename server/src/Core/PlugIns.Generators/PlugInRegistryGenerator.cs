// <copyright file="PlugInRegistryGenerator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.PlugIns.Generators;

using System.Threading;
using HNMO.PlugIns.Generators.Internal;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;

/// <summary>
/// Incremental Roslyn source generator that emits an assembly-wide <c>IPlugInRegistry</c>
/// preserving <c>Assembly.DefinedTypes</c> registration order.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class PlugInRegistryGenerator : IIncrementalGenerator
{
    private const string PlugInAttrMetadataName = "HNMO.PlugIns.PlugInAttribute";
    private const string PlugInPointAttrMetadataName = "HNMO.PlugIns.PlugInPointAttribute";
    private const string CustomContainerAttrMetadataName = "HNMO.PlugIns.CustomPlugInContainerAttribute";
    private const string PlugInRegistryAttrMetadataName = "HNMO.PlugIns.PlugInRegistryAttribute";

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var catalogProvider = context.CompilationProvider
            .Select(static (compilation, cancellationToken) => BuildPlugInCatalog(compilation, cancellationToken));

        context.RegisterSourceOutput(
            catalogProvider,
            static (productionContext, catalog) =>
            {
                if (catalog is not null)
                {
                    var code = RenderPlugInRegistry(catalog);
                    productionContext.AddSource("GeneratedPlugInRegistry.g.cs", SourceText.From(code, Encoding.UTF8));
                }
            });
    }

    private static PlugInCatalogBlueprint? BuildPlugInCatalog(
        Compilation compilation,
        CancellationToken cancellationToken)
    {
        var plugInAttr = compilation.GetTypeByMetadataName(PlugInAttrMetadataName);
        var plugInPointAttr = compilation.GetTypeByMetadataName(PlugInPointAttrMetadataName);
        var customContainerAttr = compilation.GetTypeByMetadataName(CustomContainerAttrMetadataName);
        var registryAttr = compilation.GetTypeByMetadataName(PlugInRegistryAttrMetadataName);

        if (plugInAttr is null
            || plugInPointAttr is null
            || customContainerAttr is null
            || registryAttr is null)
        {
            return null;
        }

        var registrations = new List<PlugInTypeEntry>();

        foreach (var candidate in PlugInSymbolHelpers.EnumerateTypesInDefinitionOrder(compilation.Assembly.GlobalNamespace))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (candidate.TypeKind != TypeKind.Class || candidate.IsStatic)
            {
                continue;
            }

            if (!HasInheritedAttribute(candidate, plugInAttr))
            {
                continue;
            }

            // All-or-nothing fallback: if any [PlugIn] class is generic or inaccessible, abort whole assembly.
            if (candidate.IsGenericType
                || PlugInSymbolHelpers.HasEnclosingGenericType(candidate)
                || !compilation.IsSymbolAccessibleWithin(candidate, compilation.Assembly))
            {
                return null;
            }

            var targetInterfaces = new List<EquatableText>();
            foreach (var iface in candidate.AllInterfaces)
            {
                if (!HasDirectAttribute(iface, plugInPointAttr) && !HasDirectAttribute(iface, customContainerAttr))
                {
                    continue;
                }

                if (iface.IsGenericType
                    || PlugInSymbolHelpers.HasEnclosingGenericType(iface)
                    || !compilation.IsSymbolAccessibleWithin(iface, compilation.Assembly))
                {
                    return null;
                }

                targetInterfaces.Add(new EquatableText(iface.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat)));
            }

            var plugInGlobalName = candidate.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            registrations.Add(new PlugInTypeEntry(
                plugInGlobalName,
                new StructuralList<EquatableText>(targetInterfaces.ToArray())));
        }

        if (registrations.Count == 0)
        {
            return null;
        }

        var targetNamespace = PlugInSymbolHelpers.IsValidNamespaceName(compilation.AssemblyName)
            ? compilation.AssemblyName!
            : string.Empty;

        return new PlugInCatalogBlueprint(
            targetNamespace,
            new StructuralList<PlugInTypeEntry>(registrations.ToArray()));
    }

    private static bool HasInheritedAttribute(INamedTypeSymbol classSymbol, INamedTypeSymbol attributeSymbol)
    {
        for (INamedTypeSymbol? current = classSymbol; current is not null; current = current.BaseType)
        {
            if (HasDirectAttribute(current, attributeSymbol))
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasDirectAttribute(ISymbol symbol, INamedTypeSymbol attributeSymbol)
    {
        foreach (var attr in symbol.GetAttributes())
        {
            if (SymbolEqualityComparer.Default.Equals(attr.AttributeClass, attributeSymbol))
            {
                return true;
            }
        }

        return false;
    }

    private static string RenderPlugInRegistry(PlugInCatalogBlueprint catalog)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("#nullable enable");

        var registryGlobalType = catalog.TargetNamespace.Length > 0
            ? $"global::{catalog.TargetNamespace}.GeneratedPlugInRegistry"
            : "global::GeneratedPlugInRegistry";

        sb.Append("[assembly: global::HNMO.PlugIns.PlugInRegistry(typeof(")
            .Append(registryGlobalType)
            .AppendLine("))]");
        sb.AppendLine();

        if (catalog.TargetNamespace.Length > 0)
        {
            sb.Append("namespace ").Append(catalog.TargetNamespace).AppendLine(";");
            sb.AppendLine();
        }

        sb.AppendLine("[global::System.CodeDom.Compiler.GeneratedCode(\"HNMO.PlugIns.Generators\", \"1.0\")]");
        sb.AppendLine("internal sealed class GeneratedPlugInRegistry : global::HNMO.PlugIns.IPlugInRegistry");
        sb.AppendLine("{");
        sb.AppendLine("    private static readonly global::HNMO.PlugIns.PlugInRegistration[] Registrations =");
        sb.AppendLine("    [");

        for (var i = 0; i < catalog.Registrations.Count; i++)
        {
            var item = catalog.Registrations[i];
            if (item.PlugInInterfaces.Count == 0)
            {
                sb.Append("        new(typeof(")
                    .Append(item.PlugInGlobalType)
                    .AppendLine("), static _ => { }),");
                continue;
            }

            sb.Append("        new(typeof(")
                .Append(item.PlugInGlobalType)
                .AppendLine("), static manager =>");
            sb.AppendLine("        {");
            for (var ifaceIdx = 0; ifaceIdx < item.PlugInInterfaces.Count; ifaceIdx++)
            {
                sb.Append("            manager.RegisterPlugIn<")
                    .Append(item.PlugInInterfaces[ifaceIdx].Value)
                    .Append(", ")
                    .Append(item.PlugInGlobalType)
                    .AppendLine(">();");
            }

            sb.AppendLine("        }),");
        }

        sb.AppendLine("    ];");
        sb.AppendLine();
        sb.AppendLine("    public global::System.Collections.Generic.IReadOnlyList<global::HNMO.PlugIns.PlugInRegistration> PlugIns => Registrations;");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private readonly struct EquatableText : IEquatable<EquatableText>
    {
        public EquatableText(string value)
        {
            this.Value = value;
        }

        public string Value { get; }

        public bool Equals(EquatableText other)
        {
            return string.Equals(this.Value, other.Value, StringComparison.Ordinal);
        }

        public override bool Equals(object? obj)
        {
            return obj is EquatableText other && this.Equals(other);
        }

        public override int GetHashCode()
        {
            return StringComparer.Ordinal.GetHashCode(this.Value);
        }
    }

    private readonly struct PlugInTypeEntry : IEquatable<PlugInTypeEntry>
    {
        public PlugInTypeEntry(string plugInGlobalType, StructuralList<EquatableText> plugInInterfaces)
        {
            this.PlugInGlobalType = plugInGlobalType;
            this.PlugInInterfaces = plugInInterfaces;
        }

        public string PlugInGlobalType { get; }

        public StructuralList<EquatableText> PlugInInterfaces { get; }

        public bool Equals(PlugInTypeEntry other)
        {
            return string.Equals(this.PlugInGlobalType, other.PlugInGlobalType, StringComparison.Ordinal)
                && this.PlugInInterfaces.Equals(other.PlugInInterfaces);
        }

        public override bool Equals(object? obj)
        {
            return obj is PlugInTypeEntry other && this.Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return (StringComparer.Ordinal.GetHashCode(this.PlugInGlobalType) * 397) ^ this.PlugInInterfaces.GetHashCode();
            }
        }
    }

    private sealed class PlugInCatalogBlueprint : IEquatable<PlugInCatalogBlueprint>
    {
        public PlugInCatalogBlueprint(string targetNamespace, StructuralList<PlugInTypeEntry> registrations)
        {
            this.TargetNamespace = targetNamespace;
            this.Registrations = registrations;
        }

        public string TargetNamespace { get; }

        public StructuralList<PlugInTypeEntry> Registrations { get; }

        public bool Equals(PlugInCatalogBlueprint? other)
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
                && this.Registrations.Equals(other.Registrations);
        }

        public override bool Equals(object? obj)
        {
            return this.Equals(obj as PlugInCatalogBlueprint);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                return (StringComparer.Ordinal.GetHashCode(this.TargetNamespace) * 397) ^ this.Registrations.GetHashCode();
            }
        }
    }
}
