// <copyright file="PlayerExperience.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.CatchupCap;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.World;
using Nito.AsyncEx;

/// <summary>
/// The experience and the leveling of a <see cref="Player"/>.
/// </summary>
internal sealed class PlayerExperience
{
    private readonly Player _player;

    private readonly AsyncLock _lock = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="PlayerExperience"/> class.
    /// </summary>
    /// <param name="player">The player.</param>
    public PlayerExperience(Player player)
    {
        this._player = player;
    }

    /// <summary>
    /// Adds experience points after killing the target object.
    /// </summary>
    /// <param name="killedObject">The killed object.</param>
    /// <param name="damageShare">The share of damage dealt (0..1, default 1).</param>
    /// <returns>The gained experience.</returns>
    public async ValueTask<int> AddAfterKillAsync(IAttackable killedObject, double damageShare = 1.0)
    {
        if (!this.TryGetExperienceKind(out var isMasterExperience))
        {
            return 0;
        }

        var rawExperience = await this.CalculateAfterKillAsync(killedObject).ConfigureAwait(false);
        var experience = damageShare >= 1.0
            ? rawExperience
            : (int)Math.Round(rawExperience * Math.Clamp(damageShare, 0.0, 1.0));
        if (experience == 0)
        {
            return 0;
        }

        if (isMasterExperience)
        {
            await this.AddMasterExperienceAsync(experience, killedObject).ConfigureAwait(false);
        }
        else
        {
            await this.AddExperienceAsync(experience, killedObject).ConfigureAwait(false);
        }

        if (this._player.GameContext.PlugInManager.GetPlugInPoint<IPlayerGainedExperiencePlugIn>() is { } plugInPoint)
        {
            await plugInPoint.PlayerGainedExperienceAsync(this._player, experience, killedObject, isMasterExperience).ConfigureAwait(false);
        }

        return experience;
    }

    /// <summary>
    /// Calculates the amount of experience gained after a kill, without applying it to the character.
    /// </summary>
    /// <param name="killedObject">The killed monster.</param>
    /// <returns>The calculated experience amount.</returns>
    public async ValueTask<int> CalculateAfterKillAsync(IAttackable killedObject)
    {
        if (!this.TryGetExperienceKind(out var isMasterExperience)
            || this._player.Attributes is not { } attributes)
        {
            return 0;
        }

        var expRateAttribute = isMasterExperience ? Stats.MasterExperienceRate : Stats.ExperienceRate;
        var gameRate = isMasterExperience ? this._player.GameContext.MasterExperienceRate : this._player.GameContext.ExperienceRate;

        var experience = killedObject.CalculateBaseExperience(attributes[Stats.TotalLevel]);
        experience *= gameRate;
        var bonusExperienceRate = attributes[Stats.BonusExperienceRate];
        if (attributes[Stats.IsPetPandaEquipped] > 0 && attributes[Stats.IsBrownPandaRingEquipped] > 0)
        {
            // Brown Panda Ring (13/77) gives +30% EXP alone, but +15% (+65% total) when paired with Pet Panda (13/80).
            bonusExperienceRate -= 0.15f;
        }

        experience *= attributes[expRateAttribute] + bonusExperienceRate;
        experience *= this._player.CurrentMap?.Definition.ExpMultiplier ?? 1;

        if (this._player.GameContext.PlugInManager.GetPlugInPoint<IExperienceCalculationPlugIn>() is { } plugInPoint)
        {
            var args = new ExperienceCalculationArgs(killedObject, isMasterExperience, experience);
            await plugInPoint.CalculateExperienceAsync(this._player, args).ConfigureAwait(false);
            experience = args.Experience;
        }

        return KillExperience.Randomize(
            experience,
            attributes[Stats.RandomExperienceMinMultiplier],
            attributes[Stats.RandomExperienceMaxMultiplier],
            Rand.GetRandomizer());
    }

    /// <summary>
    /// Adds the master experience to the current character.
    /// </summary>
    /// <param name="experience">The experience that should be added.</param>
    /// <param name="killedObject">The killed object that caused the experience gain.</param>
    public async ValueTask AddMasterExperienceAsync(int experience, IAttackable? killedObject)
    {
        using var d = await this._lock.LockAsync().ConfigureAwait(false);
        await this.AddMasterExperienceCoreAsync(experience, killedObject).ConfigureAwait(false);
    }

    /// <summary>
    /// Adds the experience to the current character.
    /// </summary>
    /// <param name="experience">The experience that should be added.</param>
    /// <param name="killedObject">The killed object that caused the experience gain.</param>
    public async ValueTask AddExperienceAsync(int experience, IAttackable? killedObject)
    {
        using var d = await this._lock.LockAsync().ConfigureAwait(false);
        await this.AddExperienceCoreAsync(experience, killedObject).ConfigureAwait(false);
    }

