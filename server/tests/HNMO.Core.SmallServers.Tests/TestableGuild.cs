// <copyright file="TestableGuild.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

/// <summary>A guild which can be created without a database.</summary>
internal sealed class TestableGuild : DataModel.Entities.Guild
{
    public TestableGuild()
    {
        this.Id = Guid.NewGuid();
        this.Members = new List<DataModel.Entities.GuildMember>();
    }
}
