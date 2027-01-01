// <copyright file="BotCrowdPolicy.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.Interfaces;

/// <summary>
/// Tells how many bots are online when the host lets them follow a pattern with peak hours
/// (<see cref="BotConfiguration.CrowdPatternEnabled"/>): all of them in the peak hours, a share of them
/// (see <see cref="BotPresetsAndAntiKsPolicy"/>) in the other hours, and fewer when many real players are online.
/// </summary>
public static class BotCrowdPolicy
{
    /// <summary>The most bots which come or leave in one step.</summary>
    private const int MaximumStep = 5;

    /// <summary>One step is this part of the population.</summary>
    private const int StepDivisor = 50;

    /// <summary>
    /// Gets how many bots should be online.
    /// </summary>
    /// <param name="configuration">The settings of the host.</param>
    /// <param name="population">The most bots which may be online, by the settings of the host.</param>
    /// <param name="maximumPlayers">The places of the server; <c>null</c> when they are not known.</param>
    /// <param name="hour">The hour in the time zone of the host.</param>
    /// <param name="realPlayers">The real players who are online. Each one replaces a bot, down to half of the quiet hours.</param>
    /// <returns>The number of bots, never above the population.</returns>
    public static int GetTarget(BotConfiguration configuration, int population, int? maximumPlayers, int hour, int realPlayers)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (population <= 0)
        {
            return 0;
        }

        var start = NormalizeHour(configuration.CrowdPeakStartHour);
        var percent = configuration.GetEffectiveBotCapacityPercent();
        var pattern = BotPresetsAndAntiKsPolicy.GetPreset(GetPattern(configuration)) with
        {
            BotAccounts = population,
            CharsPerAccount = 1,
            BotCapacityPct = percent,
            PeakStartHourUtc = start,

            // The policy counts the last hour in, the host says when the peak hours are over.
            PeakEndHourUtc = NormalizeHour(configuration.CrowdPeakEndHour - 1),
        };

        // The limit of a host without account is already part of the population (see BotLimit).
        var places = maximumPlayers is > 0 ? maximumPlayers.Value : (int)Math.Ceiling(population * 100.0 / percent);
        int At(BotPopulationPresetProfile profile, int atHour) => BotPresetsAndAntiKsPolicy.EvaluatePresetForHour(profile, atHour, places, isHostLinked: true).TargetBotsAtHour;

        var quiet = At(pattern with { PeakHourMultiplier = pattern.OffPeakMultiplier }, start);
        return Math.Max(quiet / 2, At(pattern, hour) - Math.Max(realPlayers, 0));
    }

    /// <summary>
    /// Gets how many bots come or leave in one step: about 2 % of them, at least one and at most five.
    /// </summary>
    /// <param name="population">All bots of the server.</param>
    /// <returns>The number of bots.</returns>
    public static int GetStep(int population) => Math.Clamp(population / StepDivisor, 1, MaximumStep);

    /// <summary>
    /// Gets the chosen pattern; the default one when the stored value is unknown.
    /// </summary>
    /// <param name="configuration">The settings of the host.</param>
    /// <returns>The pattern.</returns>
    public static BotPopulationPresetId GetPattern(BotConfiguration configuration)
        => Enum.IsDefined(configuration.CrowdPattern) ? configuration.CrowdPattern : BotPopulationPresetId.LivelyTownFarm;

    /// <summary>
    /// Whether players would notice when this bot leaves: it leads a guild, takes part in an event or has an open store
    /// with items. Such a bot only leaves when no other one can. A bot in a party with a player never leaves
    /// (see <see cref="BotManager.StopRandomBotAsync"/>).
    /// </summary>
    /// <param name="bot">The bot.</param>
    /// <returns><c>True</c>, if it leaves last.</returns>
    internal static bool LeavesLast(Player bot)
        => bot.GuildStatus?.Position == GuildPosition.GuildMaster
           || bot.CurrentMiniGame is not null
           || (bot.ShopStorage is { StoreOpen: true } store && store.Items.Any());

    private static int NormalizeHour(int hour) => ((hour % 24) + 24) % 24;
}
