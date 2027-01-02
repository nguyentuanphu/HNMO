// <copyright file="HnmoWindowSwitches.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.SeasonNineSystems;

using HNMO.GameLogic.PlugIns.BugReports;
using HNMO.GameLogic.PlugIns.CombiningLeftovers;
using HNMO.GameLogic.PlugIns.Community;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.Guilds;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.PlugIns.LuckyNumber;
using HNMO.GameLogic.PlugIns.Marriage;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.MountChain;
using HNMO.GameLogic.PlugIns.News;
using HNMO.GameLogic.PlugIns.Onboarding;
using HNMO.GameLogic.PlugIns.PartyOptions;
using HNMO.GameLogic.PlugIns.PlayerRanking;
using HNMO.GameLogic.PlugIns.SeasonPlan;
using HNMO.GameLogic.PlugIns.Timetable;
using HNMO.GameLogic.PlugIns.TopRaces;
using HNMO.GameLogic.PlugIns.TopUpMilestones;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameLogic.PlugIns.WorldBosses;
using HNMO.Interfaces;

/// <summary>
/// The HNMO windows whose feature the host switched off, or which this season doesn't have: the desktop game leaves them
/// out of its window menu. Several of them get no answer at all while they are off, so an opened window would stay empty.
/// </summary>
public static class HnmoWindowSwitches
{
    // Market, Escrow, and VIP are now controlled individually by each plugin's ClassicOptIn switch (default off).
    private static readonly string[] NotInClassic = ["jewelBank", "marriage", "seasonPlan", "leftovers", "mountChain"];

    /// <summary>Lists the windows which are off.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The windows' names, as the desktop game's list of windows writes them.</returns>
    public static IReadOnlyList<string> Off(IGameContext gameContext) => Off(gameContext, ClassicRules.Active);

    /// <summary>Lists the windows which are off.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="isClassic">Whether the server runs Classic.</param>
    /// <returns>The windows' names, as the desktop game's list of windows writes them.</returns>
    internal static IReadOnlyList<string> Off(IGameContext gameContext, bool isClassic) =>
        Switches(gameContext)
            .Where(window => !window.On || (isClassic && NotInClassic.Contains(window.Name)))
            .Select(window => window.Name)
            .ToList();

    private static IEnumerable<(string Name, bool On)> Switches(IGameContext gameContext)
    {
        yield return ("missions", MissionsPlugIn.Get(gameContext) is not null);
        yield return ("mountChain", MountChainPlugIn.Get(gameContext) is not null);
        yield return ("community", CommunityPlugIn.Get(gameContext) is not null);
        yield return ("guildLevels", GuildsPlugIn.Get(gameContext) is not null);
        yield return ("marriage", MarriagePlugIn.Get(gameContext) is not null);
        yield return ("partyOptions", PartyOptionsPlugIn.Get(gameContext) is not null);
        yield return ("market", MarketPlugIn.Get(gameContext) is { } market && !market.IsClosingForCurrentRealm);
        yield return ("escrow", EscrowContractsPlugIn.Get(gameContext) is { } escrow && !escrow.IsClosingForCurrentRealm);
        yield return ("jewelBank", JewelBankPlugIn.Get(gameContext) is not null);
        yield return ("leftovers", CombiningLeftoversPlugIn.Get(gameContext) is not null);
        yield return ("giftCodes", GiftCodesPlugIn.Get(gameContext) is not null);
        yield return ("vip", VipPlugIn.Get(gameContext)?.Configuration is { Enabled: true });
        yield return ("timetable", TimetablePlugIn.Get(gameContext) is not null);
        yield return ("worldBosses", WorldBossesPlugIn.Get(gameContext) is not null);
        yield return ("luckyNumber", LuckyNumberPlugIn.Get(gameContext) is not null);
        yield return ("topRaces", TopRacesPlugIn.Get(gameContext) is not null);
        yield return ("rankings", PlayerRankingPlugIn.Get(gameContext) is { Configuration: null or { EnableRankings: true } });
        yield return ("addStats", PlayerRankingPlugIn.Get(gameContext) is { Configuration: null or { EnableBulkAddStats: true } });
        yield return ("topUpMilestones", TopUpMilestonesPlugIn.Get(gameContext) is not null);
        yield return ("seasonPlan", SeasonPlanPlugIn.Get(gameContext) is not null);
        yield return ("onboarding", OnboardingPlugIn.Get(gameContext) is not null);
        yield return ("news", NewsPlugIn.Get(gameContext) is not null);
        yield return ("arena", HnmoSeasonInstance.IsArena || Persistence.SharedLoginTicketStore.Current is not null);
        yield return ("bugReport", BugReportsPlugIn.Get(gameContext) is not null);
    }
}
