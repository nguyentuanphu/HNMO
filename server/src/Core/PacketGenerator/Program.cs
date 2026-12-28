// <copyright file="Program.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.PacketGenerator;

using System;
using System.IO;

/// <summary>
/// Command-line entry point for <c>HNMO.Core.PacketGenerator</c>.
/// </summary>
public static class Program
{
    /// <summary>
    /// Executes packet catalog validation and target code emission.
    /// </summary>
    /// <param name="args">Command-line options (<c>--spec-dir</c>, <c>--csharp-out</c>, <c>--web-out</c>, <c>--desktop-out</c>, <c>--verify-csharp</c>).</param>
    /// <returns>Zero on success; non-zero on validation or verification failure.</returns>
    public static int Main(string[] args)
    {
        string? specDir = null;
        string? csharpOut = null;
        string? webOut = null;
        string? desktopOut = null;
        string? verifyCsharpDir = null;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--spec-dir" when i + 1 < args.Length:
                    specDir = args[++i];
                    break;
                case "--csharp-out" when i + 1 < args.Length:
                    csharpOut = args[++i];
                    break;
                case "--web-out" when i + 1 < args.Length:
                    webOut = args[++i];
                    break;
                case "--desktop-out" when i + 1 < args.Length:
                    desktopOut = args[++i];
                    break;
                case "--verify-csharp" when i + 1 < args.Length:
                    verifyCsharpDir = args[++i];
                    break;
                default:
                    Console.Error.WriteLine($"Unrecognized or incomplete argument: {args[i]}");
                    return 2;
            }
        }

        try
        {
            var resolvedSpecDir = specDir ?? CatalogReader.LocateBundledDefinitionsDirectory();
            var bundle = CatalogReader.LoadAndValidate(resolvedSpecDir);

            Console.WriteLine(
                $"Validated {bundle.Manifest.Totals.CatalogPackets} catalog packets (+{bundle.Manifest.Totals.RawExtensionPackets} raw), " +
                $"{bundle.Manifest.Totals.TotalStructuresIncludingHeaders} structures, and {bundle.Manifest.Totals.TotalEnumsIncludingCommon} enums.");

            if (!string.IsNullOrEmpty(verifyCsharpDir))
            {
                var expected = CSharpPacketEmitter.RenderAllFiles(bundle);
                foreach (var (fileName, expectedSource) in expected)
                {
                    var diskPath = Path.Combine(verifyCsharpDir, fileName);
                    if (!File.Exists(diskPath))
                    {
                        Console.Error.WriteLine($"Missing generated file: {fileName}");
                        return 1;
                    }

                    var actualSource = File.ReadAllText(diskPath).Replace("\r\n", "\n", StringComparison.Ordinal);
                    var normalizedExpected = expectedSource.Replace("\r\n", "\n", StringComparison.Ordinal);
                    if (!string.Equals(actualSource, normalizedExpected, StringComparison.Ordinal))
                    {
                        Console.Error.WriteLine($"Drift detected in generated file: {fileName}");
                        return 1;
                    }
                }

                Console.WriteLine($"Verified {expected.Count} C# generated files with zero drift.");
            }

            if (!string.IsNullOrEmpty(csharpOut))
            {
                CSharpPacketEmitter.EmitToDirectory(bundle, csharpOut);
                Console.WriteLine($"Emitted C# packet contracts to: {Path.GetFileName(csharpOut)}");
            }

            if (!string.IsNullOrEmpty(webOut))
            {
                WebDescriptorEmitter.EmitToFile(bundle, webOut);
                Console.WriteLine($"Emitted web TypeScript descriptors to: {Path.GetFileName(webOut)}");
            }

            if (!string.IsNullOrEmpty(desktopOut))
            {
                DesktopInteropEmitter.EmitToDirectory(bundle, desktopOut);
                Console.WriteLine($"Emitted desktop interop bindings to: {Path.GetFileName(desktopOut)}");
            }

            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"PacketGenerator error: {ex.Message}");
            return 1;
        }
    }
}
