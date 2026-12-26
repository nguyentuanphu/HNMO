// <copyright file="EventLevelBandsOfTheClientsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.IO;
using System.Text.RegularExpressions;
using HNMO.DataModel.Configuration;

/// <summary>The clients offer the castle or square which the server lets a level into.</summary>
[TestFixture]
internal class EventLevelBandsOfTheClientsTest
{
    /// <summary>The level bands of the desktop client are the ones of the server's data.</summary>
    /// <param name="classic">Whether it is Classic 0.97d.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task DesktopBandsAreTheServersAsync(bool classic)
    {
        var (context, configuration) = classic
            ? await TestGameConfiguration.CreateClassicAsync().ConfigureAwait(false)
            : await TestGameConfiguration.CreateSeason6Async().ConfigureAwait(false);
        using var _ = context;
        var header = File.ReadAllText(Path.Combine(FindRepository(), "client", "src", "source", "GameLogic", "Events", "EventLevelBands.h"));

        Assert.Multiple(() =>
        {
            foreach (var (type, name) in new[] { (MiniGameType.BloodCastle, "castle"), (MiniGameType.DevilSquare, "square") })
            {
                // The last one of Season 6 and 9 is for master levels and has no band.
                var games = configuration.MiniGameDefinitions
                    .Where(m => m.Type == type && (classic ? m.IsActive : !m.RequiresMasterClass))
                    .OrderBy(m => m.GameLevel).ToList();
                var suffix = classic ? "Classic" : string.Empty;
                Assert.That(Bands(header, name + suffix), Is.EqualTo(games.Select(g => ((int)g.MinimumCharacterLevel, (int)g.MaximumCharacterLevel))), name);
                Assert.That(Bands(header, name + "Higher" + suffix), Is.EqualTo(games.Select(g => ((int)g.MinimumSpecialCharacterLevel, (int)g.MaximumSpecialCharacterLevel))), name + " higher");
            }
        });
    }

    private static List<(int, int)> Bands(string header, string name)
    {
        var line = Regex.Match(header, $@"LevelBand {name}\[\] = \{{(.*)\}};").Groups[1].Value;
        return Regex.Matches(line, @"\{(\d+), (\d+)\}").Select(m => (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value))).ToList();
    }

    private static string FindRepository()
    {
        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "client", "src", "source")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new DirectoryNotFoundException("The repository's client folder wasn't found.");
    }
}
