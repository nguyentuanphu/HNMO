// <copyright file="GuildRelationshipChangeResultConversionTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.GameServer.RemoteView.Guild;
using PacketResultType = HNMO.Network.Packets.ServerToClient.GuildRelationshipChangeResult.GuildRelationshipChangeResultType;
using ViewResultType = HNMO.GameLogic.Views.Guild.GuildRelationshipChangeResultType;

/// <summary>
/// Tests the conversion of the results of guild relationship requests (alliance, hostility) into packet values.
/// </summary>
[TestFixture]
public class GuildRelationshipChangeResultConversionTest
{
    /// <summary>
    /// A guild which doesn't exist (anymore) is reported as a plain failure: the packet value 16 is the castle siege
    /// restriction for the game client.
    /// </summary>
    [Test]
    public void MissingGuildIsReportedAsFailure()
    {
        Assert.That(ViewResultType.GuildNotFound.Convert(), Is.EqualTo(PacketResultType.Failed));
    }

    /// <summary>
    /// The restriction during the castle siege keeps its value.
    /// </summary>
    [Test]
    public void CastleSiegeRestrictionKeepsItsValue()
    {
        Assert.That((byte)ViewResultType.FailedDuringCastleSiege.Convert(), Is.EqualTo(0x10));
    }
}
