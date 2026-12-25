// <copyright file="AppleHealingUpdateTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.Persistence.Initialization.Updates;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;

/// <summary>
/// Tests that apples heal a percentage of the health in Season 6 (also Season 9 and Arena) and in Classic 0.97d.
/// </summary>
[TestFixture]
internal class AppleHealingUpdateTest
{
    /// <summary>
    /// Tests the settings of a new database, and that the update changes only the untouched former settings.
    /// </summary>
    /// <param name="isClassic">If set to <c>true</c>, the Classic 0.97d data is tested.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task ApplesHealTenPercentAsync(bool isClassic)
    {
        var provider = new InMemoryPersistenceContextProvider();
        DataInitializationBase initialization = isClassic
            ? new Version097d.DataInitialization(provider, new NullLoggerFactory())
            : new VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory());
        await initialization.CreateInitialDataAsync(1, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var gameConfiguration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var plugIn = gameConfiguration.PlugInConfigurations.Single(c => c.TypeId == typeof(AppleConsumeHandlerPlugIn).GUID);
        UpdatePlugInBase update = isClassic ? new AppleHealingUpdatePlugIn097d() : new AppleHealingUpdatePlugInSeason6();
        Assert.That(update.DataInitializationKey, Is.EqualTo(initialization.Key));

        // The saved settings contain reference ids, like the ones of an existing database.
        var handler = new ByDataSourceReferenceHandler(new GameConfigurationDataSource(new NullLogger<GameConfigurationDataSource>(), provider));
        var configuration = plugIn.GetConfiguration<RecoverConsumeHandlerConfiguration>(handler)!;
        Assert.That(configuration.TotalRecoverPercentage, Is.EqualTo(10));

        configuration.TotalRecoverPercentage = 0;
        plugIn.SetConfiguration(configuration, handler);
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        configuration = plugIn.GetConfiguration<RecoverConsumeHandlerConfiguration>(handler)!;
        Assert.That(configuration.TotalRecoverPercentage, Is.EqualTo(10));
        Assert.That(configuration.RecoverSteps, Has.Count.EqualTo(3));

        configuration.TotalRecoverPercentage = 0;
        configuration.AdditionalRecoverMinusCharacterLevel = 500;
        plugIn.SetConfiguration(configuration, handler);
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        Assert.That(plugIn.GetConfiguration<RecoverConsumeHandlerConfiguration>(handler)!.TotalRecoverPercentage, Is.Zero);
    }
}
