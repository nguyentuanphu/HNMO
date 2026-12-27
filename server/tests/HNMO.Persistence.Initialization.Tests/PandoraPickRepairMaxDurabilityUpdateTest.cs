// <copyright file="PandoraPickRepairMaxDurabilityUpdateTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns.S6Events;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Updates;
using HNMO.PlugIns;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// Unit tests for <see cref="PandoraPickRepairMaxDurabilityUpdatePlugInBase"/> across Season 6 (Season 6.3, Season 9, Arena)
/// and Classic 0.97d data.
/// </summary>
[TestFixture]
internal sealed class PandoraPickRepairMaxDurabilityUpdateTest
{
    /// <summary>
    /// Verifies new databases default to 255, existing databases with saved 120 are raised to 255,
    /// custom values chosen by the host are left untouched, and malformed/empty configurations do not fail.
    /// </summary>
    /// <param name="isClassic">Whether to test Classic 0.97d data; otherwise Season 6 / Season 9 / Arena data.</param>
    [TestCase(false)]
    [TestCase(true)]
    public async Task NewDatabaseDefaultsTo255_AndUpdateRaisesSaved120WithoutTouchingCustomValuesAsync(bool isClassic)
    {
        var provider = new InMemoryPersistenceContextProvider();
        DataInitializationBase initialization = isClassic
            ? new Version097d.DataInitialization(provider, new NullLoggerFactory())
            : new VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory());
        await initialization.CreateInitialDataAsync(1, false).ConfigureAwait(false);

        using var context = provider.CreateNewContext();
        var gameConfiguration = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
        var plugIn = gameConfiguration.PlugInConfigurations.Single(c => c.TypeId == typeof(S6EventsPlugIn).GUID);
        UpdatePlugInBase update = isClassic
            ? new PandoraPickRepairMaxDurabilityUpdatePlugIn097d()
            : new PandoraPickRepairMaxDurabilityUpdatePlugInSeason6();

        Assert.Multiple(() =>
        {
            Assert.That(update.DataInitializationKey, Is.EqualTo(initialization.Key));
            Assert.That(update.IsMandatory, Is.True);
            Assert.That(update.Version, Is.EqualTo(1));
            Assert.That(update.CreatedAt, Is.LessThanOrEqualTo(DateTime.UtcNow.AddDays(1)));
            Assert.That(update.Name, Is.Not.Empty);
            Assert.That(update.Description, Is.Not.Empty);
        });

        // Fresh database defaults to 255 (both S6/S9/Arena and Classic).
        var handler = new ByDataSourceReferenceHandler(new GameConfigurationDataSource(new NullLogger<GameConfigurationDataSource>(), provider));
        var fresh = plugIn.GetConfiguration<S6EventsConfiguration>(handler)!;
        Assert.That(fresh.MiningRepairMaxDurability, Is.EqualTo(255));

        // Pandora Pick definition in both data sets also has 255 durability.
        var pickDef = gameConfiguration.Items.SingleOrDefault(item => item is { Group: 0, Number: 41 });
        Assert.That(pickDef, Is.Not.Null);
        Assert.That(pickDef!.Durability, Is.EqualTo(255));

        // Existing database with old default 120 saved (and other host settings + reference markers): raised to 255.
        plugIn.SetConfiguration(
            new S6EventsConfiguration
            {
                Enabled = true,
                MiningEnabled = true,
                MiningChanceDenominator = 500_000,
                MiningRepairMaxDurability = 120,
            },
            handler);
        Assert.That(plugIn.CustomConfiguration, Does.Contain("\"$id\""));

        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

        var migrated = plugIn.GetConfiguration<S6EventsConfiguration>(handler)!;
        Assert.Multiple(() =>
        {
            Assert.That(migrated.MiningRepairMaxDurability, Is.EqualTo(255));
            Assert.That(migrated.Enabled, Is.True);
            Assert.That(migrated.MiningEnabled, Is.True);
            Assert.That(migrated.MiningChanceDenominator, Is.EqualTo(500_000));
            Assert.That(migrated.CherryBlossomTiers, Has.Count.EqualTo(3));
            Assert.That(plugIn.CustomConfiguration, Does.Contain("\"$id\""));
        });

        // Second run is idempotent.
        await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
        Assert.That(plugIn.GetConfiguration<S6EventsConfiguration>(handler)!.MiningRepairMaxDurability, Is.EqualTo(255));

        // Host-customized values (anything other than 120) must be preserved unchanged.
        foreach (var customCap in new[] { 1, 80, 119, 121, 180, 254, 255 })
        {
            plugIn.SetConfiguration(
                new S6EventsConfiguration
                {
                    Enabled = true,
                    MiningEnabled = true,
                    MiningRepairMaxDurability = customCap,
                },
                handler);

            await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);

            var after = plugIn.GetConfiguration<S6EventsConfiguration>(handler)!;
            Assert.That(after.MiningRepairMaxDurability, Is.EqualTo(customCap), $"Custom cap {customCap} must not be overwritten.");
        }

        // Empty, missing-property, or invalid JSON configurations do not throw and stay untouched.
        foreach (var edgePayload in new string?[] { null, string.Empty, "{}", "not-json", "[]", "{\"MiningRepairMaxDurability\":\"120\"}" })
        {
            plugIn.CustomConfiguration = edgePayload;
            await update.ApplyUpdateAsync(context, gameConfiguration).ConfigureAwait(false);
            Assert.That(plugIn.CustomConfiguration, Is.EqualTo(edgePayload));
        }
    }

    /// <summary>Verifies update plug-in discovery registers both the Season 6/9/Arena update and its Classic twin.</summary>
    [Test]
    public void UpdatePlugInDiscoveryIncludesBothSeason6AndClassicTwins()
    {
        _ = typeof(UpdatePlugInBase);
        var manager = new PlugInManager(null, new NullLoggerFactory(), null, null);
        manager.DiscoverAndRegisterPlugInsOf<IConfigurationUpdatePlugIn>();
        var provider = manager.GetStrategyProvider<Guid, IConfigurationUpdatePlugIn>()!;

        var s6Key = typeof(PandoraPickRepairMaxDurabilityUpdatePlugInSeason6).GUID;
        var classicKey = typeof(PandoraPickRepairMaxDurabilityUpdatePlugIn097d).GUID;

        Assert.Multiple(() =>
        {
            Assert.That(provider[s6Key], Is.TypeOf<PandoraPickRepairMaxDurabilityUpdatePlugInSeason6>());
            Assert.That(provider[classicKey], Is.TypeOf<PandoraPickRepairMaxDurabilityUpdatePlugIn097d>());
        });
    }
}