    /// <summary>
    /// Adds the experience of an event reward (Blood Castle, Devil Square, Chaos Castle ...): the reward's amount
    /// times the server's experience rate, as master experience at the maximum level of a master class. It was added
    /// as it is, so with an experience rate of 1000 an event gave next to nothing, and a character at the maximum
    /// level lost it.
    /// </summary>
    /// <param name="baseExperience">The reward's experience amount.</param>
    /// <returns>The experience added.</returns>
    public async ValueTask<long> AddRewardExperienceAsync(long baseExperience)
    {
        if (baseExperience <= 0 || !this.TryGetExperienceKind(out var isMasterExperience))
        {
            return 0;
        }

        var rate = isMasterExperience ? this._player.GameContext.MasterExperienceRate : this._player.GameContext.ExperienceRate;
        if (rate <= 0)
        {
            rate = 1; // not set: the plain amount
        }
        var experience = (int)Math.Clamp(baseExperience * (double)rate, 0, int.MaxValue);
        using var d = await this._lock.LockAsync().ConfigureAwait(false);
        if (isMasterExperience)
        {
            await this.AddMasterExperienceCoreAsync(experience, null).ConfigureAwait(false);
        }
        else
        {
            await this.AddExperienceCoreAsync(experience, null).ConfigureAwait(false);
        }

        return experience;
    }

    /// <summary>
    /// Determines whether the player gains master experience instead of normal experience.
    /// </summary>
    /// <param name="isMasterExperience">If set to <c>true</c>, master experience is gained.</param>
    /// <returns><c>True</c>, if the player can gain experience at all; Otherwise, <c>false</c>.</returns>
    public bool TryGetExperienceKind(out bool isMasterExperience)
    {
        isMasterExperience = false;
        if (this._player.SelectedCharacter?.CharacterClass is not { } characterClass
            || this._player.Attributes is not { } attributes)
        {
            return false;
        }

        var currentLevel = (short)attributes[Stats.Level];
        var isMaxLevel = currentLevel >= CatchupCapPlugIn.GetEffectiveMaximumLevel(this._player.GameContext);
        isMasterExperience = characterClass.IsMasterClass
            && isMaxLevel
            && currentLevel >= this._player.GameContext.Configuration.MaximumLevel; // owner, 26 Nov 2026: not gated by the Season Plan
        return true;
    }

    private async ValueTask AddMasterExperienceCoreAsync(int experience, IAttackable? killedObject)
    {
        var player = this._player;
        var expTable = player.GameContext.MasterExperienceTable;
        if (player.Attributes![Stats.MasterLevel] >= player.GameContext.Configuration.MaximumMasterLevel
            || !expTable.HasNextLevel((int)player.Attributes[Stats.MasterLevel]))
        {
            await player.InvokeViewPlugInAsync<IAddExperiencePlugIn>(p => p.AddExperienceAsync(0, killedObject, ExperienceType.MaxMasterLevelReached)).ConfigureAwait(false);
            return;
        }

        if (killedObject is not null && killedObject.Attributes[Stats.Level] < player.GameContext.Configuration.MinimumMonsterLevelForMasterExperience)
        {
            await player.InvokeViewPlugInAsync<IAddExperiencePlugIn>(p => p.AddExperienceAsync(0, killedObject, ExperienceType.MonsterLevelTooLowForMasterExperience)).ConfigureAwait(false);
            return;
        }

        var remainingExperience = experience;
        while (remainingExperience > 0)
        {
            if (player.Attributes[Stats.MasterLevel] >= player.GameContext.Configuration.MaximumMasterLevel
                || !expTable.HasNextLevel((int)player.Attributes[Stats.MasterLevel]))
            {
                await player.InvokeViewPlugInAsync<IAddExperiencePlugIn>(p => p.AddExperienceAsync(0, killedObject, ExperienceType.MaxMasterLevelReached)).ConfigureAwait(false);
                return;
            }

            long exp = remainingExperience;
            bool lvlup = false;
            var expForNextLevel = expTable[(int)player.Attributes[Stats.MasterLevel] + 1];
            if (expForNextLevel - player.SelectedCharacter!.MasterExperience < exp)
            {
                exp = expForNextLevel - player.SelectedCharacter.MasterExperience;
                lvlup = true;
            }

            player.SelectedCharacter.MasterExperience += exp;

            await player.InvokeViewPlugInAsync<IAddExperiencePlugIn>(p => p.AddExperienceAsync((int)exp, killedObject, ExperienceType.Master)).ConfigureAwait(false);

            if (!lvlup)
            {
                return;
            }

            player.Attributes[Stats.MasterLevel]++;
            player.SelectedCharacter.MasterLevelUpPoints += (int)player.Attributes[Stats.MasterPointsPerLevelUp];
            player.SetReclaimableAttributesToMaximum();
            player.Logger.LogDebug("Character {0} leveled up to master level {1}", player.SelectedCharacter.Name, player.Attributes[Stats.MasterLevel]);

            if (player.GameContext.PlugInManager.GetPlugInPoint<ICharacterMasterLevelUpPlugIn>() is { } plugInPoint)
            {
                await plugInPoint.CharacterMasterLeveledUpAsync(player).ConfigureAwait(false);
            }

            await player.InvokeViewPlugInAsync<IUpdateLevelPlugIn>(p => p.UpdateMasterLevelAsync()).ConfigureAwait(false);
            await player.ForEachWorldObserverAsync<IShowEffectPlugIn>(p => p.ShowEffectAsync(player, IShowEffectPlugIn.EffectType.LevelUp), true).ConfigureAwait(false);

            remainingExperience -= (int)exp;
            if (remainingExperience <= 0
                || player.Attributes[Stats.MasterLevel] >= player.GameContext.Configuration.MaximumMasterLevel
                || player.GameContext.Configuration.PreventExperienceOverflow)
            {
                return;
            }
        }
    }

