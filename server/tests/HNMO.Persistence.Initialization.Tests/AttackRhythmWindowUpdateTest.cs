// <copyright file="AttackRhythmWindowUpdateTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.AntiCheat;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// The saved earlier default of the attack rhythm check (12 attacks) becomes 60 once; what the host chose stays.
/// </summary>
[TestFixture]
internal class AttackRhythmWindowUpdateTest
{
    /// <summary>
    /// An existing database gets the update by itself at the start. A 12 which the host chooses later stays, also at the
    /// next start.
    /// </summary>
    /// <param name="isClassic">Whether it's a Classic 0.97d database; Season 6.3, Season 9 and Arena share the other one.</param>
    /// <returns>The task.</returns>
    [TestCase(false)]
    [TestCase(true)]
    public async Task EarlierDefaultIsRaisedOnlyOnceAsync(bool isClassic)
    {
        var provider = new InMemoryPersistenceContextProvider();
        DataInitializationBase initializer = isClassic
            ? new Version097d.DataInitialization(provider, new NullLoggerFactory())
            : new VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory());
        await initializer.CreateInitialDataAsync(1, true).ConfigureAwait(false);

        // As the version before this update saved it.
        using (var context = provider.CreateNewContext())
        {
            var plugIn = await GetPlugInAsync(context).ConfigureAwait(false);
            plugIn.CustomConfiguration = """{"Enabled":true,"MaxConnectionsPerIp":7,"BotLikeSampleWindow":12}""";
            var entry = (await context.GetAsync<ConfigurationUpdate>().ConfigureAwait(false)).Single(e => e.Key == CreateUpdate(isClassic).Key);
            await context.DeleteAsync(entry).ConfigureAwait(false);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        await StartAsync(provider, expectedUpdates: 1).ConfigureAwait(false);
        using (var context = provider.CreateNewContext())
        {
            var plugIn = await GetPlugInAsync(context).ConfigureAwait(false);
            var settings = plugIn.GetConfiguration<AntiCheatConfiguration>(null)!;
            Assert.That((settings.BotLikeSampleWindow, settings.Enabled, settings.MaxConnectionsPerIp), Is.EqualTo((60, true, 7)));

            settings.BotLikeSampleWindow = 12;
            plugIn.SetConfiguration(settings, null);
            await context.SaveChangesAsync().ConfigureAwait(false);
        }

        await StartAsync(provider, expectedUpdates: 0).ConfigureAwait(false);
        using (var context = provider.CreateNewContext())
        {
            var plugIn = await GetPlugInAsync(context).ConfigureAwait(false);
            Assert.That(plugIn.GetConfiguration<AntiCheatConfiguration>(null)!.BotLikeSampleWindow, Is.EqualTo(12));
        }

        static async Task<PlugInConfiguration> GetPlugInAsync(IContext context)
            => (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single().PlugInConfigurations.Single(c => c.TypeId == typeof(AntiCheatPlugIn).GUID);
    }

    /// <summary>The settings saved by the admin panel's editor (with "$id" markers) are raised too, and nothing else changes.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AdminPanelSaveIsRaisedAsync()
        => Assert.That(await ApplyAsync("""{"$id":"1","Enabled":true,"BotLikeSampleWindow":12,"BotLikeMaxJitterMs":4.5}""").ConfigureAwait(false), Is.EqualTo("""{"$id":"1","Enabled":true,"BotLikeSampleWindow":60,"BotLikeMaxJitterMs":4.5}"""));

    /// <summary>Another number, no saved number and settings which can't be read stay as they are, and nothing stops the start.</summary>
    /// <param name="saved">The saved settings.</param>
    /// <returns>The task.</returns>
    [TestCase("""{"Enabled":true,"BotLikeSampleWindow":20}""")]
    [TestCase("""{"Enabled": true}""")]
    [TestCase("""{"BotLikeSampleWindow":"12"}""")]
    [TestCase("""{"BotLikeSampleWindow":12,"BotLikeSampleWindow":12}""")]
    [TestCase("[12]")]
    [TestCase("not json")]
    [TestCase("")]
    [TestCase(null)]
    public async Task OtherSettingsStayAsync(string? saved)
        => Assert.That(await ApplyAsync(saved).ConfigureAwait(false), Is.EqualTo(saved));

    private static UpdatePlugInBase CreateUpdate(bool isClassic) => isClassic ? new AttackRhythmWindowUpdatePlugIn097d() : new AttackRhythmWindowUpdatePlugInSeason6();

    private static async Task<string?> ApplyAsync(string? saved)
    {
        var configuration = new HNMO.Persistence.BasicModel.GameConfiguration();
        var plugIn = new HNMO.Persistence.BasicModel.PlugInConfiguration { TypeId = typeof(AntiCheatPlugIn).GUID, IsActive = true, CustomConfiguration = saved };
        configuration.PlugInConfigurations.Add(plugIn);
        await new AttackRhythmWindowUpdatePlugInSeason6().ApplyUpdateAsync(new InMemoryPersistenceContextProvider().CreateNewContext(), configuration).ConfigureAwait(false);
        return plugIn.CustomConfiguration;
    }

    private static async Task StartAsync(IPersistenceContextProvider provider, int expectedUpdates)
    {
        var manager = new PlugInManager(null, new NullLoggerFactory(), null, null);
        manager.RegisterPlugInAtPlugInPoint<IConfigurationUpdatePlugIn>(new AttackRhythmWindowUpdatePlugInSeason6());
        manager.RegisterPlugInAtPlugInPoint<IConfigurationUpdatePlugIn>(new AttackRhythmWindowUpdatePlugIn097d());
        var service = new DataUpdateService(provider, manager);
        var updates = await service.DetermineMandatoryUpdatesAsync().ConfigureAwait(false);
        Assert.That(updates, Has.Count.EqualTo(expectedUpdates));
        if (updates.Count > 0)
        {
            await service.ApplyUpdatesAsync(updates, new Progress<(Guid CurrentUpdatingKey, bool IsCompleted)>()).ConfigureAwait(false);
        }
    }
}
