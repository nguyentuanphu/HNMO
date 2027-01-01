// <copyright file="DisconnectChatCommandPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Lets a game master disconnect players.</summary>
/// <typeparam name="T">The type of the values.</typeparam>
public abstract class DisconnectChatCommandPlugInBase<T> : ChatCommandPlugInBase<T>
    where T : ArgumentsBase, new()
{
    /// <inheritdoc />
    public sealed override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <summary>Disconnects a player, without waiting for it: it may just wait for this game master.</summary>
    /// <param name="player">The game master.</param>
    /// <param name="target">The player.</param>
    /// <param name="getFormat">Gets what the game master is told, with places for the command and the name.</param>
    protected void Disconnect(Player player, Player target, Func<string> getFormat)
    {
        var name = target.Name;
        var targetAccount = target.Account?.LoginName;
        player.RunInBackground(async () =>
        {
            target.ShowMessage(() => PlayerMessage.DisconnectedByGameMaster);
            await target.DisconnectAsync().ConfigureAwait(false);
            ActivityLogEmitter.EmitAdminNotice(player, this.Key, targetAccount, name);
            Show(player, getFormat, this.Key, name);
        });
    }
}
