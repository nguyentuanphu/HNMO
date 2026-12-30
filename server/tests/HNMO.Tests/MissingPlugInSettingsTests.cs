// <copyright file="MissingPlugInSettingsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using Microsoft.Extensions.Logging.Abstractions;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CastleSiege;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence;
using HNMO.Persistence.Initialization;
using HNMO.Persistence.Initialization.Updates.SeasonNine;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Startup;
using Moq;

/// <summary>
/// Tests of <see cref="MissingPlugInSettings"/>: the first start after an update which adds settings to a plug-in.
/// </summary>
[TestFixture]
public class MissingPlugInSettingsTests
{
    /// <summary>
    /// The game configuration comes from a complete context, because the one for plug-in settings doesn't know the maps.
    /// </summary>
    [Test]
    public void APlugInWhichNewlyHasSettingsGetsItsDefaults()
    {
        var known = new PlugInConfiguration { TypeId = typeof(CastleSiegePlugIn).GUID };
        var changedByHost = new PlugInConfiguration { TypeId = Guid.NewGuid(), CustomConfiguration = "{\"a\":1}" };
        var withoutSettings = new PlugInConfiguration { TypeId = Guid.NewGuid() };
        var gameConfiguration = new Mock<GameConfiguration>().Object;
        var settingsContext = new Mock<IContext>();
        settingsContext.Setup(c => c.GetAsync<GameConfiguration>(It.IsAny<CancellationToken>())).Throws(new InvalidOperationException("This context doesn't know the maps."));
        settingsContext.Setup(c => c.SaveChangesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var completeContext = new Mock<IContext>();
        completeContext.Setup(c => c.GetAsync<GameConfiguration>(It.IsAny<CancellationToken>())).ReturnsAsync([gameConfiguration]);
        var provider = new Mock<IPersistenceContextProvider>();
        provider.Setup(p => p.CreateNewContext()).Returns(completeContext.Object);
        var types = new Dictionary<Guid, Type> { [known.TypeId] = typeof(CastleSiegePlugIn), [changedByHost.TypeId] = typeof(object) };

        MissingPlugInSettings.Fill([known, changedByHost, withoutSettings], types, settingsContext.Object, provider.Object, (type, config, game) =>
        {
            Assert.That(type, Is.EqualTo(typeof(CastleSiegePlugIn)));
            Assert.That(game, Is.SameAs(gameConfiguration));
            config.CustomConfiguration = "{}";
        });

        Assert.That(known.CustomConfiguration, Is.EqualTo("{}"));
        Assert.That(changedByHost.CustomConfiguration, Is.EqualTo("{\"a\":1}"), "What the host set stays.");
        Assert.That(withoutSettings.CustomConfiguration, Is.Null.Or.Empty);
        settingsContext.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        completeContext.Verify(c => c.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>Without empty settings, nothing is loaded and nothing is saved.</summary>
    [Test]
    public void NothingIsLoadedWhenNoSettingsAreMissing()
    {
        var provider = new Mock<IPersistenceContextProvider>(MockBehavior.Strict);
        MissingPlugInSettings.Fill([new PlugInConfiguration { TypeId = Guid.NewGuid() }], new Dictionary<Guid, Type>(), new Mock<IContext>(MockBehavior.Strict).Object, provider.Object, (_, _, _) => Assert.Fail("No defaults are needed."));
    }

    /// <summary>
    /// An NPC which gets its settings at the start of the server, before anything loaded the data source, answers: its settings name the NPC.
    /// </summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AnNpcGetsItsSettingsBeforeTheDataSourceIsLoadedAsync()
    {
        var provider = new InMemoryPersistenceContextProvider();
        await new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory()).CreateInitialDataAsync(0, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var game = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        var npcPlugIns = typeof(NpcTalkPlugInBase).Assembly.GetTypes().Where(t => !t.IsAbstract && t.IsAssignableTo(typeof(NpcTalkPlugInBase))).ToList();

        Assert.That(npcPlugIns, Is.Not.Empty);
        foreach (var type in npcPlugIns)
        {
            var dataSource = new GameConfigurationDataSource(new NullLogger<GameConfigurationDataSource>(), provider);
            var referenceHandler = new ByDataSourceReferenceHandler(dataSource);
            var row = new PlugInConfiguration { TypeId = type.GUID };

            MissingPlugInSettings.SetDefault(type, row, game, referenceHandler);

            var expected = ((NpcTalkPlugInBase)Activator.CreateInstance(type)!).DefaultNpcNumber;
            Assert.That(row.GetConfiguration<NpcTalkPlugInConfiguration>(referenceHandler)?.Npc?.Number, Is.EqualTo(expected), type.Name);
        }
    }

    /// <summary>
    /// Every plug-in with default settings gets them in every season, when its row in the database is empty, and can read them again.
    /// </summary>
    /// <param name="season">The season.</param>
    /// <returns>The task.</returns>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public async Task EveryPlugInWithDefaultsStartsWithAnEmptyRowAsync(string season)
    {
        _ = typeof(HNMO.GameServer.GameServer).Assembly; // loads it, so that its plug-ins are found
        var provider = new InMemoryPersistenceContextProvider();
        DataInitializationBase initialization = season == "classic"
            ? new HNMO.Persistence.Initialization.Version097d.DataInitialization(provider, new NullLoggerFactory())
            : new HNMO.Persistence.Initialization.VersionSeasonSix.DataInitialization(provider, new NullLoggerFactory());
        await initialization.CreateInitialDataAsync(0, false).ConfigureAwait(false);
        using var context = provider.CreateNewContext();
        var game = (await context.GetAsync<GameConfiguration>().ConfigureAwait(false)).First();
        if (season == "s9")
        {
            await new SeasonNineOnlyItemsUpdatePlugIn(() => true).ApplyUpdateAsync(context, game).ConfigureAwait(false);
        }

        var dataSource = new GameConfigurationDataSource(new NullLogger<GameConfigurationDataSource>(), provider);
        await dataSource.GetOwnerAsync(game.GetId()).ConfigureAwait(false);
        var referenceHandler = new ByDataSourceReferenceHandler(dataSource);
        var manager = new PlugInManager(null, new NullLoggerFactory(), null, referenceHandler);
        manager.DiscoverAndRegisterPlugIns();
        var types = manager.KnownPlugInTypes.Where(t => t.IsAssignableTo(typeof(ISupportDefaultCustomConfiguration))).ToDictionary(t => t.GUID);
        var rows = types.Keys.Select(id => new PlugInConfiguration { TypeId = id }).ToList();
        var failed = new List<string>();

        MissingPlugInSettings.Fill(rows, types, new Mock<IContext>().Object, provider, (type, row, configuration) =>
        {
            try
            {
                MissingPlugInSettings.SetDefault(type, row, configuration, referenceHandler);
                var settingsType = type.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(ISupportCustomConfiguration<>))?.GetGenericArguments()[0];
                if (settingsType is null || row.GetConfiguration(settingsType, referenceHandler) is null)
                {
                    failed.Add($"{type.Name}: its settings can't be read again");
                }
            }
            catch (Exception ex)
            {
                failed.Add($"{type.Name}: {ex.GetType().Name} {ex.Message}");
            }
        });

        TestContext.Out.WriteLine($"{season}: {rows.Count} plug-ins with default settings");
        Assert.That(rows, Has.Count.GreaterThan(100));
        Assert.That(failed, Is.Empty, string.Join(Environment.NewLine, failed));
        Assert.That(rows.Where(r => string.IsNullOrWhiteSpace(r.CustomConfiguration)), Is.Empty);
    }
}
