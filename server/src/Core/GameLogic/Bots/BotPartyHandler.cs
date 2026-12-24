// <copyright file="BotPartyHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlayerActions.Party;

/// <summary>Makes the parties of the bots, and lets bots go with players.</summary>
public static class BotPartyHandler
{
    private const int ShortestAnswerTime = 2000;
    private const int LongestAnswerTime = 5000;

    /// <summary>Makes all parties anew which only consist of bots. Who is with a player stays there.</summary>
    /// <param name="bots">The bots.</param>
    /// <param name="random">The random source.</param>
    /// <remarks>Unconfirmed: who is dead or in an event isn't taken.</remarks>
    public static void FormParties(IReadOnlyCollection<BotPlayer> bots, IRandomizer random)
    {
        foreach (var bot in bots.Where(x => HasOnlyBots(x.Party)))
        {
            bot.Party?.Remove(bot);
        }

        var candidates = bots
            .Where(x => x is { Party: null, IsAlive: true, CurrentMiniGame: null, SelectedCharacter.CharacterClass: not null })
            .Select(x => new BotPartyCandidate(x, BotBuild.Get(x.Name, x.SelectedCharacter!.CharacterClass!.Number), TargetSafety.GetEffectiveLevel(x)));
        foreach (var group in BotPartyComposer.Compose(candidates, random))
        {
            var party = group[0].Bot.GameContext.PartyManager.CreateParty(group[0].Bot, group[1].Bot);
            foreach (var other in group.Skip(2))
            {
                party?.Add(other.Bot);
            }
        }
    }

    /// <summary>Lets a bot go with a player who asks, two to five seconds later. Then it leaves its party of bots.</summary>
    /// <param name="bot">The bot.</param>
    /// <param name="requester">The one who asks.</param>
    /// <returns><c>false</c>, if it doesn't go: with another bot, if it's with a player already, or if it's busy.</returns>
    /// <remarks>The levels don't matter. Unconfirmed: whether it can go is looked up again after the time, and nobody is told if it can't anymore.</remarks>
    public static bool TryScheduleAccept(BotPlayer bot, Player requester)
    {
        if (!CanGo(bot, requester) || !bot.TryReservePartyAnswer())
        {
            return false;
        }

        bot.RunInBackground(async () =>
        {
            await bot.GameContext.Clock.Delay(TimeSpan.FromMilliseconds(bot.Random.NextInt(ShortestAnswerTime, LongestAnswerTime + 1))).ConfigureAwait(false);
            bot.EndPartyAnswer();
            if (CanGo(bot, requester))
            {
                bot.Party?.Remove(bot);
                PartyResponseAction.Join(requester, bot);
            }
        });
        return true;
    }

    private static bool CanGo(BotPlayer bot, Player requester)
        => !BotFairnessRules.IsBot(requester)
            && HasOnlyBots(bot.Party)
            && bot is { IsAlive: true, CurrentMap: not null, Navigator.IsBusy: false }
            && requester is { CurrentMap: not null, IsInDuel: false, CurrentMiniGame: not { Definition.AllowParty: false } }
            && (requester.Party is not { } party || (party.PartyMaster == requester && party.PartyList.Count < bot.GameContext.Configuration.MaximumPartySize));

    private static bool HasOnlyBots(Party? party) => party?.PartyList.All(x => x is BotPlayer) is not false;
}
