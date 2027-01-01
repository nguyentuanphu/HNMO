// <copyright file="F5SubCodeUniquenessTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using HNMO.GameServer.MessageHandler;
using HNMO.Network.PlugIns;
using NUnit.Framework;

/// <summary>
/// Fails if any two 0xF5 packet definitions or group-0xF5 plugin handlers share the same subcode.
/// </summary>
[TestFixture]
public sealed partial class F5SubCodeUniquenessTests
{
    [GeneratedRegex(@"public static byte Code => 0xF5;.{0,300}?public static byte SubCode => (0x[0-9A-Fa-f]+);", RegexOptions.Singleline)]
    private static partial Regex F5SubCodeRegex();

    [GeneratedRegex(@"\b(?:RequestSubCode|ResponseSubCode|ClientSignalSubCode|ServerSignalSubCode)\s*=\s*(0x[0-9A-Fa-f]+)\b")]
    private static partial Regex PluginConstSubCodeRegex();

    [Test]
    public void FindDuplicates_DetectsClashWhenTwoHandlersShareASubCode()
    {
        var duplicates = FindDuplicates(
        [
            ("HandlerA", 0x7D),
            ("HandlerB", 0x7D),
            ("HandlerC", 0x82),
        ]);

        Assert.That(duplicates, Is.EqualTo(new[] { "0x7D (HandlerA, HandlerB)" }));
    }

    [Test]
    public void GroupF5Handlers_ByReflection_HaveNoDuplicateKeys()
    {
        var assembly = typeof(ChatCommandGroupHandlerPlugIn).Assembly;
        var entries = new List<(string Name, byte SubCode)>();

        foreach (var type in assembly.GetTypes())
        {
            if (type.IsAbstract || type.IsInterface)
            {
                continue;
            }

            var groupAttr = type.GetCustomAttribute<BelongsToGroupAttribute>();
            if (groupAttr is null || groupAttr.GroupKey != ChatCommandGroupHandlerPlugIn.GroupKey)
            {
                continue;
            }

            var keyProp = type.GetProperty("Key", BindingFlags.Instance | BindingFlags.Public);
            if (keyProp is null || keyProp.PropertyType != typeof(byte))
            {
                continue;
            }

            object? instance = null;
            try
            {
                instance = Activator.CreateInstance(type, nonPublic: true);
            }
            catch (Exception)
            {
                // Skip handlers that require DI parameters; they are still covered by constant/packet scan below.
                continue;
            }

            if (instance is not null && keyProp.GetValue(instance) is byte subCode)
            {
                entries.Add((type.Name, subCode));
            }
        }

        var duplicates = FindDuplicates(entries);
        Assert.That(duplicates, Is.Empty, $"Duplicate group-0xF5 handler Keys: {string.Join("; ", duplicates)}");
    }

    [Test]
    public void PacketFiles_And_PluginConstants_HaveNoDuplicateF5SubCodes()
    {
        var root = FindRepoRoot();
        AssertNoPacketFileDuplicates(Path.Combine(root, "server", "src", "Network", "Packets", "ClientToServer", "ClientToServerPackets.cs"), "ClientToServer");
        AssertNoPacketFileDuplicates(Path.Combine(root, "server", "src", "Network", "Packets", "ServerToClient", "ServerToClientPackets.cs"), "ServerToClient");

        var constEntries = new List<(string Name, byte SubCode)>();
        var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var dir in new[] { Path.Combine(root, "server", "src", "GameLogic"), Path.Combine(root, "server", "src", "GameServer") })
        {
            if (!Directory.Exists(dir))
            {
                continue;
            }

            foreach (var file in Directory.EnumerateFiles(dir, "*.cs", SearchOption.AllDirectories))
            {
                if (!seenFiles.Add(file))
                {
                    continue;
                }

                var text = File.ReadAllText(file);
                if (!text.Contains("0xF5", StringComparison.Ordinal) && !text.Contains("GroupKey", StringComparison.Ordinal) && !text.Contains("SignalSubCode", StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (Match match in PluginConstSubCodeRegex().Matches(text))
                {
                    var sub = Convert.ToByte(match.Groups[1].Value, 16);
                    constEntries.Add((Path.GetFileName(file), sub));
                }
            }
        }

        var duplicates = FindDuplicates(constEntries);
        Assert.That(duplicates, Is.Empty, $"Duplicate plugin 0xF5 subcode constants: {string.Join("; ", duplicates)}");
    }

    internal static IReadOnlyList<string> FindDuplicates(IEnumerable<(string Name, byte SubCode)> entries)
    {
        return entries
            .GroupBy(e => e.SubCode)
            .Where(g => g.Select(x => x.Name).Distinct(StringComparer.Ordinal).Count() > 1)
            .OrderBy(g => g.Key)
            .Select(g => $"0x{g.Key:X2} ({string.Join(", ", g.Select(x => x.Name).Distinct(StringComparer.Ordinal).OrderBy(n => n, StringComparer.Ordinal))})")
            .ToArray();
    }

    private static void AssertNoPacketFileDuplicates(string filePath, string label)
    {
        Assert.That(File.Exists(filePath), Is.True, $"Missing packet file: {filePath}");
        var text = File.ReadAllText(filePath);
        var entries = F5SubCodeRegex().Matches(text)
            .Select((m, i) => ($"{label}[{i}]", Convert.ToByte(m.Groups[1].Value, 16)));
        var duplicates = FindDuplicates(entries);
        Assert.That(duplicates, Is.Empty, $"{label} has duplicate 0xF5 subcodes: {string.Join("; ", duplicates)}");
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
