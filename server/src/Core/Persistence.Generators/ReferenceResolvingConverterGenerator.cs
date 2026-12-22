// <copyright file="ReferenceResolvingConverterGenerator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Generators;

using System.Globalization;
using System.Threading;
using HNMO.Persistence.Generators.Internal;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;

/// <summary>
/// Incremental Roslyn source generator that emits reflection-free <c>ReferenceResolvingConverterBase&lt;T&gt;</c>
/// implementations and <c>ReferenceResolvingTypeInfoResolver</c> registrations for <c>IIdentifiable</c> entities.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class ReferenceResolvingConverterGenerator : IIncrementalGenerator
{
    private const string IdentifiableMetadataName = "HNMO.Persistence.IIdentifiable";
    private const string JsonIgnoreMetadataName = "System.Text.Json.Serialization.JsonIgnoreAttribute";
    private const string JsonPropertyNameMetadataName = "System.Text.Json.Serialization.JsonPropertyNameAttribute";
    private const string CollectionInterfaceMetadataName = "System.Collections.Generic.ICollection`1";
    private const string HnmoNamespacePrefix = "HNMO.";

    private enum JsonBindingStrategy : byte
    {
        ScalarOrReferenceSetter = 0,
        RawCollectionAdder = 1,
        JoinedCollectionAdder = 2,
        PlainCollectionAdder = 3,
    }

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var suiteProvider = context.CompilationProvider
            .Select(static (compilation, cancellationToken) => BuildConverterSuite(compilation, cancellationToken));

        context.RegisterSourceOutput(
            suiteProvider,
            static (productionContext, suite) =>
            {
                if (suite is null)
                {
                    return;
                }

                for (var i = 0; i < suite.Converters.Count; i++)
                {
                    var converter = suite.Converters[i];
                    var converterSource = RenderEntityConverter(converter);
                    productionContext.AddSource(converter.HintFileName, SourceText.From(converterSource, Encoding.UTF8));
                }

                var bootstrapSource = RenderAssemblyBootstrap(suite);
                productionContext.AddSource("GeneratedReferenceResolvingConverters.g.cs", SourceText.From(bootstrapSource, Encoding.UTF8));
            });
    }

    private static JsonConverterSuiteBlueprint? BuildConverterSuite(
        Compilation compilation,
        CancellationToken cancellationToken)
    {
        var identifiableSymbol = compilation.GetTypeByMetadataName(IdentifiableMetadataName);
        var jsonIgnoreSymbol = compilation.GetTypeByMetadataName(JsonIgnoreMetadataName);
        var jsonPropertyNameSymbol = compilation.GetTypeByMetadataName(JsonPropertyNameMetadataName);
        var openCollectionSymbol = compilation.GetTypeByMetadataName(CollectionInterfaceMetadataName);

        if (identifiableSymbol is null
            || jsonIgnoreSymbol is null
            || jsonPropertyNameSymbol is null
            || openCollectionSymbol is null)
        {
            return null;
        }

        var converterList = new List<EntityConverterBlueprint>();
        var typeInfoMap = new Dictionary<string, TypeInfoRegistrationEntry>(StringComparer.Ordinal);

        foreach (var candidate in PersistenceSymbolHelpers.EnumerateTypesInDefinitionOrder(compilation.Assembly.GlobalNamespace))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!IsEligibleEntityClass(compilation, candidate, identifiableSymbol))
            {
                continue;
            }

            var entityBlueprint = TryBuildEntityConverter(
                compilation,
                candidate,
                jsonIgnoreSymbol,
                jsonPropertyNameSymbol,
                openCollectionSymbol,
                out var usedValueTypes);

            if (entityBlueprint is not { } validBlueprint)
            {
                continue;
            }

            converterList.Add(validBlueprint);
            RegisterTypeAndUnderlying(compilation, candidate, typeInfoMap);
            for (var i = 0; i < usedValueTypes.Count; i++)
            {
                RegisterTypeAndUnderlying(compilation, usedValueTypes[i], typeInfoMap);
            }
        }

        if (converterList.Count == 0)
        {
            return null;
        }

        converterList.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.SortKey, right.SortKey));

        var sortedTypeInfos = new List<TypeInfoRegistrationEntry>(typeInfoMap.Values);
        sortedTypeInfos.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.CanonicalSortKey, right.CanonicalSortKey));

        var assemblyNamespace = PersistenceSymbolHelpers.IsValidNamespaceName(compilation.AssemblyName)
            ? compilation.AssemblyName!
            : string.Empty;

        return new JsonConverterSuiteBlueprint(
            assemblyNamespace,
            new StructuralList<EntityConverterBlueprint>(converterList.ToArray()),
            new StructuralList<TypeInfoRegistrationEntry>(sortedTypeInfos.ToArray()));
    }

    private static bool IsEligibleEntityClass(
        Compilation compilation,
        INamedTypeSymbol candidate,
        INamedTypeSymbol identifiableSymbol)
    {
        if (candidate.TypeKind != TypeKind.Class
            || candidate.IsAbstract
            || candidate.IsStatic
            || candidate.IsGenericType
            || PersistenceSymbolHelpers.HasEnclosingGenericType(candidate)
            || candidate.ContainingNamespace.IsGlobalNamespace)
        {
            return false;
        }

        if (!candidate.ContainingNamespace.ToDisplayString().StartsWith(HnmoNamespacePrefix, StringComparison.Ordinal))
        {
            return false;
        }

        if (!compilation.IsSymbolAccessibleWithin(candidate, compilation.Assembly))
        {
            return false;
        }

        var implementsIdentifiable = false;
        foreach (var iface in candidate.AllInterfaces)
        {
            if (SymbolEqualityComparer.Default.Equals(iface, identifiableSymbol))
            {
                implementsIdentifiable = true;
                break;
            }
        }

        if (!implementsIdentifiable)
        {
            return false;
        }

        foreach (var ctor in candidate.InstanceConstructors)
        {
            if (!ctor.IsStatic && ctor.Parameters.Length == 0 && ctor.DeclaredAccessibility == Accessibility.Public)
            {
                return true;
            }
        }

        return false;
    }

    private static EntityConverterBlueprint? TryBuildEntityConverter(
        Compilation compilation,
        INamedTypeSymbol entityType,
        INamedTypeSymbol jsonIgnoreSymbol,
        INamedTypeSymbol jsonPropertyNameSymbol,
        INamedTypeSymbol openCollectionSymbol,
        out List<ITypeSymbol> usedValueTypes)
    {
        usedValueTypes = new List<ITypeSymbol>();
        var publicProps = DiscoverNonIgnoredPublicProperties(entityType, jsonIgnoreSymbol);
        var propertyNameSet = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < publicProps.Count; i++)
        {
            propertyNameSet.Add(publicProps[i].Name);
        }

        var bindings = new List<JsonPropertyBinding>();
        var unsafeAccessors = new List<UnsafeAccessorBinding>();
        var accessorIndex = 0;

        for (var i = 0; i < publicProps.Count; i++)
        {
            var prop = publicProps[i];
            var jsonName = ResolveJsonPropertyName(prop, jsonPropertyNameSymbol);
            var elemType = TryExtractCollectionElementType(prop.Type, openCollectionSymbol);

            if (elemType is not null && prop.Name.StartsWith("Raw", StringComparison.Ordinal))
            {
                if (prop.GetMethod is null
                    || !compilation.IsSymbolAccessibleWithin(elemType, compilation.Assembly)
                    || !compilation.IsSymbolAccessibleWithin(prop.Type, compilation.Assembly))
                {
                    return null;
                }

                if (!TryBuildGetterAccess(compilation, prop, unsafeAccessors, ref accessorIndex, out var getterExpr))
                {
                    return null;
                }

                usedValueTypes.Add(elemType);
                bindings.Add(new JsonPropertyBinding(
                    bindings.Count,
                    jsonName,
                    elemType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                    isCollection: true,
                    JsonBindingStrategy.RawCollectionAdder,
                    requiresNullCheck: !PersistenceSymbolHelpers.IsNonNullableValueType(elemType),
                    getterExpr));
                continue;
            }

            if (elemType is not null && prop.Name.StartsWith("Joined", StringComparison.Ordinal))
            {
                var basePropName = prop.Name.Substring("Joined".Length);
                var baseProp = FindPropertyByName(publicProps, basePropName);
                var baseElemType = baseProp is not null
                    ? TryExtractCollectionElementType(baseProp.Type, openCollectionSymbol)
                    : null;

                var joinNavProp = elemType is INamedTypeSymbol joinEntityType && baseElemType is not null
                    ? FindJoinNavigationProperty(joinEntityType, baseElemType)
                    : null;

                if (baseProp?.GetMethod is null || baseElemType is null || joinNavProp is null)
                {
                    return null;
                }

                if (!compilation.IsSymbolAccessibleWithin(joinNavProp.Type, compilation.Assembly)
                    || !compilation.IsSymbolAccessibleWithin(baseElemType, compilation.Assembly)
                    || !compilation.IsSymbolAccessibleWithin(baseProp.Type, compilation.Assembly))
                {
                    return null;
                }

                if (!TryBuildGetterAccess(compilation, baseProp, unsafeAccessors, ref accessorIndex, out var baseGetterExpr))
                {
                    return null;
                }

                usedValueTypes.Add(joinNavProp.Type);
                bindings.Add(new JsonPropertyBinding(
                    bindings.Count,
                    basePropName,
                    joinNavProp.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                    isCollection: true,
                    JsonBindingStrategy.JoinedCollectionAdder,
                    requiresNullCheck: !PersistenceSymbolHelpers.IsNonNullableValueType(joinNavProp.Type),
                    baseGetterExpr));
                continue;
            }

            if (prop.SetMethod is not null && !propertyNameSet.Contains("Joined" + prop.Name))
            {
                if (!compilation.IsSymbolAccessibleWithin(prop.Type, compilation.Assembly))
                {
                    return null;
                }

                if (!TryBuildSetterAccess(compilation, prop, unsafeAccessors, ref accessorIndex, out var setterTemplate))
                {
                    return null;
                }

                usedValueTypes.Add(prop.Type);
                bindings.Add(new JsonPropertyBinding(
                    bindings.Count,
                    jsonName,
                    prop.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                    isCollection: false,
                    JsonBindingStrategy.ScalarOrReferenceSetter,
                    requiresNullCheck: !PersistenceSymbolHelpers.IsNonNullableValueType(prop.Type),
                    setterTemplate));
                continue;
            }

            if (elemType is not null
                && !propertyNameSet.Contains("Raw" + prop.Name)
                && !propertyNameSet.Contains("Joined" + prop.Name))
            {
                if (prop.GetMethod is null)
                {
                    continue;
                }

                if (!compilation.IsSymbolAccessibleWithin(elemType, compilation.Assembly)
                    || !compilation.IsSymbolAccessibleWithin(prop.Type, compilation.Assembly))
                {
                    return null;
                }

                if (!TryBuildGetterAccess(compilation, prop, unsafeAccessors, ref accessorIndex, out var plainGetterExpr))
                {
                    return null;
                }

                usedValueTypes.Add(elemType);
                bindings.Add(new JsonPropertyBinding(
                    bindings.Count,
                    jsonName,
                    elemType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                    isCollection: true,
                    JsonBindingStrategy.PlainCollectionAdder,
                    requiresNullCheck: !PersistenceSymbolHelpers.IsNonNullableValueType(elemType),
                    plainGetterExpr));
            }
        }

        var withoutGlobal = PersistenceSymbolHelpers.FormatWithoutGlobal(entityType);
        var hintFileName = withoutGlobal + ".ReferenceResolvingConverter.g.cs";
        var containingNamespace = entityType.ContainingNamespace.ToDisplayString();
        var converterClassName = PersistenceSymbolHelpers.BuildConverterClassName(entityType);
        var converterGlobalName = $"global::{containingNamespace}.{converterClassName}";
        var entityGlobalName = entityType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        return new EntityConverterBlueprint(
            withoutGlobal,
            hintFileName,
            containingNamespace,
            converterClassName,
            converterGlobalName,
            entityGlobalName,
            new StructuralList<JsonPropertyBinding>(bindings.ToArray()),
            new StructuralList<UnsafeAccessorBinding>(unsafeAccessors.ToArray()));
    }

    private static List<IPropertySymbol> DiscoverNonIgnoredPublicProperties(
        INamedTypeSymbol entityType,
        INamedTypeSymbol jsonIgnoreSymbol)
    {
        var seenNames = new HashSet<string>(StringComparer.Ordinal);
        var discovered = new List<IPropertySymbol>();

        for (INamedTypeSymbol? current = entityType;
             current is not null && current.SpecialType != SpecialType.System_Object;
             current = current.BaseType)
        {
            foreach (var member in current.GetMembers())
            {
                if (member is not IPropertySymbol prop || prop.IsIndexer || prop.IsStatic)
                {
                    continue;
                }

                var isPublic = prop.GetMethod?.DeclaredAccessibility == Accessibility.Public
                    || prop.SetMethod?.DeclaredAccessibility == Accessibility.Public;
                if (!isPublic || !seenNames.Add(prop.Name))
                {
                    continue;
                }

                if (HasUnconditionalJsonIgnore(prop, jsonIgnoreSymbol))
                {
                    continue;
                }

                discovered.Add(prop);
            }
        }

        return discovered;
    }

    private static bool HasUnconditionalJsonIgnore(IPropertySymbol property, INamedTypeSymbol jsonIgnoreSymbol)
    {
        for (IPropertySymbol? current = property; current is not null; current = current.OverriddenProperty)
        {
            foreach (var attr in current.GetAttributes())
            {
                if (!SymbolEqualityComparer.Default.Equals(attr.AttributeClass, jsonIgnoreSymbol))
                {
                    continue;
                }

                if (attr.NamedArguments.Length == 0)
                {
                    return true;
                }

                foreach (var named in attr.NamedArguments)
                {
                    // JsonIgnoreCondition.Always == 1; JsonIgnoreCondition.Never == 0
                    if (named.Key == "Condition" && named.Value.Value is int conditionValue)
                    {
                        if (conditionValue == 1)
                        {
                            return true;
                        }

                        return false;
                    }
                }

                return true;
            }
        }

        return false;
    }

    private static string ResolveJsonPropertyName(IPropertySymbol property, INamedTypeSymbol jsonPropertyNameSymbol)
    {
        for (IPropertySymbol? current = property; current is not null; current = current.OverriddenProperty)
        {
            foreach (var attr in current.GetAttributes())
            {
                if (SymbolEqualityComparer.Default.Equals(attr.AttributeClass, jsonPropertyNameSymbol)
                    && attr.ConstructorArguments.Length >= 1
                    && attr.ConstructorArguments[0].Value is string customName)
                {
                    return customName;
                }
            }
        }

        return property.Name;
    }

    private static ITypeSymbol? TryExtractCollectionElementType(ITypeSymbol propertyType, INamedTypeSymbol openCollectionSymbol)
    {
        if (propertyType is not INamedTypeSymbol { IsGenericType: true } genericType)
        {
            return null;
        }

        if (SymbolEqualityComparer.Default.Equals(genericType.OriginalDefinition, openCollectionSymbol))
        {
            return genericType.TypeArguments[0];
        }

        foreach (var iface in genericType.AllInterfaces)
        {
            if (SymbolEqualityComparer.Default.Equals(iface.OriginalDefinition, openCollectionSymbol))
            {
                return iface.TypeArguments[0];
            }
        }

        return null;
    }

    private static IPropertySymbol? FindPropertyByName(List<IPropertySymbol> properties, string expectedName)
    {
        for (var i = 0; i < properties.Count; i++)
        {
            if (string.Equals(properties[i].Name, expectedName, StringComparison.Ordinal))
            {
                return properties[i];
            }
        }

        return null;
    }

    private static IPropertySymbol? FindJoinNavigationProperty(INamedTypeSymbol joinEntityType, ITypeSymbol baseElementType)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (INamedTypeSymbol? current = joinEntityType;
             current is not null && current.SpecialType != SpecialType.System_Object;
             current = current.BaseType)
        {
            foreach (var member in current.GetMembers())
            {
                if (member is not IPropertySymbol prop
                    || prop.IsIndexer
                    || prop.IsStatic
                    || prop.GetMethod?.DeclaredAccessibility != Accessibility.Public
                    || !seen.Add(prop.Name))
                {
                    continue;
                }

                if (prop.Type.BaseType is not null
                    && SymbolEqualityComparer.Default.Equals(prop.Type.BaseType, baseElementType))
                {
                    return prop;
                }
            }
        }

        return null;
    }

    private static bool TryBuildGetterAccess(
        Compilation compilation,
        IPropertySymbol property,
        List<UnsafeAccessorBinding> unsafeAccessors,
        ref int accessorCounter,
        out string getterExpression)
    {
        var getMethod = property.GetMethod!;
        if (compilation.IsSymbolAccessibleWithin(getMethod, compilation.Assembly))
        {
            getterExpression = "target." + PersistenceSymbolHelpers.EscapeIfKeyword(property.Name);
            return true;
        }

        var declaringType = getMethod.ContainingType;
        if (declaringType is null
            || declaringType.IsGenericType
            || PersistenceSymbolHelpers.HasEnclosingGenericType(declaringType)
            || !compilation.IsSymbolAccessibleWithin(declaringType, compilation.Assembly))
        {
            getterExpression = string.Empty;
            return false;
        }

        var helperName = $"GetAccessor_{accessorCounter.ToString(CultureInfo.InvariantCulture)}_{property.Name}";
        accessorCounter++;

        unsafeAccessors.Add(new UnsafeAccessorBinding(
            getMethod.Name,
            helperName,
            declaringType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            property.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            isSetter: false));

        getterExpression = $"{helperName}(target)";
        return true;
    }

    private static bool TryBuildSetterAccess(
        Compilation compilation,
        IPropertySymbol property,
        List<UnsafeAccessorBinding> unsafeAccessors,
        ref int accessorCounter,
        out string assignmentStatement)
    {
        var setMethod = property.SetMethod!;
        if (!setMethod.IsInitOnly && compilation.IsSymbolAccessibleWithin(setMethod, compilation.Assembly))
        {
            assignmentStatement = $"target.{PersistenceSymbolHelpers.EscapeIfKeyword(property.Name)} = value;";
            return true;
        }

        var declaringType = setMethod.ContainingType;
        if (declaringType is null
            || declaringType.IsGenericType
            || PersistenceSymbolHelpers.HasEnclosingGenericType(declaringType)
            || !compilation.IsSymbolAccessibleWithin(declaringType, compilation.Assembly))
        {
            assignmentStatement = string.Empty;
            return false;
        }

        var helperName = $"SetAccessor_{accessorCounter.ToString(CultureInfo.InvariantCulture)}_{property.Name}";
        accessorCounter++;

        unsafeAccessors.Add(new UnsafeAccessorBinding(
            setMethod.Name,
            helperName,
            declaringType.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            property.Type.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
            isSetter: true));

        assignmentStatement = $"{helperName}(target, value);";
        return true;
    }

    private static void RegisterTypeAndUnderlying(
        Compilation compilation,
        ITypeSymbol typeSymbol,
        Dictionary<string, TypeInfoRegistrationEntry> registry)
    {
        var stripped = typeSymbol.WithNullableAnnotation(NullableAnnotation.None);
        if (!compilation.IsSymbolAccessibleWithin(stripped, compilation.Assembly))
        {
            return;
        }

        var sortKey = stripped.ToDisplayString(PersistenceSymbolHelpers.CanonicalFullTypeFormat);
        if (!registry.ContainsKey(sortKey))
        {
            var globalDisplay = stripped.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            var converterExpr = PersistenceSymbolHelpers.RenderBuiltInConverterFactoryExpression(stripped);
            registry.Add(sortKey, new TypeInfoRegistrationEntry(sortKey, globalDisplay, converterExpr));
        }

        if (stripped is INamedTypeSymbol { OriginalDefinition.SpecialType: SpecialType.System_Nullable_T } nullableType)
        {
            RegisterTypeAndUnderlying(compilation, nullableType.TypeArguments[0], registry);
        }
    }

    private static string RenderEntityConverter(EntityConverterBlueprint converter)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("#nullable disable");
        sb.Append("namespace ").Append(converter.ContainingNamespace).AppendLine(";");
        sb.AppendLine();
        sb.AppendLine("[global::System.CodeDom.Compiler.GeneratedCode(\"HNMO.Persistence.Generators\", \"1.0\")]");
        sb.Append("internal sealed class ")
            .Append(converter.ConverterClassName)
            .Append(" : global::HNMO.Persistence.Json.ReferenceResolvingConverterBase<")
            .Append(converter.EntityGlobalName)
            .AppendLine(">");
        sb.AppendLine("{");

        if (converter.Properties.Count == 0)
        {
            sb.AppendLine("    private static readonly global::HNMO.Persistence.Json.ReferenceResolvingProperty[] PropertyDescriptions = [];");
        }
        else
        {
            sb.AppendLine("    private static readonly global::HNMO.Persistence.Json.ReferenceResolvingProperty[] PropertyDescriptions =");
            sb.AppendLine("    [");
            for (var i = 0; i < converter.Properties.Count; i++)
            {
                var prop = converter.Properties[i];
                sb.Append("        new(")
                    .Append(SymbolDisplay.FormatLiteral(prop.JsonName, quote: true))
                    .Append(", typeof(")
                    .Append(prop.ValueTypeGlobalName)
                    .Append("), ")
                    .Append(prop.IsCollection ? "true" : "false")
                    .AppendLine("),");
            }

            sb.AppendLine("    ];");
        }

        sb.AppendLine();
        sb.Append("    public ")
            .Append(converter.ConverterClassName)
            .AppendLine("(global::System.Type[] ignoredTypes)");
        sb.AppendLine("        : base(PropertyDescriptions, ignoredTypes)");
        sb.AppendLine("    {");
        sb.AppendLine("    }");
        sb.AppendLine();

        sb.Append("    protected override void ReadPropertyValue(int index, ref global::System.Text.Json.Utf8JsonReader reader, ")
            .Append(converter.EntityGlobalName)
            .AppendLine(" target, global::System.Text.Json.JsonSerializerOptions options)");
        sb.AppendLine("    {");
        sb.AppendLine("        switch (index)");
        sb.AppendLine("        {");

        for (var i = 0; i < converter.Properties.Count; i++)
        {
            var prop = converter.Properties[i];
            if (prop.IsCollection)
            {
                continue;
            }

            sb.Append("            case ").Append(prop.PropertyIndex.ToString(CultureInfo.InvariantCulture)).AppendLine(":");
            sb.AppendLine("            {");
            sb.Append("                var value = this.ReadValue<")
                .Append(prop.ValueTypeGlobalName)
                .AppendLine(">(ref reader, options);");

            if (prop.RequiresNullCheck)
            {
                sb.AppendLine("                if (value is not null)");
                sb.AppendLine("                {");
                sb.Append("                    ").AppendLine(prop.AccessExpression);
                sb.AppendLine("                }");
            }
            else
            {
                sb.Append("                ").AppendLine(prop.AccessExpression);
            }

            sb.AppendLine("                return;");
            sb.AppendLine("            }");
        }

        sb.AppendLine("            default:");
        sb.AppendLine("                throw new global::System.ArgumentOutOfRangeException(nameof(index), index, null);");
        sb.AppendLine("        }");
        sb.AppendLine("    }");
        sb.AppendLine();

        sb.Append("    protected override void ReadCollectionItem(int index, ref global::System.Text.Json.Utf8JsonReader reader, ")
            .Append(converter.EntityGlobalName)
            .AppendLine(" target, global::System.Text.Json.JsonSerializerOptions options)");
        sb.AppendLine("    {");
        sb.AppendLine("        switch (index)");
        sb.AppendLine("        {");

        for (var i = 0; i < converter.Properties.Count; i++)
        {
            var prop = converter.Properties[i];
            if (!prop.IsCollection)
            {
                continue;
            }

            sb.Append("            case ").Append(prop.PropertyIndex.ToString(CultureInfo.InvariantCulture)).AppendLine(":");
            sb.AppendLine("            {");
            sb.Append("                var value = this.ReadValue<")
                .Append(prop.ValueTypeGlobalName)
                .AppendLine(">(ref reader, options);");

            var deduplicate = prop.Strategy == JsonBindingStrategy.RawCollectionAdder
                || prop.Strategy == JsonBindingStrategy.JoinedCollectionAdder;

            if (prop.RequiresNullCheck)
            {
                sb.AppendLine("                if (value is not null)");
                sb.AppendLine("                {");
                EmitCollectionAddLines(sb, "                    ", prop.AccessExpression, deduplicate);
                sb.AppendLine("                }");
            }
            else
            {
                EmitCollectionAddLines(sb, "                ", prop.AccessExpression, deduplicate);
            }

            sb.AppendLine("                return;");
            sb.AppendLine("            }");
        }

        sb.AppendLine("            default:");
        sb.AppendLine("                throw new global::System.ArgumentOutOfRangeException(nameof(index), index, null);");
        sb.AppendLine("        }");
        sb.AppendLine("    }");

        for (var i = 0; i < converter.UnsafeAccessors.Count; i++)
        {
            var accessor = converter.UnsafeAccessors[i];
            sb.AppendLine();
            sb.Append("    [global::System.Runtime.CompilerServices.UnsafeAccessor(global::System.Runtime.CompilerServices.UnsafeAccessorKind.Method, Name = ")
                .Append(SymbolDisplay.FormatLiteral(accessor.TargetMethodName, quote: true))
                .AppendLine(")]");

            if (accessor.IsSetter)
            {
                sb.Append("    private static extern void ")
                    .Append(accessor.HelperMethodName)
                    .Append('(')
                    .Append(accessor.DeclaringTypeGlobalName)
                    .Append(" instance, ")
                    .Append(accessor.PropertyTypeGlobalName)
                    .AppendLine(" value);");
            }
            else
            {
                sb.Append("    private static extern ")
                    .Append(accessor.PropertyTypeGlobalName)
                    .Append(' ')
                    .Append(accessor.HelperMethodName)
                    .Append('(')
                    .Append(accessor.DeclaringTypeGlobalName)
                    .AppendLine(" instance);");
            }
        }

        sb.AppendLine("}");
        return sb.ToString();
    }

    private static void EmitCollectionAddLines(
        StringBuilder sb,
        string indent,
        string collectionAccessExpr,
        bool deduplicateWithContains)
    {
        sb.Append(indent).Append("var collection = ").Append(collectionAccessExpr).AppendLine(";");
        if (deduplicateWithContains)
        {
            sb.Append(indent).AppendLine("if (!collection.Contains(value))");
            sb.Append(indent).AppendLine("{");
            sb.Append(indent).AppendLine("    collection.Add(value);");
            sb.Append(indent).AppendLine("}");
        }
        else
        {
            sb.Append(indent).AppendLine("collection.Add(value);");
        }
    }

    private static string RenderAssemblyBootstrap(JsonConverterSuiteBlueprint suite)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("#nullable disable");

        if (suite.AssemblyNamespace.Length > 0)
        {
            sb.Append("namespace ").Append(suite.AssemblyNamespace).AppendLine(";");
            sb.AppendLine();
        }

        sb.AppendLine("[global::System.CodeDom.Compiler.GeneratedCode(\"HNMO.Persistence.Generators\", \"1.0\")]");
        sb.AppendLine("internal static class GeneratedReferenceResolvingConverters");
        sb.AppendLine("{");
        sb.AppendLine("    [global::System.Runtime.CompilerServices.ModuleInitializer]");
        sb.AppendLine("    internal static void Register()");
        sb.AppendLine("    {");

        for (var i = 0; i < suite.TypeInfos.Count; i++)
        {
            var typeInfo = suite.TypeInfos[i];
            sb.Append("        global::HNMO.Persistence.Json.ReferenceResolvingTypeInfoResolver.Register<")
                .Append(typeInfo.GlobalTypeName)
                .Append(">(")
                .Append(typeInfo.ConverterFactoryExpression)
                .AppendLine(");");
        }

        for (var i = 0; i < suite.Converters.Count; i++)
        {
            var converter = suite.Converters[i];
            sb.Append("        global::HNMO.Persistence.Json.ReferenceResolvingConverterRegistry.Register<")
                .Append(converter.EntityGlobalName)
                .Append(">(static ignoredTypes => new ")
                .Append(converter.ConverterGlobalName)
                .AppendLine("(ignoredTypes));");
        }

        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private readonly struct JsonPropertyBinding : IEquatable<JsonPropertyBinding>
    {
        public JsonPropertyBinding(
            int propertyIndex,
            string jsonName,
            string valueTypeGlobalName,
            bool isCollection,
            JsonBindingStrategy strategy,
            bool requiresNullCheck,
            string accessExpression)
        {
            this.PropertyIndex = propertyIndex;
            this.JsonName = jsonName;
            this.ValueTypeGlobalName = valueTypeGlobalName;
            this.IsCollection = isCollection;
            this.Strategy = strategy;
            this.RequiresNullCheck = requiresNullCheck;
            this.AccessExpression = accessExpression;
        }

        public int PropertyIndex { get; }

        public string JsonName { get; }

        public string ValueTypeGlobalName { get; }

        public bool IsCollection { get; }

        public JsonBindingStrategy Strategy { get; }

        public bool RequiresNullCheck { get; }

        public string AccessExpression { get; }

        public bool Equals(JsonPropertyBinding other)
        {
            return this.PropertyIndex == other.PropertyIndex
                && this.IsCollection == other.IsCollection
                && this.Strategy == other.Strategy
                && this.RequiresNullCheck == other.RequiresNullCheck
                && string.Equals(this.JsonName, other.JsonName, StringComparison.Ordinal)
                && string.Equals(this.ValueTypeGlobalName, other.ValueTypeGlobalName, StringComparison.Ordinal)
                && string.Equals(this.AccessExpression, other.AccessExpression, StringComparison.Ordinal);
        }

        public override bool Equals(object? obj)
        {
            return obj is JsonPropertyBinding other && this.Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = this.PropertyIndex;
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.JsonName);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.ValueTypeGlobalName);
                hash = (hash * 397) ^ (int)this.Strategy;
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.AccessExpression);
                return hash;
            }
        }
    }

    private readonly struct UnsafeAccessorBinding : IEquatable<UnsafeAccessorBinding>
    {
        public UnsafeAccessorBinding(
            string targetMethodName,
            string helperMethodName,
            string declaringTypeGlobalName,
            string propertyTypeGlobalName,
            bool isSetter)
        {
            this.TargetMethodName = targetMethodName;
            this.HelperMethodName = helperMethodName;
            this.DeclaringTypeGlobalName = declaringTypeGlobalName;
            this.PropertyTypeGlobalName = propertyTypeGlobalName;
            this.IsSetter = isSetter;
        }

        public string TargetMethodName { get; }

        public string HelperMethodName { get; }

        public string DeclaringTypeGlobalName { get; }

        public string PropertyTypeGlobalName { get; }

        public bool IsSetter { get; }

        public bool Equals(UnsafeAccessorBinding other)
        {
            return this.IsSetter == other.IsSetter
                && string.Equals(this.TargetMethodName, other.TargetMethodName, StringComparison.Ordinal)
                && string.Equals(this.HelperMethodName, other.HelperMethodName, StringComparison.Ordinal)
                && string.Equals(this.DeclaringTypeGlobalName, other.DeclaringTypeGlobalName, StringComparison.Ordinal)
                && string.Equals(this.PropertyTypeGlobalName, other.PropertyTypeGlobalName, StringComparison.Ordinal);
        }

        public override bool Equals(object? obj)
        {
            return obj is UnsafeAccessorBinding other && this.Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(this.TargetMethodName);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.HelperMethodName);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.DeclaringTypeGlobalName);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.PropertyTypeGlobalName);
                return hash;
            }
        }
    }

    private readonly struct EntityConverterBlueprint : IEquatable<EntityConverterBlueprint>
    {
        public EntityConverterBlueprint(
            string sortKey,
            string hintFileName,
            string containingNamespace,
            string converterClassName,
            string converterGlobalName,
            string entityGlobalName,
            StructuralList<JsonPropertyBinding> properties,
            StructuralList<UnsafeAccessorBinding> unsafeAccessors)
        {
            this.SortKey = sortKey;
            this.HintFileName = hintFileName;
            this.ContainingNamespace = containingNamespace;
            this.ConverterClassName = converterClassName;
            this.ConverterGlobalName = converterGlobalName;
            this.EntityGlobalName = entityGlobalName;
            this.Properties = properties;
            this.UnsafeAccessors = unsafeAccessors;
        }

        public string SortKey { get; }

        public string HintFileName { get; }

        public string ContainingNamespace { get; }

        public string ConverterClassName { get; }

        public string ConverterGlobalName { get; }

        public string EntityGlobalName { get; }

        public StructuralList<JsonPropertyBinding> Properties { get; }

        public StructuralList<UnsafeAccessorBinding> UnsafeAccessors { get; }

        public bool Equals(EntityConverterBlueprint other)
        {
            return string.Equals(this.SortKey, other.SortKey, StringComparison.Ordinal)
                && string.Equals(this.HintFileName, other.HintFileName, StringComparison.Ordinal)
                && string.Equals(this.ContainingNamespace, other.ContainingNamespace, StringComparison.Ordinal)
                && string.Equals(this.ConverterClassName, other.ConverterClassName, StringComparison.Ordinal)
                && string.Equals(this.ConverterGlobalName, other.ConverterGlobalName, StringComparison.Ordinal)
                && string.Equals(this.EntityGlobalName, other.EntityGlobalName, StringComparison.Ordinal)
                && this.Properties.Equals(other.Properties)
                && this.UnsafeAccessors.Equals(other.UnsafeAccessors);
        }

        public override bool Equals(object? obj)
        {
            return obj is EntityConverterBlueprint other && this.Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(this.SortKey);
                hash = (hash * 397) ^ this.Properties.GetHashCode();
                hash = (hash * 397) ^ this.UnsafeAccessors.GetHashCode();
                return hash;
            }
        }
    }

    private readonly struct TypeInfoRegistrationEntry : IEquatable<TypeInfoRegistrationEntry>
    {
        public TypeInfoRegistrationEntry(
            string canonicalSortKey,
            string globalTypeName,
            string converterFactoryExpression)
        {
            this.CanonicalSortKey = canonicalSortKey;
            this.GlobalTypeName = globalTypeName;
            this.ConverterFactoryExpression = converterFactoryExpression;
        }

        public string CanonicalSortKey { get; }

        public string GlobalTypeName { get; }

        public string ConverterFactoryExpression { get; }

        public bool Equals(TypeInfoRegistrationEntry other)
        {
            return string.Equals(this.CanonicalSortKey, other.CanonicalSortKey, StringComparison.Ordinal)
                && string.Equals(this.GlobalTypeName, other.GlobalTypeName, StringComparison.Ordinal)
                && string.Equals(this.ConverterFactoryExpression, other.ConverterFactoryExpression, StringComparison.Ordinal);
        }

        public override bool Equals(object? obj)
        {
            return obj is TypeInfoRegistrationEntry other && this.Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(this.CanonicalSortKey);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.ConverterFactoryExpression);
                return hash;
            }
        }
    }

    private sealed class JsonConverterSuiteBlueprint : IEquatable<JsonConverterSuiteBlueprint>
    {
        public JsonConverterSuiteBlueprint(
            string assemblyNamespace,
            StructuralList<EntityConverterBlueprint> converters,
            StructuralList<TypeInfoRegistrationEntry> typeInfos)
        {
            this.AssemblyNamespace = assemblyNamespace;
            this.Converters = converters;
            this.TypeInfos = typeInfos;
        }

        public string AssemblyNamespace { get; }

        public StructuralList<EntityConverterBlueprint> Converters { get; }

        public StructuralList<TypeInfoRegistrationEntry> TypeInfos { get; }

        public bool Equals(JsonConverterSuiteBlueprint? other)
        {
            if (other is null)
            {
                return false;
            }

            if (ReferenceEquals(this, other))
            {
                return true;
            }

            return string.Equals(this.AssemblyNamespace, other.AssemblyNamespace, StringComparison.Ordinal)
                && this.Converters.Equals(other.Converters)
                && this.TypeInfos.Equals(other.TypeInfos);
        }

        public override bool Equals(object? obj)
        {
            return this.Equals(obj as JsonConverterSuiteBlueprint);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(this.AssemblyNamespace);
                hash = (hash * 397) ^ this.Converters.GetHashCode();
                hash = (hash * 397) ^ this.TypeInfos.GetHashCode();
                return hash;
            }
        }
    }
}
