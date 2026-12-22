// <copyright file="RoslynCompilationHarness.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.GeneratorsAndTelemetry.Tests;

using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using HNMO.Annotations;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using NUnit.Framework;

/// <summary>
/// Compiles C# snippets in memory with Roslyn <see cref="CSharpGeneratorDriver"/> and loads
/// emitted assemblies into collectible <see cref="AssemblyLoadContext"/> scopes for runtime verification.
/// </summary>
internal static class RoslynCompilationHarness
{
    private static readonly Lazy<ImmutableArray<MetadataReference>> PlatformReferences = new(CreatePlatformReferences);

    public static CSharpCompilation CreateCompilation(
        string assemblyName,
        IEnumerable<string> sources,
        IEnumerable<MetadataReference>? extraReferences = null,
        bool includeAnnotations = true)
    {
        var syntaxTrees = sources
            .Select((src, idx) => CSharpSyntaxTree.ParseText(src, CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview), $"Input_{idx}.cs"))
            .ToList();

        var refs = new List<MetadataReference>(PlatformReferences.Value);
        if (includeAnnotations)
        {
            refs.Add(MetadataReference.CreateFromFile(typeof(CloneableAttribute).Assembly.Location));
        }

        if (extraReferences is not null)
        {
            refs.AddRange(extraReferences);
        }

        var options = new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary,
            nullableContextOptions: NullableContextOptions.Enable);

        return CSharpCompilation.Create(assemblyName, syntaxTrees, refs, options);
    }

    public static (GeneratorDriverRunResult RunResult, Compilation OutputCompilation, ImmutableArray<Diagnostic> GeneratorDiagnostics) RunGenerators(
        Compilation inputCompilation,
        params IIncrementalGenerator[] generators)
    {
        var sourceGenerators = generators.Select(GeneratorExtensions.AsSourceGenerator).ToArray();
        var parseOptions = inputCompilation.SyntaxTrees.FirstOrDefault()?.Options as CSharpParseOptions
            ?? CSharpParseOptions.Default.WithLanguageVersion(LanguageVersion.Preview);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            generators: sourceGenerators,
            parseOptions: parseOptions,
            driverOptions: new GeneratorDriverOptions(
                disabledOutputs: IncrementalGeneratorOutputKind.None,
                trackIncrementalGeneratorSteps: true));

        driver = driver.RunGeneratorsAndUpdateCompilation(inputCompilation, out var updatedCompilation, out var generatorDiagnostics);
        return (driver.GetRunResult(), updatedCompilation, generatorDiagnostics);
    }

    public static byte[] EmitToPeBytes(Compilation compilation)
    {
        using var peStream = new MemoryStream();
        var emitResult = compilation.Emit(peStream);
        if (!emitResult.Success)
        {
            var formattedErrors = string.Join(
                Environment.NewLine,
                emitResult.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
            var generatedCodeDump = string.Join(
                Environment.NewLine + "=== FILE ===" + Environment.NewLine,
                compilation.SyntaxTrees.Select(t => $"// {t.FilePath}{Environment.NewLine}{t}"));
            Assert.Fail($"Compilation emit failed:{Environment.NewLine}{formattedErrors}{Environment.NewLine}{generatedCodeDump}");
        }

        return peStream.ToArray();
    }

    public static LoadedTestAssembly LoadAssembly(
        byte[] primaryAssemblyBytes,
        params (string SimpleName, byte[] Bytes)[] dependencyAssemblies)
    {
        var context = new IsolatedTestLoadContext(dependencyAssemblies);
        using var stream = new MemoryStream(primaryAssemblyBytes);
        var assembly = context.LoadFromStream(stream);
        return new LoadedTestAssembly(context, assembly);
    }

    private static ImmutableArray<MetadataReference> CreatePlatformReferences()
    {
        var trustedAssemblies = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")) ?? string.Empty;
        var builder = ImmutableArray.CreateBuilder<MetadataReference>();
        foreach (var path in trustedAssemblies.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var fileName = Path.GetFileNameWithoutExtension(path);
            if (fileName.StartsWith("System.", StringComparison.Ordinal)
                || fileName == "mscorlib"
                || fileName == "netstandard"
                || fileName.StartsWith("Microsoft.CSharp", StringComparison.Ordinal))
            {
                builder.Add(MetadataReference.CreateFromFile(path));
            }
        }

        return builder.ToImmutable();
    }

    internal sealed class LoadedTestAssembly : IDisposable
    {
        private readonly AssemblyLoadContext _context;

        public LoadedTestAssembly(AssemblyLoadContext context, Assembly assembly)
        {
            this._context = context;
            this.Assembly = assembly;
        }

        public Assembly Assembly { get; }

        public void Dispose()
        {
            this._context.Unload();
        }
    }

    private sealed class IsolatedTestLoadContext : AssemblyLoadContext
    {
        private readonly Dictionary<string, byte[]> _dependencies;

        public IsolatedTestLoadContext(IEnumerable<(string SimpleName, byte[] Bytes)> dependencies)
            : base(isCollectible: true)
        {
            this._dependencies = dependencies.ToDictionary(x => x.SimpleName, x => x.Bytes, StringComparer.OrdinalIgnoreCase);
        }

        protected override Assembly? Load(AssemblyName assemblyName)
        {
            if (assemblyName.Name is not null && this._dependencies.TryGetValue(assemblyName.Name, out var rawBytes))
            {
                using var ms = new MemoryStream(rawBytes);
                return this.LoadFromStream(ms);
            }

            if (assemblyName.Name == typeof(CloneableAttribute).Assembly.GetName().Name)
            {
                return typeof(CloneableAttribute).Assembly;
            }

            return null;
        }
    }
}
