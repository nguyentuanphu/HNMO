// <copyright file="F5SubCodeUniquenessTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text.RegularExpressions;
using NUnit.Framework;

/// <summary>
/// Fails if any two packet definitions in ClientToServerPackets or ServerToClientPackets share the same 0xF5 subcode.
/// </summary>
[TestFixture]
public sealed partial class F5SubCodeUniquenessTests
{
    [GeneratedRegex(@"public static byte Code => 0xF5;.{0,300}?public static byte SubCode => (0x[0-9A-Fa-f]+);", RegexOptions.Singleline)]
    private static partial Regex F5SubCodeRegex();

    [Test]
    public void ClientToServer_And_ServerToClient_HaveNoDuplicateF5SubCodes()
    {
        var root = FindRepoRoot();
        AssertNoDuplicates(Path.Combine(root, "server", "src", "Network", "Packets", "ClientToServer", "ClientToServerPackets.cs"), "ClientToServer");
        AssertNoDuplicates(Path.Combine(root, "server", "src", "Network", "Packets", "ServerToClient", "ServerToClientPackets.cs"), "ServerToClient");
    }

    private static void AssertNoDuplicates(string filePath, string label)
    {
        Assert.That(File.Exists(filePath), Is.True, $"Missing packet file: {filePath}");
        var text = File.ReadAllText(filePath);
        var seen = new HashSet<int>();
        var duplicates = new List<string>();
        foreach (Match match in F5SubCodeRegex().Matches(text))
        {
            var sub = Convert.ToInt32(match.Groups[1].Value, 16);
            if (!seen.Add(sub))
            {
                duplicates.Add($"0x{sub:X2}");
            }
        }

        Assert.That(duplicates, Is.Empty, $"{label} has duplicate 0xF5 subcodes: {string.Join(", ", duplicates)}");
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null)
        {
            if (Directory.Exists(Path.Combine(dir.FullName, "server", "src", "Network", "Packets")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not locate repository root containing server/src/Network/Packets.");
    }
}
