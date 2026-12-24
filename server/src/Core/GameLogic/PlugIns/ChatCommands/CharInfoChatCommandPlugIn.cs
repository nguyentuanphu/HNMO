// <copyright file="CharInfoChatCommandPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Tells a game master more about a character, also if nobody plays with it.</summary>
[Guid("0C7162BC-C74E-4A65-82E3-12811E4BE170")]
[PlugIn]
[Display(Name = nameof(PlugInResources.CharInfoChatCommandPlugIn_Name), Description = nameof(PlugInResources.CharInfoChatCommandPlugIn_Description), ResourceType = typeof(PlugInResources))]
[ChatCommandHelp(Command, typeof(CharInfoChatCommandArgs))]
public class CharInfoChatCommandPlugIn : ChatCommandPlugInBase<CharInfoChatCommandArgs>
{
    private const string Command = "/charinfo";

    /// <inheritdoc />
    public override string Key => Command;

    /// <inheritdoc />
    public override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected override async ValueTask DoHandleCommandAsync(Player player, CharInfoChatCommandArgs arguments)
    {
        var context = player.GameContext;
        var target = (await context.GetPlayersAsync().ConfigureAwait(false)).FirstOrDefault(x => StoredAccounts.IsSame(x.SelectedCharacter?.Name, arguments.CharacterName));
        using var stored = target is null ? context.PersistenceContextProvider.CreateNewPlayerContext(context.Configuration) : null;
        var account = target?.Account ?? (stored is null ? null : await stored.GetAccountByCharacterNameAsync(arguments.CharacterName).ConfigureAwait(false));
        if (account?.Characters.FirstOrDefault(x => StoredAccounts.IsSame(x.Name, arguments.CharacterName)) is not { } character)
        {
            Show(player, () => PlayerMessage.CharacterNotFound, arguments.CharacterName);
            return;
        }

        var (x, y) = target is null ? (character.PositionX, character.PositionY) : (target.Position.X, target.Position.Y);
        Show(player, () => PlayerMessage.CharacterInfoAccountNameFormat, account.LoginName);
        Show(
            player,
            () => PlayerMessage.CharacterInfoFormat,
            character.Id,
            character.Name,
            player.GetText(() => character.CharacterClass?.Name.ToString()) ?? string.Empty,
            character.CharacterSlot,
            character.CreateDate,
            character.Experience,
            character.LevelUpPoints,
            character.MasterExperience,
            character.MasterLevelUpPoints,
            player.GetText(() => (target?.CurrentMap?.Definition ?? character.CurrentMap)?.Name.ToString()) ?? string.Empty,
            x,
            y,
            character.PlayerKillCount,
            character.StateRemainingSeconds,
            character.State,
            character.CharacterStatus,
            character.UsedFruitPoints,
            character.UsedNegFruitPoints,
            character.InventoryExtensions);
    }
}
