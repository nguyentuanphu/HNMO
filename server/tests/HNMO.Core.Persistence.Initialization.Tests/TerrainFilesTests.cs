// <copyright file="TerrainFilesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

/// <summary>Tests for <see cref="TerrainFiles"/>.</summary>
[TestFixture]
public class TerrainFilesTests
{
    /// <summary>Checks which files are looked for, in which order.</summary>
    /// <param name="map">The number of the map.</param>
    /// <param name="name">The name of the map.</param>
    /// <param name="prefix">The prefix.</param>
    /// <param name="discriminator">Tells maps with the same number apart.</param>
    /// <param name="expected">The files.</param>
    [TestCase(0, "Lorencia", "", 0, "Terrain1")]
    [TestCase(0, "Lorencia", "075_", 0, "075_Terrain1")]
    [TestCase(9, "Devil Square", "", 2, "Terrain10_2 Terrain10")]
    [TestCase(1, "Lost Tower 2", "", 0, "Terrain2 Terrain1")]
    [TestCase(1, "Lost Tower 2", "", 1, "Terrain2_1 Terrain2 Terrain1_1 Terrain1")]
    [TestCase(17, "Blood Castle 7", "", 0, "Terrain18 Terrain17 Terrain16 Terrain15 Terrain14 Terrain13 Terrain12 Terrain11 Terrain10 Terrain9 Terrain8")]
    [TestCase(5, "", "", 0, "Terrain6")]
    [TestCase(1, "2", "", 0, "Terrain2 Terrain1")]
    public void OrderOfTheFiles(short map, string name, string prefix, int discriminator, string expected)
    {
        var asked = new List<string>();
        var files = new TerrainFiles(x =>
        {
            asked.Add(x);
            return null;
        });

        Assert.That(files.Find(map, name, prefix, discriminator), Is.Null);
        Assert.That(asked, Is.EqualTo(expected.Split(' ').Select(x => x + ".att")));

        asked.Clear();
        files.Find(3, "Dungeon");
        Assert.That(asked, Is.EqualTo(new[] { "Terrain4.att" }), "There is no prefix and no discriminator without a word.");
    }

    /// <summary>The first file which is there counts.</summary>
    [Test]
    public void FirstFileCounts()
    {
        var files = new TerrainFiles(x => x is "Terrain12.att" or "Terrain11.att" ? Encoding.ASCII.GetBytes(x) : null);
        Assert.That(files.Find(15, "Blood Castle 5"), Is.EqualTo("Terrain12.att"u8.ToArray()));
    }

    /// <summary>A longer file is cut.</summary>
    /// <param name="length">The length of the file.</param>
    /// <param name="expected">The length of the terrain.</param>
    [TestCase(65539, 65539)]
    [TestCase(65540, 65540)]
    [TestCase(196605, 196605)]
    [TestCase(196606, 196605)]
    public void LongFileIsCut(int length, int expected) => Assert.That(new TerrainFiles(_ => new byte[length]).Find(0, "Lorencia"), Has.Length.EqualTo(expected));
}
