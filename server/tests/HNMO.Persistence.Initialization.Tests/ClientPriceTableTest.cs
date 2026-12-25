// <copyright file="ClientPriceTableTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Globalization;
using System.IO;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Keeps the table of the server's item prices current which the web and the desktop client test their own prices with
/// (<c>client/tests/data/server_item_prices.csv</c>), so that a price which is changed on one side only fails a test.
/// </summary>
[TestFixture]
internal class ClientPriceTableTest
{
    private const string UpdateVariable = "HNMO_UPDATE_PRICE_TABLE";

    /// <summary>
    /// Tests that the table holds the prices of today's data. Run it with the environment variable
    /// <c>HNMO_UPDATE_PRICE_TABLE=1</c> to write the table anew after a price was changed on purpose.
    /// </summary>
    [Test]
    public async Task TheTableOfTheClientsHoldsTheServersPrices()
    {
        var contextProvider = new InMemoryPersistenceContextProvider();
        await new VersionSeasonSix.DataInitialization(contextProvider, new NullLoggerFactory()).CreateInitialDataAsync(1, true).ConfigureAwait(false);
        using var context = contextProvider.CreateNewContext();
        var gameConfiguration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();

        var table = string.Join('\n', CreateLines(gameConfiguration)) + "\n";
        var path = FindTable();
        if (Environment.GetEnvironmentVariable(UpdateVariable) == "1")
        {
            await File.WriteAllTextAsync(path, table).ConfigureAwait(false);
        }

        var written = (await File.ReadAllTextAsync(path).ConfigureAwait(false)).ReplaceLineEndings("\n");
        Assert.That(written, Is.EqualTo(table), $"The prices changed; write the table anew with {UpdateVariable}=1 and correct the clients.");
    }

    /// <summary>
    /// Creates a line for each level of each item, and for three levels of those with the automatic price of the equipment.
    /// </summary>
    private static IEnumerable<string> CreateLines(GameConfiguration gameConfiguration)
    {
        yield return "group,number,level,durability,buying,selling";
        var calculator = new ItemPriceCalculator();
        var items = gameConfiguration.Items
            .Where(item => !item.IsTrainablePet())
            .OrderBy(item => item.Group)
            .ThenBy(item => item.Number);
        foreach (var definition in items)
        {
            for (byte level = 0; level <= definition.MaximumItemLevel; level++)
            {
                if (definition.PriceDefinition is null && level is not (0 or 9 or 15))
                {
                    continue; // All of them have the same formula: three levels are enough.
                }

                var item = new BasicModel.Item { Definition = definition, Level = level };
                var durability = item.GetMaximumDurabilityOfOnePiece();
                item.Durability = durability;
                yield return string.Create(
                    CultureInfo.InvariantCulture,
                    $"{definition.Group},{definition.Number},{level},{durability},{calculator.CalculateFinalBuyingPrice(item)},{(definition.IsSellableToNpc ? calculator.CalculateSellingPrice(item, durability) : "-")}");
            }
        }
    }

    private static string FindTable()
    {
        for (var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); directory is not null; directory = directory.Parent)
        {
            var folder = Path.Combine(directory.FullName, "client", "tests", "data");
            if (Directory.Exists(folder))
            {
                return Path.Combine(folder, "server_item_prices.csv");
            }
        }

        throw new DirectoryNotFoundException("The folder of the clients' test data wasn't found above the test directory.");
    }
}
