// <copyright file="PlayerProgress.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Globalization;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Character;
using HNMO.Interfaces;

/// <summary>The experience and the levels of a character in the world, and whether it's a hero or an outlaw.</summary>
/// <remarks>
/// Unconfirmed: the client is told about the experience first, then about the new level, the points and the filled values. Several
/// levels at once are told once. Everybody around sees the effect of a new level.
/// </remarks>
internal sealed class PlayerProgress
{
    private readonly Player _player;
    private readonly Character _character;
    private readonly ItemAwareAttributeSystem _attributes;
    private readonly PlayerFight _fight;
    private readonly WholeSecondCounter _seconds = new();

    // The attributes are those of this class, also when a quest changes the class meanwhile.
    private readonly bool _isMasterClass;

    /// <summary>Initializes a new instance of the <see cref="PlayerProgress"/> class.</summary>
    /// <param name="player">The player.</param>
    /// <param name="character">The character.</param>
    /// <param name="attributes">The attributes of the character.</param>
    /// <param name="fight">The health and the other values which a new level fills up.</param>
    public PlayerProgress(Player player, Character character, ItemAwareAttributeSystem attributes, PlayerFight fight)
    {
        this._player = player;
        this._character = character;
        this._attributes = attributes;
        this._fight = fight;
        this._isMasterClass = character.CharacterClass?.IsMasterClass is true;
    }

    /// <summary>Gets a value indicating whether the character gains master experience.</summary>
    public bool IsGainingMasterExperience => ExperienceAward.IsMasterExperience(this._player.GameContext.Leveling.Rules, this.State);

    private LevelingState State => new(
        (int)this._attributes[Stats.Level],
        this._character.Experience,
        (int)this._attributes[Stats.MasterLevel],
        this._character.MasterExperience,
        this._isMasterClass,
        this._attributes[Stats.PointsPerLevelUp],
        this._attributes[Stats.MasterPointsPerLevelUp]);

    /// <summary>Adds experience of the kind which the character currently gains.</summary>
    /// <param name="experience">The experience.</param>
    /// <param name="killed">What was killed for it, if anything.</param>
    /// <returns>A task which doesn't wait for somebody who currently works with the stored data. The experience follows then.</returns>
    public ValueTask AddExperienceAsync(int experience, IAttackable? killed)
    {
        LevelingProgress progress = null!;
        return this._player.ChangeStoredDataAsync(
            () =>
            {
                var effectiveMasterCap = PlugIns.SeasonNineSystemsPlugIn.GetEffectiveMasterLevelCap(this._player, this._player.GameContext.Leveling.Rules.MaximumMasterLevel);
                var current = this.State;
                if (ExperienceAward.IsMasterExperience(this._player.GameContext.Leveling.Rules, current) && current.MasterLevel >= effectiveMasterCap)
                {
                    progress = new(ExperienceType.MaxMasterLevelReached, current, 0, Math.Max(experience, 0), 0, 0);
                }
                else
                {
                    progress = this._player.GameContext.Leveling.Add(current, experience, (killed as AttackableNpcBase)?.Attributes[Stats.Level]);
                }

                this._character.Experience = progress.State.Experience;
                this._character.MasterExperience = progress.State.MasterExperience;
                if (progress.GainedLevels > 0)
                {
                    this.Raise(progress);
                }

                var gained = (int)Math.Clamp(progress.AddedExperience, int.MinValue, int.MaxValue);
                this.Queue<IAddExperiencePlugIn>(x => x.AddExperienceAsync(gained, killed, progress.Type));
                if (progress.GainedLevels > 0)
                {
                    this.QueueLevel(progress);
                }
            },
            async () =>
            {
                MapPresence.Of(this._player).Views.Start();
                if (progress.GainedLevels > 0)
                {
                    await this.TellOthersAsync<IShowEffectPlugIn>(x => x.ShowEffectAsync(this._player, EffectType.LevelUp)).ConfigureAwait(false);
                    await this.TellPlugInsAsync(progress.Type == ExperienceType.Master).ConfigureAwait(false);
                }
            });
    }

    /// <summary>Takes experience of the kind which the character currently gains.</summary>
    /// <param name="getPercentage">Gets the percentage for the kind, the level of this kind and the status.</param>
    /// <returns>The task.</returns>
    public ValueTask LoseExperienceAsync(Func<bool, int, HeroState, double> getPercentage) => this._player.ChangeStoredDataAsync(
        () =>
        {
            var (state, isMaster) = (this.State, this.IsGainingMasterExperience);
            var left = this._player.GameContext.Leveling.Lose(state, getPercentage(isMaster, isMaster ? state.MasterLevel : state.Level, this._character.State));
            (this._character.Experience, this._character.MasterExperience) = (left.Experience, left.MasterExperience);
        },
        () => default);

