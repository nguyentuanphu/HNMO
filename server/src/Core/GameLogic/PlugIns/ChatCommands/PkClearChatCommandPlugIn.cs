// <copyright file="PkClearChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Clears the murders of a character. Players pay for their own ones, game masters clear them for free.</summary>
/// <remarks>A player pays for at least one murder, a game master pays nothing.</remarks>
[Guid("EB97A8F6-F6BD-460A-BCBE-253BF679361A")]
[PlugIn]
[Display(Name = nameof(PlugInResources.PkClearChatCommandPlugIn_Name), Description = nameof(PlugInResources.PkClearChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(PkClearChatCommandArgs))]
public class PkClearChatCommandPlugIn : ChatCommandPlugInBase<PkClearChatCommandArgs>, ISupportCustomConfiguration<PKClearConfiguration>, ISupportDefaultCustomConfiguration
{
    private const string Command = "/pkclear";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.Normal;

    /// <inheritdoc />
    public PKClearConfiguration? Configuration { get; set; }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new PKClearConfiguration();

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, PkClearChatCommandArgs arguments)
    {
        var settings = this.Configuration ??= new();
        if (player.SelectedCharacter is not { } character)
        {
            return;
        }

        if (character.CharacterStatus >= CharacterStatus.GameMaster)
        {
            await this.ClearForGameMasterAsync(player, arguments.CharacterName ?? string.Empty).ConfigureAwait(false);
        }
        else if (!settings.AllowRegularPlayers)
        {
            player.ShowMessage(() => PlayerMessage.PkClearCommandOnlyForGameMasters);
        }
        else if (!string.IsNullOrEmpty(arguments.CharacterName) && !arguments.CharacterName.Equals(player.Name, StringComparison.OrdinalIgnoreCase))
        {
            player.ShowMessage(() => PlayerMessage.PkClearOnlyClearOwnPk);
        }
        else if (character.State <= HeroState.Normal)
        {
            player.ShowMessage(() => PlayerMessage.PkClearYouAreNotPlayerKiller);
        }
        else if ((long)Math.Max(0, settings.ZenCostPerKill) * Math.Max(1, character.PlayerKillCount) is var price && !player.TryRemoveMoney((int)Math.Min(price, int.MaxValue)))
        {
            player.ShowMessage(() => PlayerMessage.NotEnoughMoneyToProceed);
        }
        else
        {
            this.Clear(player, player);
        }
    }

    private async ValueTask ClearForGameMasterAsync(Player player, string characterName)
    {
        if (!await this.IsGameMasterAllowedAsync(player).ConfigureAwait(false) || await FindTargetAsync(player, characterName).ConfigureAwait(false) is not { SelectedCharacter: { } character } target)
        {
            return;
        }

        if (character.State <= HeroState.Normal)
        {
            Show(player, () => PlayerMessage.PkClearTargetNotPlayerKiller, character.Name);
            return;
        }

        this.Clear(player, target);
        if (target != player)
        {
            target.ShowMessage(() => PlayerMessage.PkStatusClearedByGameMaster);
        }
    }

    private void Clear(Player player, Player target)
    {
        target.ChangeHeroStatus(_ => new(HeroState.Normal));
        Show(player, () => PlayerMessage.PkClearedResult, this.Key, target.Name);
    }
}
