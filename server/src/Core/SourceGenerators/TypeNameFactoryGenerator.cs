// <copyright file="TypeNameFactoryGenerator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.SourceGenerators;

using System.Threading;
using HNMO.SourceGenerators.Internal;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

/// <summary>
/// Incremental Roslyn source generator that emits closed compile-time switch factories for
/// static partial methods annotated with <c>[TypeNameFactory]</c>.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class TypeNameFactoryGenerator : IIncrementalGenerator
{
    private const string FactoryAttributeMetadataName = "HNMO.Annotations.TypeNameFactoryAttribute";

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var methodSpecs = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                FactoryAttributeMetadataName,
                predicate: static (node, _) => node is MethodDeclarationSyntax,
                transform: static (attrContext, cancellationToken) => BuildFactoryBlueprint(attrContext, cancellationToken))
            .Where(static blueprint => blueprint is not null);

        context.RegisterSourceOutput(
            methodSpecs,
            static (productionContext, blueprint) =>
            {
                if (blueprint is not null)
                {
                    var code = RenderFactorySource(blueprint);
                    productionContext.AddSource(blueprint.HintFileName, SourceText.From(code, Encoding.UTF8));
                }
            });
    }

    private static FactoryMethodBlueprint? BuildFactoryBlueprint(
        GeneratorAttributeSyntaxContext attrContext,
        CancellationToken cancellationToken)
    {
        if (attrContext.TargetSymbol is not IMethodSymbol methodSymbol)
        {
            return null;
        }

        if (!methodSymbol.IsStatic
            || !methodSymbol.IsPartialDefinition
            || methodSymbol.ReturnsVoid
            || methodSymbol.IsGenericMethod
            || methodSymbol.Parameters.Length < 1
            || methodSymbol.Parameters[0].Type.SpecialType != SpecialType.System_String)
        {
            return null;
        }

        var ownerType = methodSymbol.ContainingType;
        if (ownerType is null
            || ownerType.TypeKind != TypeKind.Class
            || ownerType.ContainingType is not null
            || ownerType.IsGenericType)
        {
            return null;
        }

        var compilation = attrContext.SemanticModel.Compilation;
        var hintPrefix = SymbolNameFormatter.FormatWithoutGlobal(ownerType);
        var hintFileName = $"{hintPrefix}.{methodSymbol.Name}.g.cs";

        var containingNamespace = ownerType.ContainingNamespace.IsGlobalNamespace
            ? string.Empty
            : ownerType.ContainingNamespace.ToDisplayString();

        var accessibilityKeyword = SyntaxFacts.GetText(methodSymbol.DeclaredAccessibility);
        var returnTypeDisplay = methodSymbol.ReturnType.ToDisplayString(SymbolNameFormatter.GlobalNullableFormat);

        var formattedParameters = new string[methodSymbol.Parameters.Length];
        for (var i = 0; i < methodSymbol.Parameters.Length; i++)
        {
            var param = methodSymbol.Parameters[i];
            var paramTypeDisplay = param.Type.ToDisplayString(SymbolNameFormatter.GlobalNullableFormat);
            formattedParameters[i] = $"{paramTypeDisplay} @{param.Name}";
        }

        var selectorArgName = "@" + methodSymbol.Parameters[0].Name;
        var signatureHeader = $"{accessibilityKeyword} static partial {returnTypeDisplay} {SymbolNameFormatter.EscapeIfKeyword(methodSymbol.Name)}({string.Join(", ", formattedParameters)})";

        var dispatchArms = new List<FactoryDispatchArm>();
        foreach (var candidate in SymbolNameFormatter.EnumerateAllNamedTypes(compilation.Assembly.GlobalNamespace))
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (candidate.TypeKind != TypeKind.Class
                || candidate.IsAbstract
                || candidate.IsStatic
                || candidate.IsGenericType
                || SymbolNameFormatter.HasEnclosingGenericType(candidate))
            {
                continue;
            }

            if (!compilation.IsSymbolAccessibleWithin(candidate, compilation.Assembly))
            {
                continue;
            }

            if (compilation is not CSharpCompilation csharpComp
                || !csharpComp.ClassifyConversion(candidate, methodSymbol.ReturnType).IsImplicit)
            {
                continue;
            }

            if (!TrySelectConstructorArguments(candidate, methodSymbol.Parameters, out var ctorArgList))
            {
                continue;
            }

            var runtimeKey = SymbolNameFormatter.FormatRuntimeMetadataFullName(candidate);
            var globalType = candidate.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);
            dispatchArms.Add(new FactoryDispatchArm(runtimeKey, globalType, ctorArgList));
        }

        dispatchArms.Sort(static (left, right) => StringComparer.Ordinal.Compare(left.RuntimeKey, right.RuntimeKey));

        return new FactoryMethodBlueprint(
            hintFileName,
            containingNamespace,
            ownerType.IsStatic,
            SymbolNameFormatter.EscapeIfKeyword(ownerType.Name),
            signatureHeader,
            selectorArgName,
            new StructuralList<FactoryDispatchArm>(dispatchArms.ToArray()));
    }

    private static bool TrySelectConstructorArguments(
        INamedTypeSymbol candidateType,
        System.Collections.Immutable.ImmutableArray<IParameterSymbol> factoryParameters,
        out string joinedArguments)
    {
        IMethodSymbol? winningCtor = null;
        string[]? winningArgs = null;

        foreach (var ctor in candidateType.InstanceConstructors)
        {
            if (ctor.IsStatic || ctor.DeclaredAccessibility != Accessibility.Public)
            {
                continue;
            }

            if (winningCtor is not null && ctor.Parameters.Length <= winningCtor.Parameters.Length)
            {
                continue;
            }

            if (TryBindConstructor(ctor, factoryParameters, out var boundArgs))
            {
                winningCtor = ctor;
                winningArgs = boundArgs;
            }
        }

        if (winningCtor is null || winningArgs is null)
        {
            joinedArguments = string.Empty;
            return false;
        }

        joinedArguments = string.Join(", ", winningArgs);
        return true;
    }

    private static bool TryBindConstructor(
        IMethodSymbol ctor,
        System.Collections.Immutable.ImmutableArray<IParameterSymbol> factoryParameters,
        out string[] argumentExpressions)
    {
        if (ctor.Parameters.Length == 0)
        {
            argumentExpressions = Array.Empty<string>();
            return true;
        }

        var bound = new string[ctor.Parameters.Length];
        for (var cIdx = 0; cIdx < ctor.Parameters.Length; cIdx++)
        {
            var ctorParam = ctor.Parameters[cIdx];
            var strippedCtorType = ctorParam.Type.WithNullableAnnotation(NullableAnnotation.None);
            IParameterSymbol? matchedFactoryParam = null;

            for (var fIdx = 1; fIdx < factoryParameters.Length; fIdx++)
            {
                var factoryParam = factoryParameters[fIdx];
                var strippedFactoryType = factoryParam.Type.WithNullableAnnotation(NullableAnnotation.None);
                if (SymbolEqualityComparer.Default.Equals(strippedFactoryType, strippedCtorType))
                {
                    matchedFactoryParam = factoryParam;
                    break;
                }
            }

            if (matchedFactoryParam is null)
            {
                argumentExpressions = Array.Empty<string>();
                return false;
            }

            var needsBang = matchedFactoryParam.NullableAnnotation == NullableAnnotation.Annotated
                && ctorParam.NullableAnnotation != NullableAnnotation.Annotated
                && !ctorParam.Type.IsValueType;

            bound[cIdx] = needsBang
                ? "@" + matchedFactoryParam.Name + "!"
                : "@" + matchedFactoryParam.Name;
        }

        argumentExpressions = bound;
        return true;
    }

    private static string RenderFactorySource(FactoryMethodBlueprint blueprint)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("#nullable enable");

        if (blueprint.ContainingNamespace.Length > 0)
        {
            sb.Append("namespace ").Append(blueprint.ContainingNamespace).AppendLine(";");
            sb.AppendLine();
        }

        if (blueprint.OwnerIsStatic)
        {
            sb.Append("static partial class ").AppendLine(blueprint.EscapedOwnerName);
        }
        else
        {
            sb.Append("partial class ").AppendLine(blueprint.EscapedOwnerName);
        }

        sb.AppendLine("{");
        sb.Append("    ").AppendLine(blueprint.MethodSignature);
        sb.AppendLine("    {");
        sb.Append("        return ").Append(blueprint.SelectorParamExpr).AppendLine(" switch");
        sb.AppendLine("        {");

        for (var i = 0; i < blueprint.Arms.Count; i++)
        {
            var arm = blueprint.Arms[i];
            sb.Append("            ")
                .Append(SymbolDisplay.FormatLiteral(arm.RuntimeKey, quote: true))
                .Append(" => new ")
                .Append(arm.GlobalTypeName)
                .Append('(')
                .Append(arm.ConstructorArguments)
                .AppendLine("),");
        }

        sb.AppendLine("            _ => null,");
        sb.AppendLine("        };");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private readonly struct FactoryDispatchArm : IEquatable<FactoryDispatchArm>
    {
        public FactoryDispatchArm(string runtimeKey, string globalTypeName, string constructorArguments)
        {
            this.RuntimeKey = runtimeKey;
            this.GlobalTypeName = globalTypeName;
            this.ConstructorArguments = constructorArguments;
        }

        public string RuntimeKey { get; }

        public string GlobalTypeName { get; }

        public string ConstructorArguments { get; }

        public bool Equals(FactoryDispatchArm other)
        {
            return string.Equals(this.RuntimeKey, other.RuntimeKey, StringComparison.Ordinal)
                && string.Equals(this.GlobalTypeName, other.GlobalTypeName, StringComparison.Ordinal)
                && string.Equals(this.ConstructorArguments, other.ConstructorArguments, StringComparison.Ordinal);
        }

        public override bool Equals(object? obj)
        {
            return obj is FactoryDispatchArm other && this.Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(this.RuntimeKey);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.GlobalTypeName);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.ConstructorArguments);
                return hash;
            }
        }
    }

    private sealed class FactoryMethodBlueprint : IEquatable<FactoryMethodBlueprint>
    {
        public FactoryMethodBlueprint(
            string hintFileName,
            string containingNamespace,
            bool ownerIsStatic,
            string escapedOwnerName,
            string methodSignature,
            string selectorParamExpr,
            StructuralList<FactoryDispatchArm> arms)
        {
            this.HintFileName = hintFileName;
            this.ContainingNamespace = containingNamespace;
            this.OwnerIsStatic = ownerIsStatic;
            this.EscapedOwnerName = escapedOwnerName;
            this.MethodSignature = methodSignature;
            this.SelectorParamExpr = selectorParamExpr;
            this.Arms = arms;
        }

        public string HintFileName { get; }

        public string ContainingNamespace { get; }

        public bool OwnerIsStatic { get; }

        public string EscapedOwnerName { get; }

        public string MethodSignature { get; }

        public string SelectorParamExpr { get; }

        public StructuralList<FactoryDispatchArm> Arms { get; }

        public bool Equals(FactoryMethodBlueprint? other)
        {
            if (other is null)
            {
                return false;
            }

            if (ReferenceEquals(this, other))
            {
                return true;
            }

            return this.OwnerIsStatic == other.OwnerIsStatic
                && string.Equals(this.HintFileName, other.HintFileName, StringComparison.Ordinal)
                && string.Equals(this.ContainingNamespace, other.ContainingNamespace, StringComparison.Ordinal)
                && string.Equals(this.EscapedOwnerName, other.EscapedOwnerName, StringComparison.Ordinal)
                && string.Equals(this.MethodSignature, other.MethodSignature, StringComparison.Ordinal)
                && string.Equals(this.SelectorParamExpr, other.SelectorParamExpr, StringComparison.Ordinal)
                && this.Arms.Equals(other.Arms);
        }

        public override bool Equals(object? obj)
        {
            return this.Equals(obj as FactoryMethodBlueprint);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(this.HintFileName);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.ContainingNamespace);
                hash = (hash * 397) ^ (this.OwnerIsStatic ? 1 : 0);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.EscapedOwnerName);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.MethodSignature);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.SelectorParamExpr);
                hash = (hash * 397) ^ this.Arms.GetHashCode();
                return hash;
            }
        }
    }
}
