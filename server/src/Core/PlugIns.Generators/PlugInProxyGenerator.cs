// <copyright file="PlugInProxyGenerator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.PlugIns.Generators;

using HNMO.PlugIns.Generators.Internal;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

/// <summary>
/// Incremental Roslyn source generator that emits broadcast dispatch proxies for eligible
/// interfaces annotated with <c>[PlugInPoint]</c>.
/// </summary>
[Generator(LanguageNames.CSharp)]
public sealed class PlugInProxyGenerator : IIncrementalGenerator
{
    private const string PlugInPointAttrMetadataName = "HNMO.PlugIns.PlugInPointAttribute";
    private const string StrategyPlugInMetadataName = "HNMO.PlugIns.IStrategyPlugIn`1";
    private const string CancelEventArgsMetadataName = "System.ComponentModel.CancelEventArgs";
    private const string TaskMetadataName = "System.Threading.Tasks.Task";
    private const string ValueTaskMetadataName = "System.Threading.Tasks.ValueTask";

    private enum ProxyDispatchMode : byte
    {
        SyncVoid = 0,
        AsyncTask = 1,
        AsyncValueTask = 2,
    }

    /// <inheritdoc />
    public void Initialize(IncrementalGeneratorInitializationContext context)
    {
        var proxyBlueprints = context.SyntaxProvider
            .ForAttributeWithMetadataName(
                PlugInPointAttrMetadataName,
                predicate: static (node, _) => node is InterfaceDeclarationSyntax,
                transform: static (attrContext, _) => BuildProxyBlueprint(attrContext))
            .Where(static blueprint => blueprint is not null);

        context.RegisterSourceOutput(
            proxyBlueprints,
            static (productionContext, blueprint) =>
            {
                if (blueprint is not null)
                {
                    var code = RenderBroadcastProxy(blueprint);
                    productionContext.AddSource(blueprint.HintFileName, SourceText.From(code, Encoding.UTF8));
                }
            });
    }

