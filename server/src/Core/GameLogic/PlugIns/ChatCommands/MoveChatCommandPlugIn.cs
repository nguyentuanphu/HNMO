// <copyright file="MoveChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Brings a player to a place of the warp list. A game master can also send a character anywhere.</summary>
/// <remarks>A game master who only writes one name uses the warp list like everybody.</remarks>
[Guid("4564AE2B-4819-4155-B5B2-FE2ED0CF7A7F")]
[PlugIn]
[Display(Name = nameof(PlugInResources.MoveChatCommandPlugIn_Name), Description = nameof(PlugInResources.MoveChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(MoveChatCommandArgs))]
public class MoveChatCommandPlugIn : ChatCommandPlugInBase<MoveChatCommandArgs>
{
    private const string Command = "/move";
    private static readonly WarpAction Action = new();

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, MoveChatCommandArgs arguments)
    {
        if (arguments.Map is { } mapName && player.SelectedCharacter is { CharacterStatus: >= CharacterStatus.GameMaster })
        {
            if (await this.IsGameMasterAllowedAsync(player).ConfigureAwait(false)
                && await FindTargetAsync(player, arguments.Target).ConfigureAwait(false) is { } target
                && GameMasterMove.FindMap(player, mapName) is { } map)
            {
                GameMasterMove.Start(player, this.Key, target, GameMasterMove.GetGate(map, arguments.X, arguments.Y));
            }

            return;
        }

        // The names of some maps are two words, and a number can follow.
        var name = string.Concat(arguments.Target, arguments.Map, arguments.X?.ToString(CultureInfo.InvariantCulture));
        if (MapNames.FindWarp(player, name) is { } entry)
        {
            await Action.WarpToAsync(player, entry).ConfigureAwait(false);
        }
        else
        {
            Show(player, () => PlayerMessage.MapNotFound, name);
        }
    }
}
