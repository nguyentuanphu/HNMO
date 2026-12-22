// <copyright file="GuildWarResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Guild;

/// <summary>
/// The results of a guild war.
/// </summary>
public enum GuildWarResult
{
    /// <summary>The own guild has lost.</summary>
    Lost,

    /// <summary>The own guild has won.</summary>
    Won,

    /// <summary>The other guild master has ended the war.</summary>
    OtherGuildMasterCancelledWar,

    /// <summary>The own guild master has ended the war.</summary>
    CancelledWar,
}
