// <copyright file="OfflineLevelingChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;

/// <summary>Lets the character go on hunting while the player is away.</summary>
/// <remarks>Unconfirmed: the player is told before the connection ends.</remarks>
[Guid("A1C4E7F2-3B8D-4A09-8E5C-2D6F0B3A7E14")]
[PlugIn]
[Display(Name = nameof(PlugInResources.OfflineLevelingChatCommandPlugIn_Name), Description = nameof(PlugInResources.OfflineLevelingChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class OfflineLevelingChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>
{
    private const string Command = "/offlevel";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        var manager = player.GameContext.OfflinePlayerManager;
        var loginName = player.Account?.LoginName ?? string.Empty;
        if (manager.GetRefusal(player, loginName) is { } refusal)
        {
            player.ShowMessage(refusal);
            return default;
        }

        player.RunInBackground(async () =>
        {
            // The player can only leave when this command has ended, so nothing of it is taken along.
            await Task.Yield();
            var text = player.GetText(() => PlayerMessage.OfflineLevelingStarted);
            await player.InvokeViewPlugInAsync<IShowMessagePlugIn>(x => x.ShowMessageAsync(text, MessageType.BlueNormal)).ConfigureAwait(false);
            if (!await manager.StartAsync(player, loginName).ConfigureAwait(false))
            {
                player.ShowMessage(() => PlayerMessage.OfflineLevelingFailed);
            }
        });
        return default;
    }
}
