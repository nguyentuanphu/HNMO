// <copyright file="MissingPlugInSettingsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.CastleSiege;
using HNMO.Persistence;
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
}
