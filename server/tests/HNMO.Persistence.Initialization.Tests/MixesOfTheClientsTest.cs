// <copyright file="MixesOfTheClientsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Buffers.Binary;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using HNMO.DataModel.Configuration;

/// <summary>The installed game and the web game offer the mixes which the server of the season knows.</summary>
[TestFixture]
internal class MixesOfTheClientsTest
{
    private const int RecipeSize = 656;
    private const int MixTypeCount = 14;

    /// <summary>Every recipe of the game's file is a mix of the Season 6.3 server, the socket weapon among them.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task EveryRecipeIsKnownInSeason6Async()
    {
        var (context, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        var recipes = ReadRecipeNumbers();

        Assert.That(recipes, Does.Contain(57));
        Assert.That(recipes.Except(NumbersOf(configuration)), Is.Empty);
    }

    /// <summary>Both games hold the list of the Classic server's mixes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClassicListIsTheServersAsync()
    {
        var (context, configuration) = await TestGameConfiguration.CreateClassicAsync().ConfigureAwait(false);
        using var _ = context;
        var server = NumbersOf(configuration);

        Assert.That(ReadList(@"kClassicMixes = \{([^}]+)\}", "client", "src", "source", "GameLogic", "Items", "MixAvailability.h"), Is.EqualTo(server));
        Assert.That(ReadList(@"CLASSIC_MIXES = new Set\(\[([^\]]+)\]", "client", "web", "src", "game", "mixRecipes.ts"), Is.EqualTo(server));
    }

    private static int[] NumbersOf(GameConfiguration configuration)
        => configuration.Monsters.SelectMany(m => m.ItemCraftings).Select(c => (int)c.Number).Distinct().Order().ToArray();

    private static int[] ReadList(string pattern, params string[] path)
        => Regex.Match(File.ReadAllText(PathOf(path)), pattern).Groups[1].Value.Split(',').Select(n => int.Parse(n, CultureInfo.InvariantCulture)).ToArray();

    private static int[] ReadRecipeNumbers()
    {
        var bytes = File.ReadAllBytes(PathOf("client", "src", "bin", "Data", "Local", "mix.bmd"));
        var header = Decode(bytes.AsSpan(0, MixTypeCount * 4));
        var count = Enumerable.Range(0, MixTypeCount).Sum(i => BinaryPrimitives.ReadInt32LittleEndian(header.AsSpan(i * 4)));
        Assert.That(bytes, Has.Length.EqualTo(header.Length + (count * RecipeSize)));
        return Enumerable.Range(0, count)
            .Select(i => BinaryPrimitives.ReadInt32LittleEndian(Decode(bytes.AsSpan(header.Length + (i * RecipeSize), 8)).AsSpan(4)))
            .Distinct().Order().ToArray();
    }

    private static byte[] Decode(ReadOnlySpan<byte> bytes)
    {
        ReadOnlySpan<byte> key = [0xFC, 0xCF, 0xAB];
        var result = bytes.ToArray();
        for (var i = 0; i < result.Length; i++)
        {
            result[i] ^= key[i % key.Length];
        }

        return result;
    }

    private static string PathOf(params string[] path)
    {
        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "client", "web", "src")))
        {
            directory = directory.Parent;
        }

        return Path.Combine([directory?.FullName ?? throw new DirectoryNotFoundException("The repository's client folder wasn't found."), .. path]);
    }
}
