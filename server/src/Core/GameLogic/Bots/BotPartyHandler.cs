// <copyright file="BotPartyHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.GameLogic.Offline;

/// <summary>Makes the parties of the bots, and lets bots go with players.</summary>
public static class BotPartyHandler
{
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

    /// <summary>Determines whether a bot goes with somebody who asks. If so, it leaves its party of bots.</summary>
    /// <param name="bot">The bot.</param>
    /// <param name="requester">The one who asks.</param>
    /// <returns><c>true</c>, if it's free now.</returns>
    /// <remarks>Unconfirmed: it stays if it leads more members than the other party has.</remarks>
    public static bool TryGetFree(BotPlayer bot, Player requester)
    {
        if (!BotPartyPolicy.IsLevelGapAllowed(TargetSafety.GetEffectiveLevel(bot), TargetSafety.GetEffectiveLevel(requester)))
        {
            return false;
        }

        if (bot.Party is not { } party)
        {
            return true;
        }

        if (!HasOnlyBots(party)
            || BotFairnessRules.IsBot(requester)
            || party == requester.Party
            || (party.PartyMaster == bot && party.PartyList.Count > (requester.Party?.PartyList.Count ?? 1)))
        {
            return false;
        }

        party.Remove(bot);
        return bot.Party is null;
    }

    private static bool HasOnlyBots(Party? party) => party?.PartyList.All(x => x is BotPlayer) is not false;
}
