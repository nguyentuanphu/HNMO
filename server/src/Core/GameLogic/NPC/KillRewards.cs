// <copyright file="KillRewards.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;

/// <summary>Gives players what they get for a killed monster.</summary>
/// <remarks>Not here yet: parties and drops.</remarks>
public sealed class KillRewards
{
    private readonly IGameContext _gameContext;
    private readonly bool _isSharedByDamage;
    private readonly IRandomizer _random;

    /// <summary>Initializes a new instance of the <see cref="KillRewards"/> class.</summary>
    /// <param name="gameContext">The game.</param>
    /// <param name="isSharedByDamage">Whether everybody who hurt the monster gets a part of the experience.</param>
    /// <param name="random">The random source; by default the static one.</param>
    public KillRewards(IGameContext gameContext, bool isSharedByDamage = false, IRandomizer? random = null)
    {
        this._gameContext = gameContext;
        this._isSharedByDamage = isSharedByDamage;
        this._random = random ?? Rand.GetRandomizer();
    }

    /// <summary>Gives the rewards for a kill.</summary>
    /// <param name="monster">The killed monster.</param>
    /// <param name="death">What is known about its death.</param>
    /// <returns>The calculated experience of all, even if a player couldn't take all of it.</returns>
    /// <remarks>
    /// Unconfirmed: if experience is shared, others get theirs even if the killer isn't a player.
    /// </remarks>
    public async ValueTask<long> GiveAsync(AttackableNpcBase monster, DeathInformation death)
    {
        var isSummoned = monster.Kind == CombatantKind.SummonedMonster;
        var killer = death.Killer as Player;
        killer?.OnKilledMonster(death.Striker, (int)monster.Attributes[Stats.Level], isSummoned);
        if (isSummoned)
        {
            return 0;
        }

        var sum = 0L;

        if (DamageExperienceShare.Split(death.Damages, this._isSharedByDamage) is { } groups)
        {
            foreach (var group in groups)
            {
                sum += await this.GiveExperienceAsync(group.Representative as Player, monster, group.Share).ConfigureAwait(false);
            }
        }
        else
        {
            sum = await this.GiveExperienceAsync(killer, monster, 1).ConfigureAwait(false);
        }

        return sum;
    }

    private async ValueTask<int> GiveExperienceAsync(Player? player, AttackableNpcBase monster, double share)
    {
        if (player?.Attributes is not { } attributes || player.IsGainingMasterExperience is not { } isMaster)
        {
            return 0;
        }

        var level = monster.Attributes[Stats.Level];
        var rates = new CharacterExperienceRates(attributes[Stats.ExperienceRate], attributes[Stats.MasterExperienceRate], attributes[Stats.BonusExperienceRate]);
        var experience = KillExperience.BeforeRandom(
            BaseExperience.Of(level, attributes[Stats.TotalLevel], false),
            this._gameContext.ExperienceRates.Of(isMaster),
            rates.Of(isMaster),
            monster.CurrentMap.Definition.ExpMultiplier);
        if (this._gameContext.PlugInManager.GetPlugInPoint<IExperienceCalculationPlugIn>() is { } calculation)
        {
            var args = new ExperienceCalculationArgs(player, monster, experience);
            await calculation.CalculateExperienceAsync(args).ConfigureAwait(false);
            experience = args.Experience;
        }

        var range = new RandomExperienceRange(attributes[Stats.RandomExperienceMinMultiplier], attributes[Stats.RandomExperienceMaxMultiplier]);
        var result = DamageExperienceShare.Scale(range.Roll(experience, this._random), share);
        await player.AddExperienceAsync(result, monster).ConfigureAwait(false);
        if (this._gameContext.PlugInManager.GetPlugInPoint<IPlayerGainedExperiencePlugIn>() is { } gained)
        {
            await gained.PlayerGainedExperienceAsync(player, result, monster).ConfigureAwait(false);
        }

        return result;
    }
}
