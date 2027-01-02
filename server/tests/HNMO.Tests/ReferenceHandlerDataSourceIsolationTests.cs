// <copyright file="ReferenceHandlerDataSourceIsolationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using Microsoft.Extensions.Logging.Abstractions;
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
        var persistence = new InMemoryPersistenceContextProvider();
        using (var seed = persistence.CreateNewContext())
        {
            var cfg = seed.CreateNew<GameConfiguration>();
            cfg.ExperienceRate = 1.0f;
            await seed.SaveChangesAsync().ConfigureAwait(false);
        }

        var adminSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, persistence);
        var refHandlerSource = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, persistence);

        var adminConfig = await adminSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(false);
        var refConfig = await refHandlerSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(false);

        Assert.That(refConfig, Is.Not.SameAs(adminConfig));

        // Open unsaved edit in the admin panel's data source.
        adminConfig.ExperienceRate = 77.0f;
        Assert.That(refConfig.ExperienceRate, Is.EqualTo(1.0f), "Reference handler source must not see unsaved admin panel edits.");

        // Force discard on the reference handler's source (as LoadPlugInConfigurationsAsync does).
        await refHandlerSource.ForceDiscardChangesAsync().ConfigureAwait(false);
        var refConfigAfter = await refHandlerSource.GetOwnerAsync(Guid.Empty).ConfigureAwait(false);

        Assert.Multiple(() =>
        {
            Assert.That(adminConfig.ExperienceRate, Is.EqualTo(77.0f), "Admin panel's open edit must survive reference handler reload.");
            Assert.That(refConfigAfter.ExperienceRate, Is.EqualTo(1.0f), "Reference handler reload must keep reading committed DB state.");
        });
    }
}
