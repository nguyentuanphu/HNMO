// <copyright file="IBotErrand.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;

/// <summary>Something for which a bot goes to an NPC.</summary>
public interface IBotErrand
{
    /// <summary>Determines whether a bot should go now.</summary>
    /// <param name="bot">The bot.</param>
    /// <returns><c>true</c>, if it should.</returns>
    bool IsNeeded(BotPlayer bot);

    /// <summary>Determines how useful an NPC is for that.</summary>
    /// <param name="bot">The bot.</param>
    /// <param name="npc">The kind of NPC.</param>
    /// <returns>A higher number for a better one, or 0 if it can't help.</returns>
    int GetUse(BotPlayer bot, MonsterDefinition npc);

    /// <summary>Does it. The bot stands next to the NPC.</summary>
    /// <param name="bot">The bot.</param>
    /// <param name="npc">The NPC.</param>
    /// <returns>The task.</returns>
    ValueTask PerformAsync(BotPlayer bot, NonPlayerCharacter npc);
}
