// <copyright file="IHnmoEventRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Limits;

using HNMO.GameLogic.NPC;

/// <summary>Delegates Season 9 / Arena event status, entry, and GM start commands to optional event plug-ins.</summary>
public interface IHnmoEventRules
{
    /// <summary>Handles an event command (<c>acheron</c>, <c>arcabattle</c>, <c>ccs</c>, <c>tsquare</c>, <c>startroyale</c>, <c>startguildwar</c>).</summary>
    /// <param name="player">The invoking player.</param>
    /// <param name="eventKey">Event key without slash.</param>
    /// <param name="durationSeconds">Optional duration in seconds for GM start commands.</param>
    /// <returns>Localized status or error message.</returns>
    ValueTask<string> HandleEventCommandAsync(Player player, string eventKey, int? durationSeconds = null);

    /// <summary>Attempts Battle Trophy (13:147) exchange when talking to NPC Adniel (#582).</summary>
    /// <param name="player">The player.</param>
    /// <param name="npc">The NPC.</param>
    /// <returns><c>true</c> if handled by an active event exchange.</returns>
    ValueTask<bool> TryExchangeBattleTrophiesAsync(Player player, NonPlayerCharacter npc);
}
