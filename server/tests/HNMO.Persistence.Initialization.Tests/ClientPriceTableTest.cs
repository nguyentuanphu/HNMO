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
using HNMO.GameLogic.PlugIns.ItemStacks;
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

        await CompareAsync("server_item_prices.csv", CreateLines(gameConfiguration)).ConfigureAwait(false);
        await CompareAsync("server_item_worn_prices.csv", CreateWornLines(gameConfiguration)).ConfigureAwait(false);
        ItemStackRules.Configure(new ItemStackConfiguration());
        try
        {
            await CompareAsync("server_item_option_prices.csv", CreateOptionLines(gameConfiguration)).ConfigureAwait(false);
        }
        finally
        {
            ItemStackRules.Configure(null);
        }
    }

    private static async Task CompareAsync(string fileName, IEnumerable<string> lines)
    {
        var table = string.Join('\n', lines) + "\n";
        var path = Path.Combine(FindFolder(), fileName);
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

    /// <summary>
    /// Creates a line for each option which changes a price, alone on the item at +0 and +9 (the skill, the luck, each excellent option
    /// or option of the wings by its bit, the option of the Jewel of Guardian), and for stacks of items which are one piece by their definition.
    /// </summary>
    private static IEnumerable<string> CreateOptionLines(GameConfiguration gameConfiguration)
    {
        yield return "group,number,level,durability,skill,luck,bits,guardian,buying,selling";
        var items = gameConfiguration.Items
            .Where(item => !item.IsTrainablePet() && item.IsSellableToNpc)
            .OrderBy(item => item.Group)
            .ThenBy(item => item.Number);
        foreach (var definition in items)
        {
            if (definition.ItemSlot is null)
            {
                if (definition.Durability <= 1 && ItemStackRules.KindOf(definition.Group, definition.Number) is not null)
                {
                    foreach (var pieces in new byte[] { 2, 10, 255 })
                    {
                        yield return CreateLine(new BasicModel.Item { Definition = definition, Durability = pieces }, 0);
                    }
                }

                continue;
            }

            foreach (var level in new byte[] { 0, 9 }.Where(level => level <= definition.MaximumItemLevel))
            {
                if (definition.Skill is not null)
                {
                    yield return CreateLine(new BasicModel.Item { Definition = definition, Level = level, HasSkill = true }, 0);
                }

                foreach (var option in definition.PossibleItemOptions.SelectMany(o => o.PossibleOptions).Where(o => o.OptionType is not null).OrderBy(o => o.OptionType!.GetId()).ThenBy(o => o.Number))
                {
                    var isBit = option.OptionType == ItemOptionTypes.Excellent || option.OptionType == ItemOptionTypes.Wing;
                    if (!isBit && option.OptionType != ItemOptionTypes.Luck && option.OptionType != ItemOptionTypes.GuardianOption)
                    {
                        continue;
                    }

                    var item = new BasicModel.Item { Definition = definition, Level = level };
                    item.ItemOptions.Add(new BasicModel.ItemOptionLink { ItemOption = option, Level = 1 });
                    yield return CreateLine(item, isBit ? 1 << (option.Number - 1) : 0);
                }
            }
        }
    }

    /// <summary>
    /// Creates lines for each item which can be worn, half worn out and with a durability of 1; also with its first excellent option,
    /// because that raises the full durability.
    /// </summary>
    private static IEnumerable<string> CreateWornLines(GameConfiguration gameConfiguration)
    {
        yield return "group,number,level,durability,skill,luck,bits,guardian,buying,selling";
        var items = gameConfiguration.Items
            .Where(item => !item.IsTrainablePet() && item.IsSellableToNpc && item.ItemSlot is not null)
            .OrderBy(item => item.Group)
            .ThenBy(item => item.Number);
        foreach (var definition in items)
        {
            var excellent = definition.PossibleItemOptions.SelectMany(o => o.PossibleOptions).FirstOrDefault(o => o.OptionType == ItemOptionTypes.Excellent && o.Number == 1);
            foreach (var level in new byte[] { 0, 9 }.Where(level => level <= definition.MaximumItemLevel))
            {
                foreach (var isExcellent in new[] { false, true }.Where(isExcellent => !isExcellent || excellent is not null))
                {
                    var item = new BasicModel.Item { Definition = definition, Level = level };
                    if (isExcellent)
                    {
                        item.ItemOptions.Add(new BasicModel.ItemOptionLink { ItemOption = excellent, Level = 1 });
                    }

                    var half = (byte)(item.GetMaximumDurabilityOfOnePiece() / 2);
                    foreach (var durability in new byte[] { 1, half }.Where(durability => durability > 0).Distinct())
                    {
                        item.Durability = durability;
                        yield return CreateLine(item, isExcellent ? 1 : 0);
                    }
                }
            }
        }
    }

    private static string CreateLine(BasicModel.Item item, int bits)
    {
        var calculator = new ItemPriceCalculator();
        if (item.Durability == 0)
        {
            item.Durability = item.GetMaximumDurabilityOfOnePiece();
        }

        bool Has(ItemOptionType type) => item.ItemOptions.Any(o => o.ItemOption?.OptionType == type);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{item.Definition!.Group},{item.Definition.Number},{item.Level},{item.Durability},{(item.HasSkill ? 1 : 0)},{(Has(ItemOptionTypes.Luck) ? 1 : 0)},{bits},{(Has(ItemOptionTypes.GuardianOption) ? 1 : 0)},{calculator.CalculateFinalBuyingPrice(item)},{calculator.CalculateSellingPrice(item, (byte)item.Durability)}");
    }

    private static string FindFolder()
    {
        for (var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); directory is not null; directory = directory.Parent)
        {
            var folder = Path.Combine(directory.FullName, "client", "tests", "data");
            if (Directory.Exists(folder))
            {
                return folder;
            }
        }

        throw new DirectoryNotFoundException("The folder of the clients' test data wasn't found above the test directory.");
    }
}