    private static BroadcastProxyBlueprint? BuildProxyBlueprint(GeneratorAttributeSyntaxContext attrContext)
    {
        if (attrContext.TargetSymbol is not INamedTypeSymbol interfaceSymbol
            || interfaceSymbol.TypeKind != TypeKind.Interface
            || interfaceSymbol.IsGenericType
            || PlugInSymbolHelpers.HasEnclosingGenericType(interfaceSymbol))
        {
            return null;
        }

        if (!IsAccessibleDeclarationChain(interfaceSymbol))
        {
            return null;
        }

        var compilation = attrContext.SemanticModel.Compilation;
        var strategyOpenSymbol = compilation.GetTypeByMetadataName(StrategyPlugInMetadataName);

        foreach (var baseInterface in interfaceSymbol.AllInterfaces)
        {
            if (strategyOpenSymbol is not null
                && SymbolEqualityComparer.Default.Equals(baseInterface.OriginalDefinition, strategyOpenSymbol))
            {
                return null;
            }

            if (baseInterface.IsGenericType
                && baseInterface.MetadataName == "IStrategyPlugIn`1"
                && baseInterface.ContainingNamespace.ToDisplayString() == "HNMO.PlugIns")
            {
                return null;
            }

            foreach (var baseMember in baseInterface.GetMembers())
            {
                if (baseMember is not INamedTypeSymbol)
                {
                    return null;
                }
            }
        }

        var taskSymbol = compilation.GetTypeByMetadataName(TaskMetadataName);
        var valueTaskSymbol = compilation.GetTypeByMetadataName(ValueTaskMetadataName);
        var cancelEventArgsSymbol = compilation.GetTypeByMetadataName(CancelEventArgsMetadataName);

        var methodContracts = new List<ProxyMethodContract>();
        foreach (var member in interfaceSymbol.GetMembers())
        {
            if (member is INamedTypeSymbol)
            {
                continue;
            }

            if (member is not IMethodSymbol method
                || method.MethodKind != MethodKind.Ordinary
                || method.IsStatic
                || !method.IsAbstract
                || method.IsGenericMethod)
            {
                return null;
            }

            ProxyDispatchMode dispatchMode;
            if (method.ReturnsVoid)
            {
                dispatchMode = ProxyDispatchMode.SyncVoid;
            }
            else if (taskSymbol is not null && SymbolEqualityComparer.Default.Equals(method.ReturnType, taskSymbol))
            {
                dispatchMode = ProxyDispatchMode.AsyncTask;
            }
            else if (valueTaskSymbol is not null && SymbolEqualityComparer.Default.Equals(method.ReturnType, valueTaskSymbol))
            {
                dispatchMode = ProxyDispatchMode.AsyncValueTask;
            }
            else
            {
                return null;
            }

            var paramDeclarations = new string[method.Parameters.Length];
            var callArguments = new string[method.Parameters.Length];
            var firstCancelArg = string.Empty;

            for (var i = 0; i < method.Parameters.Length; i++)
            {
                var param = method.Parameters[i];
                if (param.RefKind != RefKind.None
                    || param.IsParams
                    || !compilation.IsSymbolAccessibleWithin(param.Type, compilation.Assembly))
                {
                    return null;
                }

                var escapedName = PlugInSymbolHelpers.EscapeIfKeyword(param.Name);
                var paramTypeDisplay = param.Type.ToDisplayString(PlugInSymbolHelpers.GlobalNullableFormat);
                paramDeclarations[i] = $"{paramTypeDisplay} {escapedName}";
                callArguments[i] = escapedName;

                if (firstCancelArg.Length == 0
                    && cancelEventArgsSymbol is not null
                    && IsOrInheritsFrom(param.Type, cancelEventArgsSymbol))
                {
                    firstCancelArg = escapedName;
                }
            }

            methodContracts.Add(new ProxyMethodContract(
                PlugInSymbolHelpers.EscapeIfKeyword(method.Name),
                dispatchMode,
                string.Join(", ", paramDeclarations),
                string.Join(", ", callArguments),
                firstCancelArg));
        }

        var qualifiedNoGlobal = PlugInSymbolHelpers.FormatWithoutGlobal(interfaceSymbol)
            .Replace('<', '_')
            .Replace('>', '_');
        var hintFileName = qualifiedNoGlobal + ".Proxy.g.cs";

        var containingNamespace = interfaceSymbol.ContainingNamespace.IsGlobalNamespace
            ? string.Empty
            : interfaceSymbol.ContainingNamespace.ToDisplayString();

        var proxyClassName = PlugInSymbolHelpers.BuildProxyClassName(interfaceSymbol);
        var interfaceGlobalName = interfaceSymbol.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

        return new BroadcastProxyBlueprint(
            hintFileName,
            containingNamespace,
            proxyClassName,
            interfaceGlobalName,
            new StructuralList<ProxyMethodContract>(methodContracts.ToArray()));
    }

    private static bool IsAccessibleDeclarationChain(INamedTypeSymbol symbol)
    {
        for (INamedTypeSymbol? current = symbol; current is not null; current = current.ContainingType)
        {
            if (current.DeclaredAccessibility != Accessibility.Public
                && current.DeclaredAccessibility != Accessibility.Internal
                && current.DeclaredAccessibility != Accessibility.ProtectedOrInternal)
            {
                return false;
            }
        }

        return true;
    }

    private static bool IsOrInheritsFrom(ITypeSymbol typeSymbol, INamedTypeSymbol expectedBase)
    {
        for (ITypeSymbol? current = typeSymbol; current is not null; current = current.BaseType)
        {
            if (SymbolEqualityComparer.Default.Equals(current, expectedBase))
            {
                return true;
            }
        }

        return false;
    }

