// <copyright file="NpcChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Opens the store of a merchant.</summary>
/// <remarks>Only a game master can choose another one than that of the settings.</remarks>
[Guid("D8AC2F15-AB30-4432-A042-A41ACA1B274D")]
[PlugIn]
[Display(Name = nameof(PlugInResources.NpcChatCommandPlugIn_Name), Description = nameof(PlugInResources.NpcChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(NpcChatCommandArgs))]
public class NpcChatCommandPlugIn : ChatCommandPlugInBase<NpcChatCommandArgs>, ISupportCustomConfiguration<NpcChatCommandConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    private const string Command = "/npc";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    public NpcChatCommandConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new NpcChatCommandConfiguration();

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, NpcChatCommandArgs arguments)
    {
        var settings = this.Configuration ??= new();
        if (!CommandConditions.MayOpenWindow(player, settings))
        {
            return;
        }

        var isGameMaster = CommandConditions.IsGameMaster(player);
        var merchant = settings.OpenMerchantNpc;
        if (isGameMaster && arguments.NpcNumber is { } number)
        {
            if (!await this.IsGameMasterAllowedAsync(player).ConfigureAwait(false))
            {
                return;
            }

            merchant = player.GameContext.Configuration.Monsters.FirstOrDefault(x => x.Number == number && x.IsActive);
            if (merchant is null)
            {
                Show(player, () => PlayerMessage.InvalidMerchantId, number);
                return;
            }
        }

        if (merchant?.MerchantStore is not null)
        {
            await CommandConditions.OpenWindowAsync(player, merchant).ConfigureAwait(false);
        }
        else if (merchant is not null && isGameMaster)
        {
            player.ShowMessage(() => PlayerMessage.NpcIsNotMerchant);
        }
    }
}
