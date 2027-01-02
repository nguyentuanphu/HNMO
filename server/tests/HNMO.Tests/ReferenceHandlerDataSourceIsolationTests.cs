// <copyright file="ReferenceHandlerDataSourceIsolationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Verifies that the dedicated <see cref="GameConfigurationDataSource"/> used by <c>ByDataSourceReferenceHandler</c>
/// stays strictly isolated from the admin panel's <see cref="GameConfigurationDataSource"/>.
/// </summary>
[TestFixture]
public sealed class ReferenceHandlerDataSourceIsolationTests
{
    [Test]
    public async ValueTask DiscardOnReferenceHandlerSource_DoesNotTouchAdminPanelOpenChangesAsync()
    {
        var committedExperienceRate = 1.0f;
        var provider = new Mock<IPersistenceContextProvider>();
        provider.Setup(p => p.CreateNewContext()).Returns(() =>
        {
            var cfg = new GameConfiguration { ExperienceRate = committedExperienceRate };
            var ctx = new Mock<IContext>();
            ctx.Setup(c => c.GetAsync<GameConfiguration>(It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => new[] { cfg });
            ctx.Setup(c => c.HasChanges).Returns(true);
            return ctx.Object;
        });

        var adminSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, provider.Object);
        var refHandlerSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, provider.Object);

        var adminConfig = (GameConfiguration)await adminSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(false);
        var refConfig = (GameConfiguration)await refHandlerSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(false);

        Assert.That(refConfig, Is.Not.SameAs(adminConfig));

        // Open unsaved edit in the admin panel's data source.
        adminConfig.ExperienceRate = 77.0f;
        Assert.That(refConfig.ExperienceRate, Is.EqualTo(1.0f), "Reference handler source must not see unsaved admin panel edits.");

        // Force discard on the reference handler's source (as LoadPlugInConfigurationsAsync does).
        await refHandlerSource.ForceDiscardChangesAsync().ConfigureAwait(false);
        var refConfigAfter = (GameConfiguration)await refHandlerSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(adminConfig.ExperienceRate, Is.EqualTo(77.0f), "Admin panel's open edit must survive reference handler reload.");
            Assert.That(refConfigAfter.ExperienceRate, Is.EqualTo(1.0f), "Reference handler reload must keep reading committed DB state.");
            Assert.That(refConfigAfter, Is.Not.SameAs(adminConfig), "Reloaded reference handler config must remain a separate instance.");
            Assert.That(refConfigAfter, Is.Not.SameAs(refConfig), "ForceDiscardChangesAsync must create a fresh context and graph.");
        });
    }

    [Test]
    public async ValueTask RuntimeAddedItemMonsterAndMap_FoundByIdViaReferenceResolverAsync()
    {
        var itemId = Guid.NewGuid();
        var monsterId = Guid.NewGuid();
        var mapId = Guid.NewGuid();

        var newItem = new HNMO.Persistence.BasicModel.ItemDefinition { Id = itemId, Group = 14, Number = 99, Name = "Runtime Gem" };
        var newMonster = new HNMO.Persistence.BasicModel.MonsterDefinition { Id = monsterId, Number = 999, Designation = "Runtime Boss" };
        var newMap = new HNMO.Persistence.BasicModel.GameMapDefinition { Id = mapId, Number = 99, Name = "Runtime Map" };

        var committedConfig = new HNMO.Persistence.BasicModel.GameConfiguration();
        var provider = new Mock<IPersistenceContextProvider>();
        provider.Setup(p => p.CreateNewContext()).Returns(() =>
        {
            var cfg = committedConfig;
            var ctx = new Mock<IContext>();
            ctx.Setup(c => c.GetAsync<GameConfiguration>(It.IsAny<CancellationToken>()))
                .ReturnsAsync(() => new[] { cfg });
            return ctx.Object;
        });

        var refHandlerSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, provider.Object);
        var resolver = new ByDataSourceReferenceHandler(refHandlerSource).CreateResolver();
        await refHandlerSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(false);

        // Prime SubObjects dictionary before the new objects exist.
        Assert.Multiple(() =>
        {
            Assert.That(refHandlerSource.Get(itemId), Is.Null);
            Assert.That(refHandlerSource.Get(monsterId), Is.Null);
            Assert.That(refHandlerSource.Get(mapId), Is.Null);
        });

        // Simulate item, monster, and map added to the database while the server runs.
        var updated = new HNMO.Persistence.BasicModel.GameConfiguration();
        updated.Items.Add(newItem);
        updated.Monsters.Add(newMonster);
        updated.Maps.Add(newMap);
        committedConfig = updated;

        // After invalidation + reload (e.g. ForceDiscardChangesAsync in LoadPlugInConfigurationsAsync),
        // the shared reference handler data source must find all three by ID.
        await refHandlerSource.ForceDiscardChangesAsync().ConfigureAwait(false);
        await refHandlerSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(refHandlerSource.Get(itemId), Is.SameAs(newItem));
            Assert.That(refHandlerSource.Get(monsterId), Is.SameAs(newMonster));
            Assert.That(refHandlerSource.Get(mapId), Is.SameAs(newMap));
            Assert.That(resolver.ResolveReference(itemId.ToString()), Is.SameAs(newItem));
            Assert.That(resolver.ResolveReference(monsterId.ToString()), Is.SameAs(newMonster));
            Assert.That(resolver.ResolveReference(mapId.ToString()), Is.SameAs(newMap));
        });
    }
}