    private async ValueTask AddExperienceCoreAsync(int experience, IAttackable? killedObject)
    {
        var player = this._player;
        var remainingExperience = experience;
        while (remainingExperience > 0)
        {
            var expTable = player.GameContext.ExperienceTable;
            if (player.Attributes![Stats.Level] >= CatchupCapPlugIn.GetEffectiveMaximumLevel(player.GameContext)
                || !expTable.HasNextLevel((int)player.Attributes[Stats.Level]))
            {
                await player.InvokeViewPlugInAsync<IAddExperiencePlugIn>(p => p.AddExperienceAsync(0, killedObject, ExperienceType.MaxLevelReached)).ConfigureAwait(false);
                return;
            }

            long gainedExperience = remainingExperience;
            bool isLevelUp = false;
            var expForNextLevel = expTable[(int)player.Attributes[Stats.Level] + 1];
            if (expForNextLevel - player.SelectedCharacter!.Experience < gainedExperience)
            {
                gainedExperience = expForNextLevel - player.SelectedCharacter.Experience;
                isLevelUp = true;
            }

            player.SelectedCharacter.Experience += gainedExperience;

            await player.InvokeViewPlugInAsync<IAddExperiencePlugIn>(p => p.AddExperienceAsync((int)gainedExperience, killedObject, ExperienceType.Normal)).ConfigureAwait(false);

            if (!isLevelUp)
            {
                return;
            }

            player.Attributes[Stats.Level]++;
            player.Inventory?.AsInventoryStorage?.ActivateEquippedPowerUps();
            var pointsGained = (int)player.Attributes[Stats.PointsPerLevelUp];
            player.SelectedCharacter.LevelUpPoints += pointsGained;
            player.SetReclaimableAttributesToMaximum();
            player.Logger.LogDebug("Character {0} leveled up to {1}", player.SelectedCharacter.Name, player.Attributes[Stats.Level]);

            player.GameContext.PlugInManager.GetPlugInPoint<ICharacterLevelUpPlugIn>()?.CharacterLeveledUp(player);

            var humanLoopPrefs = MuHelper.HumanLoopAutoPlayService.GetCharacterPreferences(player.SelectedCharacter.Id);
            if (pointsGained > 0
                && humanLoopPrefs.AutoStatEnabled
                && humanLoopPrefs.SavedStatSplit is { } savedSplit
                && MuHelper.HumanLoopAutoPlayService.IsAutoPlayRunning(player)
                && MuHelper.HumanLoopAutoPlayService.IsHumanLoopFeatureAllowed(player, static c => c.AutoStat))
            {
                await new MuHelper.HumanLoopAutoPlayService()
                    .TryAllocateStatsAsync(player, savedSplit, maxPointsToSpend: pointsGained)
                    .ConfigureAwait(false);
            }

            await player.InvokeViewPlugInAsync<IUpdateLevelPlugIn>(p => p.UpdateLevelAsync()).ConfigureAwait(false);
            await player.ForEachWorldObserverAsync<IShowEffectPlugIn>(p => p.ShowEffectAsync(player, IShowEffectPlugIn.EffectType.LevelUp), true).ConfigureAwait(false);

            remainingExperience -= (int)gainedExperience;
            if (remainingExperience <= 0
                || player.Attributes[Stats.Level] >= CatchupCapPlugIn.GetEffectiveMaximumLevel(player.GameContext)
                || player.GameContext.Configuration.PreventExperienceOverflow)
            {
                return;
            }
        }
    }
}
