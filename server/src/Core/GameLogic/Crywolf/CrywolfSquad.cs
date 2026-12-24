// <copyright file="CrywolfSquad.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;
using HNMO.Pathfinding;

/// <summary>The monsters of a group. As long as its leader lives, the others come back.</summary>
/// <param name="group">The settings of the group.</param>
/// <param name="followDistance">How far away from the leader the others stand still.</param>
internal sealed class CrywolfSquad(CrywolfMonsterGroup group, int followDistance)
{
    private readonly List<(MonsterSpawnArea Area, Monster Monster)> _members = [];
    private Monster? _leader;

    /// <summary>Gets who can bring the others back; <c>null</c> after its death.</summary>
    public Monster? Leader => this._leader is { IsAlive: true } leader ? leader : null;

    /// <summary>Gets or sets when the leader can bring back the next one.</summary>
    public DateTime NextRevival { get; set; }

    /// <summary>Gets the place to which a monster wants to go.</summary>
    /// <param name="monster">The monster.</param>
    /// <param name="role">What it is.</param>
    /// <param name="stage">What the army does.</param>
    /// <returns>The place; <c>null</c> if it stands still.</returns>
    public Point? GetDestination(Monster monster, CrywolfMonsterRole role, CrywolfArmyStage stage)
    {
        if (role == CrywolfMonsterRole.Leader)
        {
            return group.GetGoal(stage) is { } goal && goal != monster.Position ? goal : null;
        }

        return this.Leader is { } leader && monster.Position.EuclideanDistanceTo(leader.Position) > followDistance ? leader.Position : null;
    }

    /// <summary>Gets the place from which a dead member came, and forgets this member.</summary>
    /// <returns>The place; <c>null</c> if all are alive.</returns>
    public MonsterSpawnArea? TakeDeadMember()
    {
        var index = this._members.FindIndex(x => !x.Monster.IsAlive);
        if (index < 0)
        {
            return null;
        }

        var area = this._members[index].Area;
        this._members.RemoveAt(index);
        return area;
    }

    /// <summary>Adds a monster.</summary>
    /// <param name="role">What it is.</param>
    /// <param name="area">Where it comes from.</param>
    /// <param name="monster">The monster.</param>
    public void Add(CrywolfMonsterRole role, MonsterSpawnArea area, Monster monster)
    {
        if (role == CrywolfMonsterRole.Leader)
        {
            this._leader = monster;
        }
        else
        {
            this._members.Add((area, monster));
        }
    }
}