    /// <summary>Gives the character another level.</summary>
    /// <param name="level">The level, which must exist.</param>
    /// <param name="isMaster">If set to <c>true</c>, it's the master level.</param>
    /// <returns>The task.</returns>
    /// <remarks>Unconfirmed: the experience begins at the new level, so that the next one comes as usual. There are no points for it.</remarks>
    public ValueTask SetLevelAsync(int level, bool isMaster) => this._player.ChangeStoredDataAsync(
        () =>
        {
            var effectiveLevel = isMaster
                ? Math.Clamp(level, 0, PlugIns.SeasonNineSystemsPlugIn.GetEffectiveMasterLevelCap(this._player, this._player.GameContext.Leveling.Rules.MaximumMasterLevel))
                : level;
            this._attributes[isMaster ? Stats.MasterLevel : Stats.Level] = effectiveLevel;
            var experience = this._player.GameContext.Leveling.GetExperienceOfLevel(effectiveLevel, isMaster);
            if (isMaster)
            {
                this._character.MasterExperience = experience;
            }
            else
            {
                this._character.Experience = experience;
            }
        },
        () => this._player.InvokeViewPlugInAsync<IUpdateLevelPlugIn>(x => isMaster ? x.UpdateMasterLevelAsync() : x.UpdateLevelAsync()));

    /// <summary>Changes whether the character is a hero or an outlaw. Everybody sees a new state.</summary>
    /// <param name="change">Gets the new status.</param>
    public void ChangeStatus(Func<HeroStatus, HeroStatus> change)
    {
        var isNew = false;
        _ = this._player.RunLoggedAsync(() => this._player.ChangeStoredDataAsync(
            () =>
            {
                var old = new HeroStatus(this._character.State, this._character.StateRemainingSeconds, this._character.PlayerKillCount);
                var status = change(old);
                (this._character.State, this._character.StateRemainingSeconds, this._character.PlayerKillCount) = status;
                isNew = status.State != old.State;
                if (isNew)
                {
                    this.Queue<IUpdateCharacterHeroStatePlugIn>(x => x.UpdateCharacterHeroStateAsync(this._player));
                }
            },
            async () =>
            {
                if (isNew)
                {
                    MapPresence.Of(this._player).Views.Start();
                    await this.TellOthersAsync<IUpdateCharacterHeroStatePlugIn>(x => x.UpdateCharacterHeroStateAsync(this._player)).ConfigureAwait(false);
                }
            }));
    }

    /// <summary>Lets time pass for a hero or an outlaw. Don't call it twice at the same time.</summary>
    /// <param name="elapsed">The time.</param>
    public void Elapse(TimeSpan elapsed)
    {
        if (this._seconds.Add(elapsed) is > 0 and var seconds)
        {
            this.ChangeStatus(x => this._player.GameContext.OutlawRules.Elapse(HeroFading.Elapse(x, seconds), seconds));
        }
    }

    private void Raise(LevelingProgress progress)
    {
        if (progress.Type == ExperienceType.Master)
        {
            this._attributes[Stats.MasterLevel] = progress.State.MasterLevel;
            this._character.MasterLevelUpPoints += progress.GainedPoints;
        }
        else
        {
            this._attributes[Stats.Level] = progress.State.Level;
            this._character.LevelUpPoints += progress.GainedPoints;
        }
    }

    private void QueueLevel(LevelingProgress progress)
    {
        var isMaster = progress.Type == ExperienceType.Master;
        this.Queue<IUpdateLevelPlugIn>(x => isMaster ? x.UpdateMasterLevelAsync() : x.UpdateLevelAsync());
        var text = this._player.GetText(() => isMaster
            ? string.Format(CultureInfo.InvariantCulture, PlayerMessage.MasterLevelUpCongrats, progress.State.MasterLevel)
            : string.Format(CultureInfo.InvariantCulture, PlayerMessage.LevelUpCongrats, progress.State.Level));
        this.Queue<IShowMessagePlugIn>(x => x.ShowMessageAsync(text, MessageType.BlueNormal));
        this._fight.FillUp();
        this.Queue<IShowEffectPlugIn>(x => x.ShowEffectAsync(this._player, EffectType.LevelUp));
    }

    private void Queue<T>(Func<T, ValueTask> action)
        where T : class, HNMO.Core.PlugIns.IViewPlugIn
        => MapPresence.Of(this._player).Views.Add(() => this._player.ShowAsync(action));

    private async ValueTask TellOthersAsync<T>(Func<T, ValueTask> action)
        where T : class, HNMO.Core.PlugIns.IViewPlugIn
    {
        if (this._player.CurrentMap is { } map)
        {
            await map.NotifyAsync(this._player, x => x.ShowAsync(action)).ConfigureAwait(false);
        }
    }

    private async ValueTask TellPlugInsAsync(bool isMaster)
    {
        var plugIns = this._player.GameContext.PlugInManager;
        if (isMaster)
        {
            await (plugIns.GetPlugInPoint<ICharacterMasterLevelUpPlugIn>()?.CharacterMasterLeveledUpAsync(this._player) ?? default).ConfigureAwait(false);
        }
        else
        {
            await (plugIns.GetPlugInPoint<ICharacterLevelUpPlugIn>()?.CharacterLeveledUpAsync(this._player) ?? default).ConfigureAwait(false);
        }
    }
}
