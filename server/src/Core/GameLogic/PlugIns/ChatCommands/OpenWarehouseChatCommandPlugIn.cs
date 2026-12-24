// <copyright file="OpenWarehouseChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Opens the vault.</summary>
[Guid("62027B6B-D8E7-4DDB-A16B-7070D1BC4A56")]
[PlugIn]
[Display(Name = nameof(PlugInResources.OpenWarehouseChatCommandPlugIn_Name), Description = nameof(PlugInResources.OpenWarehouseChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(EmptyChatCommandArgs))]
public class OpenWarehouseChatCommandPlugIn : ChatCommandPlugInBase<EmptyChatCommandArgs>, ISupportCustomConfiguration<OpenWarehouseChatCommandConfiguration>, ISupportDefaultCustomConfiguration, IDisabledByDefault
{
    private const string Command = "/openware";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    public OpenWarehouseChatCommandConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new OpenWarehouseChatCommandConfiguration();

    /// <inheritdoc />
    protected override ValueTask DoHandleCommandAsync(Player player, EmptyChatCommandArgs arguments)
    {
        if (!CommandConditions.MayOpenWindow(player, this.Configuration ??= new()))
        {
            return default;
        }

        if (player.GameContext.Configuration.Monsters.FirstOrDefault(x => x.NpcWindow == NpcWindow.VaultStorage) is { } keeper)
        {
            return CommandConditions.OpenWindowAsync(player, keeper);
        }

        if (CommandConditions.IsGameMaster(player))
        {
            player.ShowMessage(() => PlayerMessage.NoWarehouseNpcFound);
        }

        return default;
    }
}
