// <copyright file="Batch54LoginServerDefaultsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

using HNMO.LoginServer;
using NUnit.Framework;

/// <summary>Tests Batch #54 default host policy on <see cref="LoginServer"/>.</summary>
[TestFixture]
public sealed class Batch54LoginServerDefaultsTests
{
    /// <summary>Verifies concurrent cross-season login is allowed by default and can be toggled off by the host.</summary>
    [Test]
    public void Item7_LoginServerAllowsSameAccountAcrossSeasonsByDefault()
    {
        var server = new LoginServer();
        Assert.That(server.AllowSameAccountAcrossSeasons, Is.True);

        server.AllowSameAccountAcrossSeasons = false;
        Assert.That(server.AllowSameAccountAcrossSeasons, Is.False);
    }
}
