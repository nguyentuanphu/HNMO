// <copyright file="BanCharChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Bans the account of a character.</summary>
[Guid("7AD1E5F4-4B07-4165-B9A4-188614F00F7C")]
[PlugIn]
[Display(Name = nameof(PlugInResources.BanCharChatCommandPlugIn_Name), Description = nameof(PlugInResources.BanCharChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(BanCharChatCommandArgs))]
public class BanCharChatCommandPlugIn : ChatCommandPlugInBase<BanCharChatCommandArgs>
{
    private const string Command = "/banchar";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, BanCharChatCommandArgs arguments)
        => StoredAccounts.BanAsync(
            player,
            x => x.Account?.Characters.Any(character => StoredAccounts.IsSame(character.Name, arguments.CharacterName)) is true,
            x => x.GetAccountByCharacterNameAsync(arguments.CharacterName),
            () => Show(player, () => PlayerMessage.AccountOfHasBeenBanned, this.Key, arguments.CharacterName));
}
