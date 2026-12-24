// <copyright file="OutlawRules.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.DataModel.Entities;

/// <summary>
/// The rules for outlaw points. The Season 9 realm has higher limits and points which don't fade with time; all other
/// realms share one set of rules. It stands in for the original file, which stays.
/// </summary>
public sealed class OutlawRules : IOutlawRules
{
    private const int FormerStage = 10_800;
    private const int SeasonNineWarning = 21_600;
    private const int SeasonNineFirstStage = 43_200;
    private const int SeasonNineSecondStage = 86_400;
    private const int SeasonNineFurtherKill = 3_600;

    private readonly bool _isSeasonNine;

    private OutlawRules(bool isSeasonNine)
    {
        this._isSeasonNine = isSeasonNine;
    }

    private static OutlawRules Former { get; } = new(false);

    private static OutlawRules SeasonNine { get; } = new(true);

    /// <summary>Gets the rules of a realm.</summary>
    /// <param name="realm">The realm.</param>
    /// <returns>The rules.</returns>
    public static OutlawRules For(RealmKind realm) => realm == RealmKind.SeasonNine ? SeasonNine : Former;

    /// <summary>Gets the points which a killed monster removes.</summary>
    /// <param name="monsterLevel">The level of the monster.</param>
    /// <returns>The points.</returns>
    public static int GetPointsForMonster(int monsterLevel) => Math.Max(monsterLevel, 0) / 2;

    /// <summary>Gets the state which belongs to an amount of outlaw points.</summary>
    /// <param name="points">The points.</param>
    /// <returns>The state.</returns>
    public HeroState GetState(int points)
    {
        if (points <= 0)
        {
            return HeroState.Normal;
        }

        var (isFirstStage, isSecondStage) = this._isSeasonNine
            ? (points >= SeasonNineFirstStage, points >= SeasonNineSecondStage)
            : (points > FormerStage, points > 2 * FormerStage);
        return isSecondStage ? HeroState.PlayerKiller2ndStage
            : isFirstStage ? HeroState.PlayerKiller1stStage
            : HeroState.PlayerKillWarning;
    }

    /// <inheritdoc />
    /// <remarks>Everybody who isn't an outlaw yet begins with the same points.</remarks>
    public HeroStatus AddUnprovokedKill(HeroStatus status)
    {
        var points = status.RemainingSeconds;
        var newPoints = (status.State, this._isSeasonNine) switch
        {
            (HeroState.PlayerKillWarning, false) => Math.Max(points, 2 * FormerStage),
            (HeroState.PlayerKiller1stStage, false) => Math.Max(points, 3 * FormerStage),
            (HeroState.PlayerKiller2ndStage, false) => points + FormerStage,
            (HeroState.PlayerKillWarning, true) => Math.Max(points + SeasonNineWarning, SeasonNineFirstStage + SeasonNineWarning),
            (HeroState.PlayerKiller1stStage, true) => Math.Max(points, SeasonNineSecondStage) + SeasonNineFurtherKill,
            (HeroState.PlayerKiller2ndStage, true) => points + SeasonNineFurtherKill,
            (_, false) => FormerStage,
            (_, true) => SeasonNineWarning,
        };
        return this.WithPoints(status with { KillCount = status.KillCount + 1 }, newPoints);
    }

    /// <inheritdoc />
    public HeroStatus AddMonsterKill(HeroStatus status, int monsterLevel, bool isSummoned = false)
        => status.State > HeroState.Normal && !isSummoned
            ? this.WithPoints(status, status.RemainingSeconds - GetPointsForMonster(monsterLevel))
            : status;

    /// <inheritdoc />
    public HeroStatus Elapse(HeroStatus status, int seconds)
        => status.State > HeroState.Normal && !this._isSeasonNine
            ? this.WithPoints(status, status.RemainingSeconds - seconds)
            : status;

    /// <inheritdoc />
    public int GetPointsOfCommand(HeroState state) => (state, this._isSeasonNine) switch
    {
        (HeroState.PlayerKillWarning, true) => SeasonNineWarning,
        (HeroState.PlayerKiller1stStage, true) => SeasonNineFirstStage + SeasonNineWarning,
        (HeroState.PlayerKiller2ndStage, true) => SeasonNineSecondStage + SeasonNineFurtherKill,
        (> HeroState.Normal, _) => (state - HeroState.Normal) * FormerStage,
        _ => 0,
    };

    private HeroStatus WithPoints(HeroStatus status, int points)
        => this.GetState(points) is var state && state == HeroState.Normal
            ? new HeroStatus(HeroState.Normal)
            : status with { State = state, RemainingSeconds = points };
}
