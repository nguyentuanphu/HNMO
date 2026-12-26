// <copyright file="SeasonNineWingValuesTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using System.Text.Json;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.Persistence;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// The four Season 9 wings between the second and the third wings have a damage increase and an absorption of their own,
/// and the clients show the same numbers.
/// </summary>
[TestFixture]
public class SeasonNineWingValuesTest
{
    /// <summary>The values at +0 and +15, on the server and in the item files which both clients read.</summary>
    /// <param name="number">The number of the wing.</param>
    /// <param name="increase">The damage increase in percent at +0.</param>
    /// <param name="absorption">The absorption in percent at +0.</param>
    /// <returns>A task.</returns>
    [TestCase(262, 21, 13)]
    [TestCase(263, 33, 30)]
    [TestCase(264, 35, 29)]
    [TestCase(265, 35, 29)]
    public async Task ServerAndClientsUseTheSameValuesAsync(int number, int increase, int absorption)
    {
        var (context, configuration) = await CreateDataAsync().ConfigureAwait(false);
        using var disposable = context;
        await UpdateAsync(context, configuration, true).ConfigureAwait(false);
        await UpdateAsync(context, configuration, true).ConfigureAwait(false);

        var wing = Wing(configuration, number);
        Assert.That(Percent(wing, Stats.AttackDamageIncrease, 0), Is.EqualTo(increase));
        Assert.That(Percent(wing, Stats.AttackDamageIncrease, 15), Is.EqualTo(increase + 15));
        Assert.That(Percent(wing, Stats.DamageReceiveDecrement, 0), Is.EqualTo(absorption));
        Assert.That(Percent(wing, Stats.DamageReceiveDecrement, 15), Is.EqualTo(absorption + 30));

        Assert.That(ClientTable(number, "@damageIncrease"), Is.EqualTo((increase, 1)));
        Assert.That(ClientTable(number, "@damageAbsorb"), Is.EqualTo((absorption, 2)));
    }

    /// <summary>The other wings, a value which the host changed, and the other seasons stay as they are.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task OtherValuesStayAsync()
    {
        var (context, configuration) = await CreateDataAsync().ConfigureAwait(false);
        using var disposable = context;
        var changed = Wing(configuration, 263).BasePowerUpAttributes.Single(p => p.TargetAttribute == Stats.AttackDamageIncrease);
        changed.BaseValue = 1.5f;
        var before = Snapshot(configuration);

        await UpdateAsync(context, configuration, false).ConfigureAwait(false);
        Assert.That(Snapshot(configuration), Is.EqualTo(before));

        await UpdateAsync(context, configuration, true).ConfigureAwait(false);
        Assert.That(Snapshot(configuration).Except(before).Select(value => value.Number).Distinct(), Is.EquivalentTo(new[] { 262, 263, 264, 265 }));
        Assert.That(changed.BaseValue, Is.EqualTo(1.5f));
    }

    private static async Task<(IContext Context, GameConfiguration Configuration)> CreateDataAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(1, false).ConfigureAwait(false);
        var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        return (context, configuration);
    }

    private static ValueTask UpdateAsync(IContext context, GameConfiguration configuration, bool isSeasonNine)
        => new SeasonNineWingValuesUpdatePlugIn(() => isSeasonNine).ApplyUpdateAsync(context, configuration);

    private static ItemDefinition Wing(GameConfiguration configuration, int number) => configuration.Items.Single(item => item.Group == 12 && item.Number == number);

    private static List<(int Number, string Attribute, float Value)> Snapshot(GameConfiguration configuration)
        => configuration.Items.Where(item => item.Group == 12)
            .SelectMany(item => item.BasePowerUpAttributes.Select(p => ((int)item.Number, p.TargetAttribute!.Id.ToString(), p.BaseValue)))
            .Order()
            .ToList();

    private static int Percent(ItemDefinition wing, AttributeDefinition attribute, int level)
    {
        var powerUp = wing.BasePowerUpAttributes.Single(p => p.TargetAttribute == attribute);
        var bonus = powerUp.BonusPerLevelTable!.BonusPerLevel.SingleOrDefault(b => b.Level == level)?.AdditionalValue ?? 0;
        return (int)MathF.Round(MathF.Abs(powerUp.BaseValue + bonus - 1) * 100);
    }

    private static (int Value, int PerLevel) ClientTable(int number, string text)
    {
        using var items = JsonDocument.Parse(File.ReadAllText(ClientFile("Group12_Wing.json")));
        using var stats = JsonDocument.Parse(File.ReadAllText(ClientFile(Path.Combine("Stats", "ItemStats.json"))));
        var name = items.RootElement.GetProperty("items").EnumerateArray()
            .Single(item => item.GetProperty("number").GetInt32() == number)
            .GetProperty("description").EnumerateArray()
            .Single(line => line.GetProperty("text").GetString() == text)
            .GetProperty("values").GetProperty("percent").GetString()!["table:".Length..];
        var table = stats.RootElement.GetProperty("tables").EnumerateArray().Single(entry => entry.GetProperty("name").GetString() == name);
        return (table.GetProperty("values").GetInt32(), table.GetProperty("perLevel").GetInt32());
    }

    private static string ClientFile(string name)
    {
        var folder = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, "client", "src", "bin")))
        {
            folder = folder.Parent;
        }

        return Path.Combine(folder!.FullName, "client", "src", "bin", "Data", "Items", name);
    }
}
