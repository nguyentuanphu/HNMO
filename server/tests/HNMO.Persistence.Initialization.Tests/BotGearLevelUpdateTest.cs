// <copyright file="BotGearLevelUpdateTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Bots;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;

/// <summary>Tests the update of the highest level of the items which bots wear.</summary>
[TestFixture]
internal class BotGearLevelUpdateTest
{
    /// <summary>The former default becomes the new one, a level of the host and all other settings stay.</summary>
    /// <param name="classic">Whether it's a Classic database.</param>
    /// <returns>A task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task FormerDefaultBecomesFifteenAsync(bool classic)
    {
        var provider = new InMemoryPersistenceContextProvider();
        DataInitializationBase initialization = classic
            ? new Version097d.DataInitialization(provider, new NullLoggerFactory())
            : new VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory());
        await initialization.CreateInitialDataAsync(1, true).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var configuration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        var plugIn = configuration.PlugInConfigurations.Single(c => c.TypeId == typeof(BotFeaturePlugIn).GUID);
        Assert.That((int?)JsonNode.Parse(plugIn.CustomConfiguration!)!["MaxWearItemLevel"], Is.EqualTo(15), "new database");

        UpdatePlugInBase update = classic ? new BotGearLevelUpdatePlugInClassic() : new BotGearLevelUpdatePlugIn();
        Assert.That(update.DataInitializationKey, Is.EqualTo(classic ? Version097d.DataInitialization.Id : VersionSeasonSix.DataInitialization.Id));
        foreach (var (saved, expected) in new[] { (9, 15), (7, 7), (0, 0), (13, 13) })
        {
            plugIn.CustomConfiguration = $$$"""{"$id":"1","Enabled":true,"MaxWearItemLevel":{{{saved}}},"NumberOfAccounts":33,"MapsForbiddenForBots":{"$id":"2","$values":[]}}""";
            await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
            await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
            var settings = JsonNode.Parse(plugIn.CustomConfiguration)!;
            Assert.That((int?)settings["MaxWearItemLevel"], Is.EqualTo(expected));
            Assert.That((int?)settings["NumberOfAccounts"], Is.EqualTo(33));
            Assert.That(settings["MapsForbiddenForBots"]!["$values"], Is.Not.Null);
        }

        plugIn.CustomConfiguration = null;
        await update.ApplyUpdateAsync(context, configuration).ConfigureAwait(false);
        Assert.That(plugIn.CustomConfiguration, Is.Null);
    }
}
