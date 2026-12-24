// <copyright file="UnBanCharChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Ends the ban of the account of a character.</summary>
[Guid("2830B01B-57A4-4925-AB6B-242C242B96C9")]
[PlugIn]
[Display(Name = nameof(PlugInResources.UnBanCharChatCommandPlugIn_Name), Description = nameof(PlugInResources.UnBanCharChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(UnBanCharChatCommandArgs))]
public class UnBanCharChatCommandPlugIn : ChatCommandPlugInBase<UnBanCharChatCommandArgs>
{
    private const string Command = "/unbanchar";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, UnBanCharChatCommandArgs arguments)
        => StoredAccounts.UnbanAsync(
            player,
            x => x.GetAccountByCharacterNameAsync(arguments.CharacterName),
            () => Show(player, () => PlayerMessage.UnbanAccountOfCharacterResult, this.Key, arguments.CharacterName));
}
