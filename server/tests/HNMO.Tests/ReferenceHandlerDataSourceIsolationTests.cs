// <copyright file="ReferenceHandlerDataSourceIsolationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Threading;
using HNMO.DataModel.Configuration;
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
}
