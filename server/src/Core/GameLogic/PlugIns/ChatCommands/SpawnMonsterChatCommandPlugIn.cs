// <copyright file="SpawnMonsterChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;

/// <summary>Lets monsters appear at the place of a game master.</summary>
/// <remarks>Unconfirmed: the text. They don't come back after their death.</remarks>
[Guid("E82A5166-C068-4FD3-C3DF-8C125973E605")]
[PlugIn]
[ChatCommandHelp(Command, typeof(SpawnMonsterChatCommandArgs))]
public class SpawnMonsterChatCommandPlugIn : ChatCommandPlugInBase<SpawnMonsterChatCommandArgs>
{
    private const string Command = "/spawn";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, SpawnMonsterChatCommandArgs arguments)
    {
        if (player.CurrentMap is not { } map || player.GameContext is not GameContext context || GameMasterMonsters.FindKind(player, arguments.MonsterNumber) is not { } definition)
        {
            return;
        }

        var area = GameMasterMonsters.MakeArea(player, map, definition, (short)arguments.Count);
        await context.MapInitializer.InitializeSpawnAsync(map, area, null).ConfigureAwait(false);
        Show(player, () => player.GetText("{0} x {1} appeared at {2}, {3}.", "{0} x {1} đã xuất hiện tại {2}, {3}."), arguments.Count, player.GetText(() => definition.Designation.ToString()) ?? string.Empty, area.X1, area.Y1);
    }
}
