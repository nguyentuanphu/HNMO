// <copyright file="IDiscordSettings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

using HNMO.GameLogic.Views;

/// <summary>What the part of HNMO which talks to Discord has set up.</summary>
public interface IDiscordSettings
{
    /// <summary>Gets a value indicating whether another part of HNMO already posts the rare items which monsters drop.</summary>
    bool PostsDrops => false;

    /// <summary>Gets which chats of a player are mirrored, and what its client needs to know.</summary>
    /// <param name="player">The player.</param>
    /// <returns>All but the link of the account.</returns>
    ValueTask<DiscordIntegrationInfo> GetInfoAsync(Player player);
}
