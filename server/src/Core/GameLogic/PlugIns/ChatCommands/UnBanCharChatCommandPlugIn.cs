// <copyright file="UnBanCharChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Ends the ban of the account of a character.</summary>
/// <remarks>Unconfirmed: an account which isn't banned keeps its state.</remarks>
[Guid("2830B01B-57A4-4925-AB6B-242C242B96C9")]
[PlugIn]
[ChatCommandHelp(Command, typeof(UnBanCharChatCommandArgs))]
public class UnBanCharChatCommandPlugIn : ChatCommandPlugInBase<UnBanCharChatCommandArgs>
{
    private const string Command = "/unbanchar";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, UnBanCharChatCommandArgs arguments)
    {
        await StoredAccounts.ChangeByCharacterNameAsync(player, arguments.CharacterName, Unban, _ =>
        {
            Show(player, () => PlayerMessage.UnbanAccountOfCharacterResult, this.Key, arguments.CharacterName);
            return default;
        }).ConfigureAwait(false);
    }

    private static void Unban(Account account) => account.State = account.State is AccountState.Banned or AccountState.TemporarilyBanned ? AccountState.Normal : account.State;
}
