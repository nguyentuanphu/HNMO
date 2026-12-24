// <copyright file="CrywolfMonsterGroup.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

using HNMO.DataModel.Configuration;
using HNMO.GameLogic.NPC;

/// <summary>A group of the army. As long as its leader lives, its soldiers come back.</summary>
internal sealed class CrywolfMonsterGroup
{
    private readonly List<(MonsterSpawnArea Area, Monster Monster)> _soldiers = [];
    private readonly List<Monster> _leaders = [];

    /// <summary>Gets who can bring soldiers back.</summary>
    public Monster? Leader => this._leaders.FirstOrDefault(x => x.IsAlive);

    /// <summary>Gets the place from which a dead soldier came, and forgets this soldier.</summary>
    /// <returns>The place; <c>null</c> if all are alive.</returns>
    public MonsterSpawnArea? TakeDeadSoldier()
    {
        var index = this._soldiers.FindIndex(x => !x.Monster.IsAlive);
        if (index < 0)
        {
            return null;
        }

        var area = this._soldiers[index].Area;
        this._soldiers.RemoveAt(index);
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
            this._leaders.Add(monster);
        }
        else
        {
            this._soldiers.Add((area, monster));
        }
    }
}
