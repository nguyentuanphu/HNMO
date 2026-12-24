// <copyright file="BotErrands.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Configuration;

/// <summary>Decides when a bot goes to an NPC, and to which one.</summary>
/// <remarks>
/// Unconfirmed: the first check comes 30 seconds after the bot. The time until the next errand of a kind counts from the decision. The most
/// useful NPC is chosen, and of these the one on the nearest map.
/// </remarks>
/// <param name="bot">The bot.</param>
public sealed class BotErrands(BotPlayer bot)
{
    private const int ShortestCooldown = 6 * 60;
    private const int LongestCooldown = 14 * 60;

    private static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(30);

    private readonly (IBotErrand Errand, DateTime Next)[] _errands =
    [
        (new BotShoppingHandler(), DateTime.MinValue),
        (new BotBuffHandler(), DateTime.MinValue),
        (new BotChaosMachineHandler(), DateTime.MinValue),
    ];

    private DateTime _nextCheck = bot.GameContext.Clock.UtcNow + CheckInterval;

    /// <summary>Looks for something to do in a town.</summary>
    /// <param name="isMapAllowed">Whether the bot may go to a map.</param>
    /// <returns>The errand, the map and the NPC, if there is something to do.</returns>
    public (IBotErrand Errand, GameMapDefinition Map, MonsterDefinition Npc)? Choose(Func<GameMapDefinition, bool> isMapAllowed)
    {
        var now = bot.GameContext.Clock.UtcNow;
        if (now < this._nextCheck || bot is not { CurrentMiniGame: null, CurrentMap.Definition: { } current })
        {
            return null;
        }

        this._nextCheck = now + CheckInterval;
        for (var i = 0; i < this._errands.Length; i++)
        {
            var (errand, next) = this._errands[i];
            if (now < next || !errand.IsNeeded(bot))
            {
                continue;
            }

            var maps = MapRoutes.FindFirstSteps(bot, isMapAllowed).Keys.Prepend(current);
            var best = maps
                .SelectMany(map => map.MonsterSpawns
                    .Where(x => x is { SpawnTrigger: SpawnTrigger.Automatic, MonsterDefinition.IsActive: true })
                    .Select(x => (Map: map, Npc: x.MonsterDefinition!, Use: errand.GetUse(bot, x.MonsterDefinition!))))
                .Where(x => x.Use > 0)
                .OrderByDescending(x => x.Use)
                .FirstOrDefault();
            if (best.Npc is not null)
            {
                this._errands[i].Next = now + TimeSpan.FromSeconds(bot.Random.NextInt(ShortestCooldown, LongestCooldown + 1));
                return (errand, best.Map, best.Npc);
            }
        }

        return null;
    }
}
