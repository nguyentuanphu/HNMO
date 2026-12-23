// <copyright file="GuildWarState.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.GuildWar;

/// <summary>How far a war is.</summary>
public enum GuildWarState
{
    /// <summary>The other guild master was asked.</summary>
    Requested,

    /// <summary>The guilds fight.</summary>
    Started,

    /// <summary>It's over.</summary>
    Ended,
}
