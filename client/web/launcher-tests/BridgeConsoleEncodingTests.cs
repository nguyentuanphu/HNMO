// <copyright file="BridgeConsoleEncodingTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

using System;
using System.IO;
using System.Text;
using NUnit.Framework;

namespace HNMO.Web.LauncherTests;

/// <summary>
/// Verifies that the web bridge configures UTF-8 console output without a byte-order mark
/// before writing any Vietnamese text, and preserves the startup log marker for <c>start-hnmo.sh</c>.
/// </summary>
[TestFixture]
public sealed class BridgeConsoleEncodingTests
{
    [Test]
    public void ProgramSetsUtf8OutputEncodingWithoutBomBeforeFirstConsoleWrite()
    {
        var repoRoot = FindRepoRoot();
        var programPath = Path.Combine(repoRoot, "client", "web", "bridge", "Program.cs");
        var source = File.ReadAllText(programPath, Encoding.UTF8);

        var encodingIndex = source.IndexOf(
            "Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);",
            StringComparison.Ordinal);
        var firstWriteIndex = source.IndexOf("Console.WriteLine(", StringComparison.Ordinal);
        var firstErrorWriteIndex = source.IndexOf("Console.Error.WriteLine(", StringComparison.Ordinal);

        Assert.Multiple(() =>
        {
            Assert.That(encodingIndex, Is.GreaterThanOrEqualTo(0), "bridge Program.cs must set UTF-8 console output without BOM.");
            Assert.That(firstWriteIndex, Is.GreaterThan(encodingIndex), "UTF-8 output must be configured before the first Console.WriteLine.");
            Assert.That(firstErrorWriteIndex, Is.GreaterThan(encodingIndex), "UTF-8 output must be configured before the first Console.Error.WriteLine.");
            Assert.That(source, Does.Contain("IOException"), "Must handle missing/redirected console IOException.");
            Assert.That(source, Does.Contain("PlatformNotSupportedException"), "Must handle PlatformNotSupportedException.");
            Assert.That(source, Does.Contain("HNMO: settings read / đã đọc cài đặt"), "Must preserve the start-hnmo.sh marker and Vietnamese text.");
        });
    }

    [Test]
    public void Utf8NoBomEncodingRoundTripsSettingsReadLineWithoutPreamble()
    {
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        const string line = "HNMO: settings read / đã đọc cài đặt";

        var bytes = encoding.GetBytes(line);

        Assert.Multiple(() =>
        {
            Assert.That(encoding.GetPreamble(), Is.Empty);
            Assert.That(encoding.GetString(bytes), Is.EqualTo(line));
            Assert.That(encoding.GetString(bytes), Does.Contain("HNMO: settings read"));
        });
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "client", "web", "bridge", "Program.cs")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing client/web/bridge/Program.cs.");
    }
}
