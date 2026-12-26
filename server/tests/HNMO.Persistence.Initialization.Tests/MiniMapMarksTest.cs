// <copyright file="MiniMapMarksTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Buffers.Binary;
using System.IO;
using System.Text;
using HNMO.DataModel.Configuration;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Compares the marks of the clients' mini maps with the places of the NPCs on the server, because the marks are data of
/// the clients: a player who follows a mark has to find somebody there.
/// </summary>
[TestFixture]
internal class MiniMapMarksTest
{
    private const int MarkCount = 100;
    private const int MarkSize = 116;
    private const int MaximumDistance = 3;
    private const short BuffSoldierNumber = 257;

    private static readonly byte[] Key = [0xFC, 0xCF, 0xAB];

    /// <summary>
    /// Tests that an NPC stands at each mark of an NPC, in the files of every language.
    /// </summary>
    /// <param name="isClassic">If set to <c>true</c>, the data of Classic is used.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task AnNpcStandsAtEveryMarkAsync(bool isClassic)
    {
        var provider = new InMemoryPersistenceContextProvider();
        DataInitializationBase initializer = isClassic
            ? new Version097d.DataInitialization(provider, NullLoggerFactory.Instance)
            : new VersionSeasonSix.DataInitialization(provider, NullLoggerFactory.Instance);
        await initializer.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();

        var marks = 0;
        var wrong = new List<string>();
        foreach (var file in Directory.EnumerateFiles(FindFolder(), "Minimap_World*.bmd", SearchOption.AllDirectories))
        {
            var world = int.Parse(new string(Path.GetFileName(file)["Minimap_World".Length..].TakeWhile(char.IsAsciiDigit).ToArray()));
            var map = configuration.Maps.FirstOrDefault(m => m.Number == world - 1 && m.Discriminator == 0);
            if (map is null)
            {
                continue; // Not a map of this season.
            }

            var places = map.MonsterSpawns.Where(s => s.X2 - s.X1 <= 1 && s.Y2 - s.Y1 <= 1).Select(s => (X: (int)s.X1, Y: (int)s.Y1, Npc: s.MonsterDefinition!.Number)).ToList();
            foreach (var (x, y, name) in ReadNpcMarks(await File.ReadAllBytesAsync(file).ConfigureAwait(false)))
            {
                marks++;

                // The soldier who gives the buff has another name on the server, and guards stand close to some of his marks.
                var isBuffSoldier = name.Contains("Phantom", StringComparison.Ordinal) || name.Contains("Fantasma", StringComparison.Ordinal);
                if (!places.Any(p => (!isBuffSoldier || p.Npc == BuffSoldierNumber) && Math.Abs(p.X - x) <= MaximumDistance && Math.Abs(p.Y - y) <= MaximumDistance))
                {
                    wrong.Add($"{Path.GetFileName(file)}: {name} at {x}, {y}");
                }
            }
        }

        Assert.Multiple(() =>
        {
            Assert.That(marks, Is.GreaterThan(100));
            Assert.That(wrong, Is.Empty, string.Join("\n", wrong));
        });
    }

    private static IEnumerable<(int X, int Y, string Name)> ReadNpcMarks(byte[] file)
    {
        for (var i = 0; i < MarkCount; i++)
        {
            var mark = file.Skip(i * MarkSize).Take(MarkSize).Select((value, index) => (byte)(value ^ Key[index % Key.Length])).ToArray();
            if (mark[0] == 1)
            {
                yield return (BinaryPrimitives.ReadInt32LittleEndian(mark.AsSpan(4)), BinaryPrimitives.ReadInt32LittleEndian(mark.AsSpan(8)), Encoding.UTF8.GetString(mark.AsSpan(16)).Split('\0')[0]);
            }
        }
    }

    private static string FindFolder()
    {
        for (var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); directory is not null; directory = directory.Parent)
        {
            var folder = Path.Combine(directory.FullName, "client", "src", "bin", "Data", "Local");
            if (Directory.Exists(folder))
            {
                return folder;
            }
        }

        throw new DirectoryNotFoundException("The folder of the clients' data wasn't found above the test directory.");
    }
}
