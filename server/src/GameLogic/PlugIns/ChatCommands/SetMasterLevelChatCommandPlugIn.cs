// <copyright file="SetMasterLevelChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.GameLogic.Administration;
using HNMO.PlugIns;

/// <summary>
/// A chat command plugin which sets a character's master level.
/// </summary>
[Guid("E401CA16-7827-495B-9DD0-EABDFF39901E")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SetMasterLevelChatCommandPlugIn_Name), Description = nameof(PlugInResources.SetMasterLevelChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(Arguments), MinimumStatus)]
public class SetMasterLevelChatCommandPlugIn : ChatCommandPlugInBase<SetMasterLevelChatCommandPlugIn.Arguments>, IDisabledByDefault
{
    private const string Command = "/setmasterlevel";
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

        if (arguments is null || arguments.MasterLevel < 1 || arguments.MasterLevel > targetPlayer.GameContext.Configuration.MaximumMasterLevel)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.InvalidCharacterLevel), targetPlayer.GameContext.Configuration.MaximumMasterLevel).ConfigureAwait(false);
            return;
        }

        // K3: setting a master level is a set-type change: the host's game accounts only, and every use or refused use is logged.
        if (!await GmGiftCommandGate.AuthorizeAsync(player, Command, targetPlayer.SelectedCharacter.Name, $"masterLevel={arguments.MasterLevel}", reason: null, itemCount: 0, coinCount: 0, hostOnly: true).ConfigureAwait(false))
        {
            return;
        }

        if (!(await GameMasterActions.SetLevelAsync(targetPlayer, arguments.MasterLevel, true).ConfigureAwait(false)).Succeeded)
        {
            var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            await player.ShowBlueMessageAsync(isVi ? $"{targetPlayer.SelectedCharacter.Name} thuộc lớp không có cấp Master." : $"The class of {targetPlayer.SelectedCharacter.Name} has no master level.").ConfigureAwait(false);
            return;
        }

        await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.SetMasterLevelResult), arguments.MasterLevel).ConfigureAwait(false);
    }

    /// <summary>
    /// Arguments for the Set Master Level chat command.
    /// </summary>
    public class Arguments : ArgumentsBase
    {
        /// <summary>
        /// Gets or sets the master level to set.
        /// </summary>
        public int MasterLevel { get; set; }

        /// <summary>
        /// Gets or sets the character name to set master level for.
        /// </summary>
        [ValueReference(ChatCommandValueReference.CharacterName)]
        public string? CharacterName { get; set; }
    }
}