    private static string RenderBroadcastProxy(BroadcastProxyBlueprint blueprint)
    {
        var sb = new StringBuilder();
        sb.AppendLine("// <auto-generated />");
        sb.AppendLine("#nullable enable");

        if (blueprint.ContainingNamespace.Length > 0)
        {
            sb.Append("namespace ").Append(blueprint.ContainingNamespace).AppendLine(";");
            sb.AppendLine();
        }

        sb.AppendLine("[global::System.CodeDom.Compiler.GeneratedCode(\"HNMO.PlugIns.Generators.PlugInProxyGenerator\", \"1.0\")]");
        sb.Append("internal sealed class ")
            .Append(blueprint.ProxyClassName)
            .Append(" : global::HNMO.PlugIns.PlugInContainerBase<")
            .Append(blueprint.InterfaceGlobalName)
            .Append(">, ")
            .AppendLine(blueprint.InterfaceGlobalName);
        sb.AppendLine("{");
        sb.Append("    public ")
            .Append(blueprint.ProxyClassName)
            .AppendLine("(global::HNMO.PlugIns.PlugInManager manager)");
        sb.AppendLine("        : base(manager)");
        sb.AppendLine("    {");
        sb.AppendLine("    }");

        for (var i = 0; i < blueprint.Methods.Count; i++)
        {
            var method = blueprint.Methods[i];
            var isAsync = method.Mode != ProxyDispatchMode.SyncVoid;
            var returnSignature = method.Mode switch
            {
                ProxyDispatchMode.AsyncTask => "async global::System.Threading.Tasks.Task",
                ProxyDispatchMode.AsyncValueTask => "async global::System.Threading.Tasks.ValueTask",
                _ => "void",
            };

            sb.AppendLine();
            sb.Append("    public ")
                .Append(returnSignature)
                .Append(' ')
                .Append(method.EscapedMethodName)
                .Append('(')
                .Append(method.ParameterDeclarations)
                .AppendLine(")");
            sb.AppendLine("    {");

            if (isAsync)
            {
                sb.AppendLine("        var activePlugIns = await this.SnapshotActivePlugInsAsync().ConfigureAwait(false);");
            }
            else
            {
                sb.AppendLine("        var activePlugIns = this.SnapshotActivePlugIns();");
            }

            sb.Append("        foreach (")
                .Append(blueprint.InterfaceGlobalName)
                .AppendLine(" plugIn in activePlugIns)");
            sb.AppendLine("        {");

            var hasCancelCheck = method.CancelParameterName.Length > 0;
            var indent = hasCancelCheck ? "                " : "            ";

            if (hasCancelCheck)
            {
                sb.Append("            if (!")
                    .Append(method.CancelParameterName)
                    .AppendLine(".Cancel)");
                sb.AppendLine("            {");
            }

            sb.Append(indent).AppendLine("try");
            sb.Append(indent).AppendLine("{");
            if (isAsync)
            {
                sb.Append(indent)
                    .Append("    await plugIn.")
                    .Append(method.EscapedMethodName)
                    .Append('(')
                    .Append(method.CallArgumentList)
                    .AppendLine(").ConfigureAwait(false);");
            }
            else
            {
                sb.Append(indent)
                    .Append("    plugIn.")
                    .Append(method.EscapedMethodName)
                    .Append('(')
                    .Append(method.CallArgumentList)
                    .AppendLine(");");
            }

            sb.Append(indent).AppendLine("}");
            sb.Append(indent).AppendLine("catch (global::System.Exception ex)");
            sb.Append(indent).AppendLine("{");
            sb.Append(indent).AppendLine("    this.LogPlugInError(plugIn, ex);");
            sb.Append(indent).AppendLine("}");

            if (hasCancelCheck)
            {
                sb.AppendLine("            }");
            }

            sb.AppendLine("        }");
            sb.AppendLine("    }");
        }

        sb.AppendLine();
        sb.AppendLine("    [global::System.Runtime.CompilerServices.ModuleInitializer]");
        sb.AppendLine("    internal static void Register()");
        sb.AppendLine("    {");
        sb.Append("        global::HNMO.PlugIns.PlugInProxyRegistry.Register<")
            .Append(blueprint.InterfaceGlobalName)
            .Append(">(static manager => new ")
            .Append(blueprint.ProxyClassName)
            .AppendLine("(manager));");
        sb.AppendLine("    }");
        sb.AppendLine("}");
        return sb.ToString();
    }

