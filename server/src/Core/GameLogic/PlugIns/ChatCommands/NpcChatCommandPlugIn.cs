// <copyright file="NpcChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Opens the store of a merchant.</summary>
/// <remarks>Unconfirmed: a number is ignored if a player writes it who isn't a game master.</remarks>
[Guid("D8AC2F15-AB30-4432-A042-A41ACA1B274D")]
[PlugIn]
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
        var number = settings.OpenMerchantNpc?.Number ?? settings.NpcNumber;
        if (arguments.NpcNumber is { } wanted && player.SelectedCharacter?.CharacterStatus >= CharacterStatus.GameMaster)
        {
            if (!await this.IsGameMasterAllowedAsync(player).ConfigureAwait(false))
            {
                return;
            }

            number = wanted;
        }
        else if (!CommandConditions.MayOpenWindow(player, settings))
        {
            return;
        }

        if (player.GameContext.Configuration.Monsters.FirstOrDefault(x => x.Number == number && x.IsActive) is not { } definition)
        {
            Show(player, () => PlayerMessage.InvalidMerchantId, number);
        }
        else if (definition.MerchantStore is null)
        {
            player.ShowMessage(() => PlayerMessage.NpcIsNotMerchant);
        }
        else
        {
            await CommandConditions.OpenWindowAsync(player, definition).ConfigureAwait(false);
        }
    }
}
