// <copyright file="ChatMessageCommandProcessor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Chat;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.ChatCommands;
using HNMO.GameLogic.Properties;
using Microsoft.Extensions.Logging;

/// <summary>Does what a player writes as a command.</summary>
public class ChatMessageCommandProcessor : IChatMessageProcessor
{
    /// <summary>Initializes a new instance of the <see cref="ChatMessageCommandProcessor"/> class.</summary>
    public ChatMessageCommandProcessor()
    {
    }

    /// <inheritdoc />
    public async ValueTask ProcessMessageAsync(Player sender, (string Message, string PlayerName) content)
    {
        var (message, context) = (content.Message, sender.GameContext);
        if (context.PlugInManager.GetStrategy<string, IChatCommandPlugIn>(message.Split(' ')[0]) is not { } command || sender.SelectedCharacter is not { } character)
        {
            return;
        }

        var isForGameMasters = command.MinCharacterStatusRequirement >= CharacterStatus.GameMaster;
        if (character.CharacterStatus < command.MinCharacterStatusRequirement)
        {
            sender.Logger.LogWarning("{Name} can't use the command {Command}.", character.Name, command.Key);
            if (isForGameMasters)
            {
                context.ChatRules.NoteRefusal(sender, command, message);
            }

            return;
        }

        if (isForGameMasters)
        {
            if (!await context.ChatRules.MayUseAsync(sender, command, message).ConfigureAwait(false))
            {
                return;
            }
        }
        else if (await context.Restrictions.RefuseInRealmAsync(sender, RestrictedAction.Command).ConfigureAwait(false))
        {
            return;
        }
        else if (sender.BackupInventory is not null)
        {
            sender.ShowMessage(() => PlayerMessage.CloseWindowBeforeCommand);
            return;
        }

        await command.HandleCommandAsync(sender, message).ConfigureAwait(false);
    }
}
