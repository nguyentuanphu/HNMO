// <copyright file="PlayerViews.Skills.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views.Character;

/// <content>What the client is told about skills.</content>
internal sealed partial class PlayerViews : ISkillListViewPlugIn, IMasterSkillLevelChangedPlugIn
{
    /// <inheritdoc />
    public ValueTask AddSkillAsync(Skill skill) => this.Write($"skill +{skill.Number}");

    /// <inheritdoc />
    public ValueTask RemoveSkillAsync(Skill skill) => this.Write($"skill -{skill.Number}");

    /// <inheritdoc />
    public ValueTask UpdateSkillListAsync() => this.Write($"skills {string.Join(' ', this.Player.SkillList!.Skills.Select(x => x.Skill!.Number))}".TrimEnd());

    /// <inheritdoc />
    public ValueTask MasterSkillLevelChangedAsync(SkillEntry learnedSkill) => this.Write($"master {learnedSkill.Skill!.Number} {learnedSkill.Level}");
}
