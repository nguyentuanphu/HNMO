// <copyright file="JewelKindsOfTheWebTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.IO;
using System.Text.RegularExpressions;

/// <summary>The web offers the jewel bundles and the fees of the server.</summary>
[TestFixture]
internal class JewelKindsOfTheWebTest
{
    /// <summary>Each jewel mix of the server's data stands in the web's table with the same items.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task WebOffersTheServersJewelMixesAsync()
    {
        var (context, configuration) = await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        var kinds = Regex.Matches(ReadFile("client", "web", "src", "game", "jewelMixer.ts"), @"\{ item: (\d+), single: \[(\d+), (\d+)\], bundle: \[(\d+), (\d+)\] \}")
            .Select(m => string.Join(' ', m.Groups.Values.Skip(1).Select(g => g.Value)));
        var mixes = configuration.JewelMixes.OrderBy(m => m.Number)
            .Select(m => $"{m.Number} {m.SingleJewel!.Group} {m.SingleJewel.Number} {m.MixedJewel!.Group} {m.MixedJewel.Number}");

        Assert.That(kinds, Is.EqualTo(mixes));
    }

    /// <summary>The fees which the web names are the ones which the server takes.</summary>
    /// <param name="serverName">The name of the fee in the server's action.</param>
    /// <param name="webName">The name of the fee in the web's table.</param>
    [TestCase("CombineFeePerTen", "COMBINE_FEE_PER_TEN")]
    [TestCase("DismantleFee", "DISMANTLE_FEE")]
    public void WebNamesTheServersFees(string serverName, string webName)
    {
        var server = Regex.Match(ReadFile("server", "src", "GameLogic", "PlayerActions", "Items", "ItemStackAction.cs"), serverName + @" = ([\d_]+);").Groups[1].Value;
        var web = Regex.Match(ReadFile("client", "web", "src", "game", "jewelMixer.ts"), webName + @" = ([\d_]+);").Groups[1].Value;

        Assert.That(server, Is.Not.Empty);
        Assert.That(web, Is.EqualTo(server));
    }

    private static string ReadFile(params string[] path)
    {
        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "client", "web", "src")))
        {
            directory = directory.Parent;
        }

        return File.ReadAllText(Path.Combine([directory?.FullName ?? throw new DirectoryNotFoundException("The repository's client folder wasn't found."), .. path]));
    }
}
