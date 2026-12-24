// <copyright file="PlayerViews.Skills.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.Character;
using HNMO.GameLogic.Views.World;
using HNMO.Interfaces;
using HNMO.Pathfinding;

/// <content>What the client is told about skills.</content>
internal sealed partial class PlayerViews : ISkillListViewPlugIn, IMasterSkillLevelChangedPlugIn, IShowSkillAnimationPlugIn, IShowAreaSkillAnimationPlugIn,
    IShowChainLightningPlugIn, IShowSkillStageUpdatePlugIn, IShowRageAttackRangePlugIn, IShowAnimationPlugIn, ITeleportPlugIn
{
    /// <inheritdoc />
    public ValueTask AddSkillAsync(Skill skill) => this.Write($"skill +{skill.Number}");

    /// <inheritdoc />
    public ValueTask RemoveSkillAsync(Skill skill) => this.Write($"skill -{skill.Number}");

    /// <inheritdoc />
    public ValueTask UpdateSkillListAsync() => this.Write($"skills {string.Join(' ', this.Player.SkillList!.Skills.Select(x => x.Skill!.Number))}".TrimEnd());

    /// <inheritdoc />
    public Skill? GetSkillByIndex(byte index) => this.Player.SkillList!.Skills.ElementAtOrDefault(index)?.Skill;

    /// <inheritdoc />
    public ValueTask MasterSkillLevelChangedAsync(SkillEntry learnedSkill) => this.Write($"master {learnedSkill.Skill!.Number} {learnedSkill.Level}");

    /// <inheritdoc />
    public ValueTask ShowSkillAnimationAsync(IAttacker attacker, IAttackable? target, Skill skill, bool effectApplied)
        => this.ShowSkillAnimationAsync(attacker, target, skill.Number, effectApplied);

    /// <inheritdoc />
    public ValueTask ShowSkillAnimationAsync(IAttacker attacker, IAttackable? target, short skillNumber, bool effectApplied)
        => this.Write($"{this.NameOf(attacker)} uses {skillNumber}{(target is null ? string.Empty : $" on {this.NameOf(target)}")}{(effectApplied ? "!" : string.Empty)}");

    /// <inheritdoc />
    public ValueTask ShowComboAnimationAsync(IAttacker attacker, IAttackable? target) => this.Write($"{this.NameOf(attacker)} combo");

    /// <inheritdoc />
    public ValueTask ShowNovaStartAsync(IAttacker attacker) => this.Write($"{this.NameOf(attacker)} charges");

    /// <inheritdoc />
    public ValueTask UpdateSkillStageAsync(IAttacker attacker, short skillNumber, byte stageNumber) => this.Write($"{this.NameOf(attacker)} {skillNumber} stage {stageNumber}");

    /// <inheritdoc />
    public ValueTask ShowAreaSkillAnimationAsync(Player player, Skill skill, Point point, byte rotation)
        => this.Write($"{this.NameOf(player)} uses {skill.Number} at {point.X}/{point.Y} to {rotation}");

    /// <inheritdoc />
    public ValueTask ShowLightningChainAnimationAsync(IAttacker attacker, Skill skill, IReadOnlyCollection<IAttackable> targets)
        => this.Write($"{this.NameOf(attacker)} lightning on {targets.Count}");

    /// <inheritdoc />
    public ValueTask ShowRageAttackRangeAsync(ushort skillId, IEnumerable<IIdentifiable> targets) => this.Write($"rage {skillId} on {string.Join(' ', targets.Select(x => x.Id))}".TrimEnd());

    /// <inheritdoc />
    public ValueTask ShowAnimationAsync(IIdentifiable animatingObj, byte animation, IIdentifiable? targetObj, Direction direction)
        => this.Write($"{this.NameOf(animatingObj)} animation {animation} {direction}");

    /// <inheritdoc />
    public ValueTask ShowMonsterAttackAnimationAsync(IIdentifiable animatingObj, IIdentifiable? targetObj, Direction direction)
    {
        if (animatingObj is NonPlayerCharacter npc)
        {
            this.AttackingKinds.Enqueue(npc.Definition.Number);
        }

        return default;
    }

    /// <inheritdoc />
    public ValueTask ShowTeleportedAsync() => this.Write($"teleported {this.Player.Position.X}/{this.Player.Position.Y}");
}
