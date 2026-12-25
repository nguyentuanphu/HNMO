// <copyright file="TestableGuildMember.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.SmallServers.Tests;

/// <summary>A member which can be created without a database.</summary>
internal sealed class TestableGuildMember : DataModel.Entities.GuildMember
{
    public TestableGuildMember()
    {
    }

    public TestableGuildMember(Guid id)
        : base(id)
    {
    }
}
