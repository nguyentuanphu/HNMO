// <copyright file="SpecVectorCatalogCompletenessTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

[TestFixture]
public sealed class SpecVectorCatalogCompletenessTests
{
    [Test]
    public void All110SpecVectorsAreRegisteredWithExactPerServerCounts()
    {
        Assert.That(ConnectServerVectorTests.VectorIds, Has.Length.EqualTo(24));
        Assert.That(ChatServerVectorTests.VectorIds, Has.Length.EqualTo(30));
        Assert.That(LoginServerVectorTests.VectorIds, Has.Length.EqualTo(14));
        Assert.That(FriendServerVectorTests.VectorIds, Has.Length.EqualTo(17));
        Assert.That(GuildServerVectorTests.VectorIds, Has.Length.EqualTo(25));

        var combined = ConnectServerVectorTests.VectorIds
            .Concat(ChatServerVectorTests.VectorIds)
            .Concat(LoginServerVectorTests.VectorIds)
            .Concat(FriendServerVectorTests.VectorIds)
            .Concat(GuildServerVectorTests.VectorIds)
            .ToArray();

        Assert.That(combined, Has.Length.EqualTo(110));
        Assert.That(combined.Distinct(StringComparer.Ordinal).Count(), Is.EqualTo(110));
    }

    [Test]
    public void AllFourRealmsHaveConsistentSeasonMetadataAndPorts()
    {
        Assert.That(HnmoSeasonInstance.PortOffsetFor("s6"), Is.EqualTo(0));
        Assert.That(HnmoSeasonInstance.PortOffsetFor("s9"), Is.EqualTo(100));
        Assert.That(HnmoSeasonInstance.PortOffsetFor("arena"), Is.EqualTo(200));
        Assert.That(HnmoSeasonInstance.PortOffsetFor("classic"), Is.EqualTo(300));

        Assert.That(HnmoSeasonInstance.DatabaseNameFor("s6"), Is.EqualTo("hnmo"));
        Assert.That(HnmoSeasonInstance.DatabaseNameFor("s9"), Is.EqualTo("hnmo_s9"));
        Assert.That(HnmoSeasonInstance.DatabaseNameFor("arena"), Is.EqualTo("hnmo_arena"));
        Assert.That(HnmoSeasonInstance.DatabaseNameFor("classic"), Is.EqualTo("hnmo_classic"));

        Assert.Throws<ArgumentException>(() => HnmoSeasonInstance.Normalize("invalid_realm"));
    }
}
