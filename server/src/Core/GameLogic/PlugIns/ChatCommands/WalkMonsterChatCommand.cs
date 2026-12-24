// <copyright file="WalkMonsterChatCommand.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;
using HNMO.Pathfinding;

/// <summary>Lets a monster walk to a place.</summary>
/// <remarks>Unconfirmed: nothing is told if there is no way. It goes as far as one walk can be.</remarks>
[Guid("1852FED5-8184-431E-8C5F-5131356D348F")]
[PlugIn]
[Display(Name = nameof(PlugInResources.WalkMonsterChatCommand_Name), Description = nameof(PlugInResources.WalkMonsterChatCommand_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(MoveMonsterCommandArgs))]
public class WalkMonsterChatCommand : ChatCommandPlugInBase<MoveMonsterCommandArgs>
{
    private const string Command = "/walkmonster";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, MoveMonsterCommandArgs arguments)
    {
        if (GameMasterMonsters.FindMonster(player, arguments.Id) is not { } monster
            || PathFinderPool.FindWay(monster.CurrentMap.Terrain, monster.Position, new Point(arguments.X, arguments.Y), true, true) is not { Count: > 0 } way)
        {
            return default;
        }

        var steps = way.Take(Walker.MaximumSteps).ToArray();
        return monster.WalkToAsync(steps[^1].To, steps);
    }
}
