// <copyright file="UnBanAccChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Ends the ban of an account.</summary>
/// <remarks>Unconfirmed: an account which isn't banned keeps its state.</remarks>
[Guid("FCBC9CC0-3C8F-45E2-96DF-9C55BE30C5D9")]
[PlugIn]
[ChatCommandHelp(Command, typeof(UnBanAccChatCommandArgs))]
public class UnBanAccChatCommandPlugIn : ChatCommandPlugInBase<UnBanAccChatCommandArgs>
{
    private const string Command = "/unbanacc";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, UnBanAccChatCommandArgs arguments)
    {
        await StoredAccounts.ChangeByLoginNameAsync(player, arguments.AccountName, Unban, _ =>
        {
            Show(player, () => PlayerMessage.UnbanAccountResult, this.Key, arguments.AccountName);
            return default;
        }).ConfigureAwait(false);
    }

    private static void Unban(Account account) => account.State = account.State is AccountState.Banned or AccountState.TemporarilyBanned ? AccountState.Normal : account.State;
}
