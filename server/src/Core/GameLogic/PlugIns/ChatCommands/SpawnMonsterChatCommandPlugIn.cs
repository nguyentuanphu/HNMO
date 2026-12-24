// <copyright file="SpawnMonsterChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Creates monsters near a game master.</summary>
/// <remarks>Unconfirmed: the game master is told the number of each one.</remarks>
[Guid("E82A5166-C068-4FD3-C3DF-8C125973E605")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SpawnMonsterChatCommandPlugIn_Name), Description = nameof(PlugInResources.SpawnMonsterChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(SpawnMonsterChatCommandArgs))]
public class SpawnMonsterChatCommandPlugIn : ChatCommandPlugInBase<SpawnMonsterChatCommandArgs>
{
    private const string Command = "/spawn";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, SpawnMonsterChatCommandArgs arguments)
        => GameMasterMonsters.CreateAsync(player, arguments.MonsterNumber, arguments.Count);
}
