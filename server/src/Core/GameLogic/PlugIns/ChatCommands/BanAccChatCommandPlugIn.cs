// <copyright file="BanAccChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Bans an account.</summary>
[Guid("EF869270-847E-48D5-9012-F5D111D9C8EB")]
[PlugIn]
[ChatCommandHelp(Command, typeof(BanAccChatCommandArgs))]
public class BanAccChatCommandPlugIn : ChatCommandPlugInBase<BanAccChatCommandArgs>
{
    private const string Command = "/banacc";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, BanAccChatCommandArgs arguments)
    {
        await StoredAccounts.ChangeByLoginNameAsync(player, arguments.AccountName, x => x.State = AccountState.Banned, async target =>
        {
            Show(player, () => PlayerMessage.AccountHasBeenBanned, this.Key, arguments.AccountName);
            if (target is not null)
            {
                target.ShowMessage(() => PlayerMessage.DisconnectedByGameMaster);
                await target.DisconnectAsync().ConfigureAwait(false);
            }
        }).ConfigureAwait(false);
    }
}