    private readonly struct ProxyMethodContract : IEquatable<ProxyMethodContract>
    {
        public ProxyMethodContract(
            string escapedMethodName,
            ProxyDispatchMode mode,
            string parameterDeclarations,
            string callArgumentList,
            string cancelParameterName)
        {
            this.EscapedMethodName = escapedMethodName;
            this.Mode = mode;
            this.ParameterDeclarations = parameterDeclarations;
            this.CallArgumentList = callArgumentList;
            this.CancelParameterName = cancelParameterName;
        }

        public string EscapedMethodName { get; }

        public ProxyDispatchMode Mode { get; }

        public string ParameterDeclarations { get; }

        public string CallArgumentList { get; }

        public string CancelParameterName { get; }

        public bool Equals(ProxyMethodContract other)
        {
            return this.Mode == other.Mode
                && string.Equals(this.EscapedMethodName, other.EscapedMethodName, StringComparison.Ordinal)
                && string.Equals(this.ParameterDeclarations, other.ParameterDeclarations, StringComparison.Ordinal)
                && string.Equals(this.CallArgumentList, other.CallArgumentList, StringComparison.Ordinal)
                && string.Equals(this.CancelParameterName, other.CancelParameterName, StringComparison.Ordinal);
        }

        public override bool Equals(object? obj)
        {
            return obj is ProxyMethodContract other && this.Equals(other);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(this.EscapedMethodName);
                hash = (hash * 397) ^ (int)this.Mode;
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.ParameterDeclarations);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.CancelParameterName);
                return hash;
            }
        }
    }

    private sealed class BroadcastProxyBlueprint : IEquatable<BroadcastProxyBlueprint>
    {
        public BroadcastProxyBlueprint(
            string hintFileName,
            string containingNamespace,
            string proxyClassName,
            string interfaceGlobalName,
            StructuralList<ProxyMethodContract> methods)
        {
            this.HintFileName = hintFileName;
            this.ContainingNamespace = containingNamespace;
            this.ProxyClassName = proxyClassName;
            this.InterfaceGlobalName = interfaceGlobalName;
            this.Methods = methods;
        }

        public string HintFileName { get; }

        public string ContainingNamespace { get; }

        public string ProxyClassName { get; }

        public string InterfaceGlobalName { get; }

        public StructuralList<ProxyMethodContract> Methods { get; }

        public bool Equals(BroadcastProxyBlueprint? other)
        {
            if (other is null)
            {
                return false;
            }

            if (ReferenceEquals(this, other))
            {
                return true;
            }

            return string.Equals(this.HintFileName, other.HintFileName, StringComparison.Ordinal)
                && string.Equals(this.ContainingNamespace, other.ContainingNamespace, StringComparison.Ordinal)
                && string.Equals(this.ProxyClassName, other.ProxyClassName, StringComparison.Ordinal)
                && string.Equals(this.InterfaceGlobalName, other.InterfaceGlobalName, StringComparison.Ordinal)
                && this.Methods.Equals(other.Methods);
        }

        public override bool Equals(object? obj)
        {
            return this.Equals(obj as BroadcastProxyBlueprint);
        }

        public override int GetHashCode()
        {
            unchecked
            {
                var hash = StringComparer.Ordinal.GetHashCode(this.HintFileName);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.ContainingNamespace);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.ProxyClassName);
                hash = (hash * 397) ^ StringComparer.Ordinal.GetHashCode(this.InterfaceGlobalName);
                hash = (hash * 397) ^ this.Methods.GetHashCode();
                return hash;
            }
        }
    }
}
