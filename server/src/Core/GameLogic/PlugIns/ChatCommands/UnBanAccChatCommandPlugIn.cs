// <copyright file="UnBanAccChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Ends the ban of an account.</summary>
[Guid("FCBC9CC0-3C8F-45E2-96DF-9C55BE30C5D9")]
[PlugIn]
[Display(Name = nameof(PlugInResources.UnBanAccChatCommandPlugIn_Name), Description = nameof(PlugInResources.UnBanAccChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(UnBanAccChatCommandArgs))]
public class UnBanAccChatCommandPlugIn : ChatCommandPlugInBase<UnBanAccChatCommandArgs>
{
    private const string Command = "/unbanacc";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, UnBanAccChatCommandArgs arguments)
        => StoredAccounts.UnbanAsync(
            player,
            x => x.GetAccountByLoginNameAsync(arguments.AccountName),
            () => Show(player, () => PlayerMessage.UnbanAccountResult, this.Key, arguments.AccountName));
}
