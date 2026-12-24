// <copyright file="BuffHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Offline;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlayerActions.Skills;
using HNMO.GameLogic.Skills;

/// <summary>Lets a character without a client give the chosen effects to itself and its party.</summary>
/// <remarks>
/// Missing: the automatic choice, which only bots have. Without <see cref="IMuHelperSettings.BuffOnDuration"/>, each effect is
/// only given once; after each <see cref="IMuHelperSettings.BuffCastIntervalSeconds"/>, all are given again; the player comes before the
/// party, and the first skill before the others.
/// </remarks>
public sealed class BuffHandler
{
    private const int AdditionalRange = 2;

    private readonly OfflinePlayer _player;
    private readonly IMuHelperSettings? _config;
    private readonly TargetedSkillAction _action = new();
    private readonly HashSet<(int Skill, IAttackable Target)> _given = [];
    private DateTime _roundStart;

    /// <summary>Initializes a new instance of the <see cref="BuffHandler"/> class.</summary>
    /// <param name="player">The player.</param>
    /// <param name="config">The settings.</param>
    public BuffHandler(OfflinePlayer player, IMuHelperSettings? config)
    {
        this._player = player;
        this._config = config;
        this._roundStart = player.GameContext.Clock.UtcNow;
        this.ConfiguredBuffIds = config is null ? [] : [.. new[] { config.BuffSkill0Id, config.BuffSkill1Id, config.BuffSkill2Id }.Where(x => x > 0)];
    }

    /// <summary>Gets the numbers of the chosen skills.</summary>
    public IList<int> ConfiguredBuffIds { get; }

    /// <summary>Gives at most one effect.</summary>
    /// <returns><c>true</c> if it did.</returns>
    public async ValueTask<bool> PerformBuffsAsync()
    {
        if (this._config is not { } config || this.ConfiguredBuffIds.Count == 0 || this._player.IsInSafezone)
        {
            return false;
        }

        var now = this._player.GameContext.Clock.UtcNow;
        if (config.BuffCastIntervalSeconds > 0 && (now - this._roundStart).TotalSeconds >= config.BuffCastIntervalSeconds)
        {
            this._roundStart = now;
            this._given.Clear();
        }

        foreach (var id in this.ConfiguredBuffIds)
        {
            if (this._player.SkillList?.GetSkill((ushort)id)?.Skill is not { SkillType: SkillType.Buff, MagicEffectDef: { } effect } skill || !SkillUse.CanUse(this._player, skill))
            {
                continue;
            }

            foreach (var target in this.GetTargets(config, skill))
            {
                var isMissing = !target.MagicEffectList.HasEffect(effect.Number);
                if ((isMissing && config.BuffOnDuration) || !this._given.Contains((id, target)))
                {
                    if (!isMissing && config.BuffCastIntervalSeconds <= 0)
                    {
                        // Somebody else gave it.
                        continue;
                    }

                    await this._action.PerformSkillAsync(this._player, target, (ushort)id).ConfigureAwait(false);
                    if ((skill.Target == SkillTarget.ImplicitParty ? this._player : target).MagicEffectList.HasEffect(effect.Number))
                    {
                        this._given.Add((id, target));
                        return true;
                    }
                }
            }
        }

        return false;
    }

    private IEnumerable<IAttackable> GetTargets(IMuHelperSettings config, Skill skill)
        => config.BuffDurationForParty ? OfflineParty.GetMembersInRange(this._player, skill.Range + AdditionalRange).Prepend(this._player) : [this._player];
}
