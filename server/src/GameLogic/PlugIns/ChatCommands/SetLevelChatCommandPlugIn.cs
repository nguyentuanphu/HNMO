// <copyright file="SetLevelChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.GameLogic.Administration;
using HNMO.PlugIns;

/// <summary>
/// A chat command plugin which sets a character's level.
/// </summary>
[Guid("4BE779C9-E6B6-47F2-BC23-2E71D82A6C1D")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SetLevelChatCommandPlugIn_Name), Description = nameof(PlugInResources.SetLevelChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(Arguments), MinimumStatus)]
public class SetLevelChatCommandPlugIn : ChatCommandPlugInBase<SetLevelChatCommandPlugIn.Arguments>, IDisabledByDefault
{
    private const string Command = "/setlevel";
    private const CharacterStatus MinimumStatus = CharacterStatus.GameMaster;

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => MinimumStatus;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, Arguments arguments)
    {
        var targetPlayer = player;
        if (arguments?.CharacterName is { } characterName)
        {
            targetPlayer = player.GameContext.GetPlayerByCharacterName(characterName);
            if (targetPlayer?.SelectedCharacter is null ||
                !targetPlayer.SelectedCharacter.Name.Equals(characterName, StringComparison.OrdinalIgnoreCase))
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CharacterNotFound), characterName).ConfigureAwait(false);
                return;
            }
        }

        if (targetPlayer.SelectedCharacter is null)
        {
            return;
        }

        if (arguments is null || arguments.Level < 1 || arguments.Level > targetPlayer.GameContext.Configuration.MaximumLevel)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.InvalidCharacterLevel), targetPlayer.GameContext.Configuration.MaximumLevel).ConfigureAwait(false);
            return;
        }

        // K3: setting a level is a set-type change: the host's game accounts only, and every use or refused use is logged.
        if (!await GmGiftCommandGate.AuthorizeAsync(player, Command, targetPlayer.SelectedCharacter.Name, $"level={arguments.Level}", reason: null, itemCount: 0, coinCount: 0, hostOnly: true).ConfigureAwait(false))
        {
            return;
        }

        await GameMasterActions.SetLevelAsync(targetPlayer, arguments.Level, false).ConfigureAwait(false);
        await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.SetLevelResult), arguments.Level).ConfigureAwait(false);
    }

    /// <summary>
    /// Arguments for the Set Level chat command.
    /// </summary>
    public class Arguments : ArgumentsBase
    {
        /// <summary>
        /// Gets or sets the level to set.
        /// </summary>
        public int Level { get; set; }

        /// <summary>
        /// Gets or sets the character name to set level for.
        /// </summary>
        [ValueReference(ChatCommandValueReference.CharacterName)]
        public string? CharacterName { get; set; }
    }
}