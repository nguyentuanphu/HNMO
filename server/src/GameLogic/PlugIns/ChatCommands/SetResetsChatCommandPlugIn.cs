// <copyright file="SetResetsChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.Runtime.InteropServices;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.GameLogic.Resets;
using HNMO.PlugIns;

/// <summary>
/// A chat command plugin which sets a character's resets.
/// </summary>
[Guid("47A8644C-B6C5-439E-BAB0-C1A7AE72691C")]
[PlugIn]
[Display(Name = nameof(PlugInResources.SetResetsChatCommandPlugIn_Name), Description = nameof(PlugInResources.SetResetsChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(Arguments), MinimumStatus)]
public class SetResetsChatCommandPlugIn : ChatCommandPlugInBase<SetResetsChatCommandPlugIn.Arguments>, IDisabledByDefault
{
    private const string Command = "/setresets";
    private const CharacterStatus MinimumStatus = CharacterStatus.GameMaster;

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => MinimumStatus;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, Arguments arguments)
    {
        // HNMO's reset options count while they're on, like for /reset; 0 is their "no maximum".
        var options = ResetOptionsPlugIn.Get(player.GameContext)?.GetEngine().Configuration;
        var configuration = player.GameContext.FeaturePlugIns.GetPlugIn<ResetFeaturePlugIn>()?.Configuration;
        var resetLimit = options is null ? configuration?.ResetLimit : options.MaximumResets > 0 ? options.MaximumResets : null;
        if (options is null && configuration is null)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ResetSystemInactive)).ConfigureAwait(false);
            return;
        }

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

        if (targetPlayer?.SelectedCharacter is null)
        {
            return;
        }

        if (resetLimit is null)
        {
            if (arguments is null || arguments.Resets < 0)
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.InvalidResetsAmount)).ConfigureAwait(false);
                return;
            }
        }
        else
        {
            if (arguments is null || arguments.Resets < 0 || arguments.Resets > resetLimit)
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.InvalidResetsWithLimits), resetLimit).ConfigureAwait(false);
                return;
            }
        }

        // K3: host only (these commands have no reason field), and every use or refused use is logged.
        if (!await Administration.GmGiftCommandGate.AuthorizeAsync(player, Command, targetPlayer.SelectedCharacter?.Name ?? string.Empty, $"resets={arguments.Resets}", reason: null, itemCount: 0, coinCount: 0, hostOnly: true).ConfigureAwait(false))
        {
            return;
        }

        targetPlayer.Attributes![Stats.Resets] = checked(arguments.Resets);
        await targetPlayer.SendSkillRequirementsAsync().ConfigureAwait(false);
        await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.SetResetsResult), arguments.Resets).ConfigureAwait(false);
    }

    /// <summary>
    /// Arguments for the Set Resets chat command.
    /// </summary>
    public class Arguments : ArgumentsBase
    {
        /// <summary>
        /// Gets or sets the resets to set.
        /// </summary>
        [Range(0, int.MaxValue)]
        public int Resets { get; set; }

        /// <summary>
        /// Gets or sets the character name to set resets for (GM only).
        /// </summary>
        [ValueReference(ChatCommandValueReference.CharacterName)]
        public string? CharacterName { get; set; }
    }
}