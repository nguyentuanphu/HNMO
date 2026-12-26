// <copyright file="ServerDisplayNameTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Collections.Generic;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>Verifies <see cref="ServerDisplayName"/> resolves server descriptions with season context instead of raw IDs.</summary>
[TestFixture]
public sealed class ServerDisplayNameTests
{
    [Test]
    public void Format_IncludesSeasonAndDescription_WhenRegistered_AndFallbackOtherwise()
    {
        var s0 = new Mock<IManageableServer>();
        s0.SetupGet(s => s.Id).Returns((byte)0);
        s0.SetupGet(s => s.Description).Returns("Season 6.3 - Sub 1");

        var s1 = new Mock<IManageableServer>();
        s1.SetupGet(s => s.Id).Returns((byte)1);
        s1.SetupGet(s => s.Description).Returns("Sub 1");

        var services = new ServiceCollection()
            .AddSingleton<IList<IManageableServer>>(new List<IManageableServer> { s0.Object, s1.Object })
            .BuildServiceProvider();

        Assert.That(ServerDisplayName.Format(services, 0, HnmoSeasonInstance.SeasonSix), Is.EqualTo("Season 6.3 - Sub 1"));
        Assert.That(ServerDisplayName.Format(services, 1, HnmoSeasonInstance.SeasonNine), Is.EqualTo("Season 9 · Sub 1"));
        Assert.That(ServerDisplayName.Format(services, 2, HnmoSeasonInstance.Arena), Is.EqualTo("Arena · Server 2"));
        Assert.That(ServerDisplayName.Format(null, 5, HnmoSeasonInstance.Classic), Is.EqualTo("Classic 0.97d · Server 5"));
    }
}
