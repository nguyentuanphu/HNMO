// <copyright file="VaultChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.PlugIns.MultiVault;
using HNMO.GameLogic.Properties;

/// <summary>Handles <c>/vault</c>, <c>/vault &lt;N&gt;</c>, and <c>/vault buy</c>.</summary>
[Guid("1D4E7A93-8C52-4F6B-A019-5E2B8D3C7A40")]
[PlugIn]
[Display(Name = nameof(PlugInResources.VaultChatCommandPlugIn_Name), Description = nameof(PlugInResources.VaultChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(VaultChatCommandArgs))]
public class VaultChatCommandPlugIn : ChatCommandPlugInBase<VaultChatCommandArgs>
{
    private const string Command = "/vault";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, VaultChatCommandArgs arguments)
    {
        if (MultiVaultPlugIn.Find(player.GameContext) is not { } plugIn)
        {
            player.ShowMessage(() => player.GetText("Multi-vault is disabled.", "Kho mở rộng đang tắt."));
            return;
        }

        await plugIn.HandleCommandAsync(player, arguments.Target).ConfigureAwait(false);
    }
}

/// <summary>Arguments for <see cref="VaultChatCommandPlugIn"/>.</summary>
public class VaultChatCommandArgs : ArgumentsBase
{
    /// <summary>Gets or sets the optional page number or <c>buy</c>.</summary>
    [Argument("target", false)]
    public string? Target { get; set; }
}
