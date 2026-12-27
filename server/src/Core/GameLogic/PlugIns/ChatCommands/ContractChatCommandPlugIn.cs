// <copyright file="ContractChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.Properties;

/// <summary>Handles <c>/contract [target]</c> to open the Escrow Contracts window.</summary>
[Guid("1F8E2A3B-4C5D-4E6F-8A9B-0C1D2E3F4A5B")]
[PlugIn]
[Display(Name = nameof(PlugInResources.ContractChatCommandPlugIn_Name), Description = nameof(PlugInResources.ContractChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(ContractChatCommandArgs))]
public class ContractChatCommandPlugIn : ChatCommandPlugInBase<ContractChatCommandArgs>
{
    private const string Command = "/contract";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, ContractChatCommandArgs arguments)
    {
        if (EscrowContractsPlugIn.Find(player.GameContext) is not { } plugIn)
        {
            player.ShowMessage(() => player.GetText("Escrow contracts are disabled.", "Hợp đồng ký gửi đang tắt."));
            return;
        }

        await plugIn.SendStateAsync(player, prefillTarget: arguments.Target).ConfigureAwait(false);
    }
}

/// <summary>Arguments for <see cref="ContractChatCommandPlugIn"/>.</summary>
public class ContractChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the optional target character name.</summary>
    [Argument("target", false)]
    public string? Target { get; set; }
}
