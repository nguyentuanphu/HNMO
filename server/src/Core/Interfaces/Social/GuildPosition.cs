// <copyright file="GuildPosition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Interfaces;

/// <summary>The position of a member in a guild.</summary>
public enum GuildPosition : byte
{
    /// <summary>There is no position.</summary>
    Undefined = 0,

    /// <summary>A normal member.</summary>
    NormalMember = 1,

    /// <summary>The leader.</summary>
    GuildMaster = 2,

    /// <summary>A battle master, whose number is limited by <see cref="GuildRoleLimits"/>.</summary>
    BattleMaster = 3,

    /// <summary>The assistant of the leader.</summary>
    AssistantMaster = 4,
}
