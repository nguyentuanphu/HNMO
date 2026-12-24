// <copyright file="BotErrands.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.DataModel.Configuration;

/// <summary>Decides when a bot goes to an NPC, and to which one.</summary>
/// <remarks>
/// Open events come first, without a time until the next try. Unconfirmed: the first check comes 30 seconds after the bot. The time until the next errand of a kind counts from the decision. The most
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

    private readonly BotMiniGameHandler _miniGames = new();
    private DateTime _nextCheck = bot.GameContext.Clock.UtcNow + CheckInterval;

    /// <summary>Looks for something to do in a town.</summary>
    /// <param name="isMapAllowed">Whether the bot may go to a map.</param>
    /// <returns>The errand, the map and the NPC, if there is something to do.</returns>
    public async ValueTask<(IBotErrand Errand, GameMapDefinition Map, MonsterDefinition Npc)?> ChooseAsync(Func<GameMapDefinition, bool> isMapAllowed)
    {
        var now = bot.GameContext.Clock.UtcNow;
        if (now < this._nextCheck || bot is not { CurrentMiniGame: null, CurrentMap.Definition: { } current })
        {
            return null;
        }

        this._nextCheck = now + CheckInterval;
        await this._miniGames.LookAsync(bot).ConfigureAwait(false);
        if (this._miniGames.CanEnterAtOnce)
        {
            bot.AddPendingAction(() => this._miniGames.EnterAsync(bot));
            return null;
        }

        if (this._miniGames.IsNeeded(bot) && this.FindNpc(this._miniGames, isMapAllowed, current) is var (map, npc))
        {
            return (this._miniGames, map, npc);
        }

        for (var i = 0; i < this._errands.Length; i++)
        {
            var (errand, next) = this._errands[i];
            if (now < next || !errand.IsNeeded(bot))
            {
                continue;
            }

            if (this.FindNpc(errand, isMapAllowed, current) is var (town, helper))
            {
                this._errands[i].Next = now + TimeSpan.FromSeconds(bot.Random.NextInt(ShortestCooldown, LongestCooldown + 1));
                return (errand, town, helper);
            }
        }

        return null;
    }

    private (GameMapDefinition Map, MonsterDefinition Npc)? FindNpc(IBotErrand errand, Func<GameMapDefinition, bool> isMapAllowed, GameMapDefinition current)
    {
        var best = MapRoutes.FindFirstSteps(bot, isMapAllowed).Keys.Prepend(current)
            .SelectMany(map => map.MonsterSpawns
                .Where(x => x is { SpawnTrigger: SpawnTrigger.Automatic, MonsterDefinition.IsActive: true })
                .Select(x => (Map: map, Npc: x.MonsterDefinition!, Use: errand.GetUse(bot, x.MonsterDefinition!))))
            .Where(x => x.Use > 0)
            .OrderByDescending(x => x.Use)
            .FirstOrDefault();
        return best.Npc is null ? null : (best.Map, best.Npc);
    }
}
