// <copyright file="KillRewards.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.NPC;

using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CustomModules;
using HNMO.GameLogic.PlugIns;

/// <summary>Gives players what they get for a killed monster.</summary>
/// <remarks>Uses <see cref="PartyBonus"/> when set, otherwise the host setting from <see cref="RateBalanceTuningPlugIn.GetPartyBonus"/>.</remarks>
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

    /// <summary>Gets the multiplier for a number of members, and for whether all are of different classes. By default it's <see cref="PartyExperience.DefaultBonus"/>.</summary>
    public Func<int, bool, double>? PartyBonus { get; init; }

    /// <summary>Tells the plug-ins about a kill.</summary>
    /// <param name="monster">The killed monster.</param>
    /// <param name="death">What is known about its death.</param>
    /// <returns>The task.</returns>
    /// <remarks>It's after the experience.</remarks>
    public ValueTask TellAsync(AttackableNpcBase monster, DeathInformation death)
        => this._gameContext.PlugInManager.GetPlugInPoint<IAttackableGotKilledPlugIn>()?.AttackableGotKilledAsync(monster, death.Killer) ?? default;

    /// <summary>Gives the rewards for a kill.</summary>
    /// <param name="monster">The killed monster.</param>
    /// <param name="death">What is known about its death.</param>
    /// <returns>What each player got.</returns>
    /// <remarks>
    /// Unconfirmed: if experience is shared, others get theirs even if the killer isn't a player.
    /// </remarks>
    public async ValueTask<IReadOnlyList<GainedExperience>> GiveAsync(AttackableNpcBase monster, DeathInformation death)
    {
        var isSummoned = monster.Kind == CombatantKind.SummonedMonster;
        var killer = death.Killer as Player;
        killer?.OnKilledMonster(death.Striker, (int)monster.Attributes[Stats.Level], isSummoned);
        if (isSummoned)
        {
            return [];
        }

        var gained = new List<GainedExperience>();
        var splitByDamage = MonsterAiRulesPlugIn.GetSettings(this._gameContext)?.SplitExpByDamage ?? this._isSharedByDamage;
        if (DamageExperienceShare.Split(death.Damages, splitByDamage) is { } groups)
        {
            foreach (var group in groups)
            {
                await this.GiveToGroupAsync(gained, group.Representative as Player, group.IsParty, monster, group.Share).ConfigureAwait(false);
            }
        }
        else
        {
            await this.GiveToGroupAsync(gained, killer, killer?.Party is not null, monster, 1).ConfigureAwait(false);
        }

        return gained;
    }

    private static CharacterExperienceRates GetRates(ItemAwareAttributeSystem attributes)
        => new(attributes[Stats.ExperienceRate], attributes[Stats.MasterExperienceRate], attributes[Stats.BonusExperienceRate]);

    private static RandomExperienceRange GetRange(ItemAwareAttributeSystem attributes)
        => new(attributes[Stats.RandomExperienceMinMultiplier], attributes[Stats.RandomExperienceMaxMultiplier]);

    private ValueTask GiveToGroupAsync(List<GainedExperience> gained, Player? killer, bool isParty, AttackableNpcBase monster, double share)
        => isParty && killer?.Party is { } party
            ? this.GivePartyExperienceAsync(gained, party, killer, monster, share)
            : this.GiveExperienceAsync(gained, killer, monster, share);

    private async ValueTask GivePartyExperienceAsync(List<GainedExperience> gained, Party party, Player killer, AttackableNpcBase monster, double damageShare)
    {
        var observers = await killer.GetObserversAsync().ConfigureAwait(false);
        var players = new List<Player>();
        var members = new List<PartyExperienceMember>();
        foreach (var player in party.PartyList.OfType<Player>())
        {
            if (player.Attributes is { } attributes
                && player.SelectedCharacter?.CharacterClass is { } characterClass
                && PartyExperience.IsRecipient(true, true, player == killer, observers.Contains(player)))
            {
                var isMaster = player.IsGainingMasterExperience is true;
                players.Add(player);
                members.Add(new(
                    characterClass.Number,
                    attributes[Stats.TotalLevel],
                    this._gameContext.ExperienceRates.Of(isMaster),
                    GetRates(attributes).Of(isMaster),
                    GetRange(attributes)));
            }
        }

        if (members.Count == 0)
        {
            return;
        }

        var killed = new KilledMonster(monster.Attributes[Stats.Level], false, monster.CurrentMap.Definition.ExpMultiplier);
        var perLevel = PartyExperience.GetPerLevel(killed, members, damageShare, this._random, this.PartyBonus ?? RateBalanceTuningPlugIn.GetPartyBonus(this._gameContext));
        foreach (var (player, member) in players.Zip(members))
        {
            var experience = await this.AdjustAsync(player, monster, member.GetShare(perLevel)).ConfigureAwait(false);
            var result = RandomExperienceRange.ToInteger(experience);
            gained.Add(new(player, result));
            await this.AddAsync(player, monster, result).ConfigureAwait(false);
        }
    }

    private async ValueTask GiveExperienceAsync(List<GainedExperience> gained, Player? player, AttackableNpcBase monster, double share)
    {
        if (player?.Attributes is not { } attributes || player.IsGainingMasterExperience is not { } isMaster)
        {
            return;
        }

        var level = monster.Attributes[Stats.Level];
        var experience = KillExperience.BeforeRandom(
            BaseExperience.Of(level, attributes[Stats.TotalLevel], false),
            this._gameContext.ExperienceRates.Of(isMaster),
            GetRates(attributes).Of(isMaster),
            monster.CurrentMap.Definition.ExpMultiplier);
        experience = await this.AdjustAsync(player, monster, experience).ConfigureAwait(false);
        var result = DamageExperienceShare.Scale(GetRange(attributes).Roll(experience, this._random), share);
        gained.Add(new(player, result));
        await this.AddAsync(player, monster, result).ConfigureAwait(false);
    }

    private async ValueTask<double> AdjustAsync(Player player, AttackableNpcBase monster, double experience)
    {
        if (this._gameContext.PlugInManager.GetPlugInPoint<IExperienceCalculationPlugIn>() is { } calculation)
        {
            var args = new ExperienceCalculationArgs(player, monster, experience);
            await calculation.CalculateExperienceAsync(args).ConfigureAwait(false);
            experience = args.Experience;
        }

        if (this._gameContext.CustomModules is { Current.EffectiveSwitches.PvmRanksAndTransformRings: true } customModules)
        {
            var level = (int)(player.Attributes?[Stats.TotalLevel] ?? 0);
            if (level <= 0)
            {
                level = (int)(player.Attributes?[Stats.Level] ?? 0);
            }

            var bonuses = customModules.EvaluateCombatBonuses(CustomModuleCombatContext.PvM, customModules.GetPvmPoints(player), level);
            if (bonuses.PvmExperienceBonusPercent > 0)
            {
                experience *= 1.0 + (bonuses.PvmExperienceBonusPercent / 100.0);
            }
        }

        return experience;
    }

    private async ValueTask AddAsync(Player player, AttackableNpcBase monster, int experience)
    {
        await player.AddExperienceAsync(experience, monster).ConfigureAwait(false);
        if (this._gameContext.PlugInManager.GetPlugInPoint<IPlayerGainedExperiencePlugIn>() is { } gained)
        {
            await gained.PlayerGainedExperienceAsync(player, experience, monster).ConfigureAwait(false);
        }
    }
}
