// <copyright file="ServerDisplayNameTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Collections.Generic;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>Verifies <see cref="ServerDisplayName"/> resolves server descriptions instead of raw IDs.</summary>
[TestFixture]
public sealed class ServerDisplayNameTests
{
    [Test]
    public void Format_ReturnsDescription_WhenRegistered_AndFallbackOtherwise()
    {
        var s0 = new Mock<IManageableServer>();
        s0.SetupGet(s => s.Id).Returns((byte)0);
        s0.SetupGet(s => s.Description).Returns("Season 6.3 - Sub 1");

        var services = new ServiceCollection()
            .AddSingleton<IList<IManageableServer>>(new List<IManageableServer> { s0.Object })
            .BuildServiceProvider();

        Assert.That(ServerDisplayName.Format(services, 0), Is.EqualTo("Season 6.3 - Sub 1"));
        Assert.That(ServerDisplayName.Format(services, 2), Is.EqualTo("Server 2"));
        Assert.That(ServerDisplayName.Format(null, 5), Is.EqualTo("Server 5"));
    }
}
