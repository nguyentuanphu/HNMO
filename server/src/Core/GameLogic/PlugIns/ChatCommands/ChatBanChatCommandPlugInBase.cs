// <copyright file="ChatBanChatCommandPlugInBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.ChatCommands;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.ActivityLog;
using HNMO.GameLogic.PlugIns.ChatCommands.Arguments;
using HNMO.GameLogic.Properties;

/// <summary>Bans the account of a character from chatting for a while.</summary>
/// <remarks>Unconfirmed: a new ban replaces the last one, also if it's shorter.</remarks>
public abstract class ChatBanChatCommandPlugInBase : ChatCommandPlugInBase<ChatBanCharChatCommandArgs>
{
    /// <inheritdoc />
    public sealed override CharacterStatus MinCharacterStatusRequirement => CharacterStatus.GameMaster;

    /// <inheritdoc />
    protected sealed override ValueTask DoHandleCommandAsync(Player player, ChatBanCharChatCommandArgs arguments)
    {
        if (arguments.DurationMinutes <= 0)
        {
            player.ShowMessage(() => PlayerMessage.DurationMustBeLongerThan0);
            return default;
        }

        var end = player.GameContext.Clock.UtcNow.AddMinutes(arguments.DurationMinutes);
        return StoredAccounts.ChangeByCharacterNameAsync(player, arguments.CharacterName, x => x.ChatBanUntil = end, target =>
        {
            if (target is not null)
            {
                Show(target, () => PlayerMessage.YouAreChatBanned, arguments.DurationMinutes);
            }

            ActivityLogEmitter.EmitAdminNotice(player, this.Key, target?.Account?.LoginName, arguments.CharacterName, details: $"DurationMinutes={arguments.DurationMinutes}");
            Show(player, () => PlayerMessage.AccountChatBannedResult, this.Key, arguments.CharacterName, arguments.DurationMinutes);
            return default;
        });
    }
}
