// <copyright file="LetterSendAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Messenger;

using System.Text;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Messenger;
using HNMO.Interfaces;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>Sends letters.</summary>
public class LetterSendAction
{
    /// <summary>The length of a title in the message of the client.</summary>
    private const int MaximumTitleLength = 60;

    /// <summary>Missing: the real limit. This is an own choice.</summary>
    private const int MaximumMessageLength = 1000;

    /// <summary>Sends a letter.</summary>
    /// <param name="player">The player.</param>
    /// <param name="receiver">The name of the one who gets it.</param>
    /// <param name="message">The text.</param>
    /// <param name="title">The title.</param>
    /// <param name="rotation">Where the picture of the sender looks to.</param>
    /// <param name="animation">What the picture of the sender does.</param>
    /// <param name="letterId">The number by which the client knows what it has asked for.</param>
    /// <returns>The task.</returns>
    public async ValueTask SendLetterAsync(Player player, string receiver, string message, string title, byte rotation, byte animation, uint letterId)
    {
        if (player.SelectedCharacter is not { } character || player.GameContext is not IGameServerContext context)
        {
            return;
        }

        var result = LetterSendSuccess.TryAgain;
        if (Encoding.UTF8.GetByteCount(title) > MaximumTitleLength || Encoding.UTF8.GetByteCount(message) > MaximumMessageLength)
        {
            player.ShowMessage(() => PlayerMessage.LetterInvalid);
        }
        else
        {
            result = await TrySendAsync(player, context, (character.Name, receiver, message, title, rotation, animation)).ConfigureAwait(false);
        }

        player.Show<ILetterSendResultPlugIn>(x => x.LetterSendResultAsync(result, letterId));
    }

    private static async ValueTask<(LetterHeader? Header, LetterBody? Body, bool Saved, bool OutcomeUnknown)> SaveWithSenderProgressAsync(Player player, (string Sender, string Receiver, string Message, string Title, byte Rotation, byte Animation) content)
    {
        var letter = player.PersistenceContext.CreateNew<LetterHeader>();
        (letter.SenderName, letter.ReceiverName, letter.Subject) = (content.Sender, content.Receiver, content.Title);
        letter.LetterDate = player.GameContext.Clock.UtcNow;
        if (!await player.PersistenceContext.CanSaveLetterAsync(letter).ConfigureAwait(false))
        {
            return (letter, null, false, false);
        }

        var body = player.PersistenceContext.CreateNew<LetterBody>();
        (body.Header, body.Message, body.Rotation, body.Animation) = (letter, content.Message, content.Rotation, content.Animation);
        body.SenderAppearance = CharacterAppearance.CreateFor(player, player.PersistenceContext);

        // Save the letter and the sender's Zen deduction together in the sender's persistence context.
        var saveResult = await player.TrySaveProgressAsync().ConfigureAwait(false);
        return (letter, body, saveResult == true, saveResult is null);
    }

    /// <summary>Takes the money, which the client is shown, saves the letter and tells the receiver.</summary>
    /// <remarks>Unconfirmed: the order of the checks, and that a letter to the own character is possible.</remarks>
    private static async ValueTask<LetterSendSuccess> TrySendAsync(Player player, IGameServerContext context, (string Sender, string Receiver, string Message, string Title, byte Rotation, byte Animation) content)
    {
        var price = Math.Max(context.Configuration.LetterSendPrice, 0);
        if (player.Money < price)
        {
            return ShowMissingMoney(player);
        }

        using (var names = context.PersistenceContextProvider.CreateNewFriendServerContext())
        {
            if (!await names.CharacterExistsAsync(content.Receiver).ConfigureAwait(false))
            {
                return LetterSendSuccess.ReceiverNotExists;
            }
        }

        using var storage = context.PersistenceContextProvider.CreateNewPlayerContext(context.Configuration);
        var receiverAccount = await storage.GetAccountByCharacterNameAsync(content.Receiver).ConfigureAwait(false);
        if (receiverAccount is { IsBot: true })
        {
            return LetterSendSuccess.ReceiverNotExists;
        }

        var receiverCharacterId = receiverAccount?.Characters.FirstOrDefault(c => string.Equals(c.Name, content.Receiver, StringComparison.OrdinalIgnoreCase))?.GetId() ?? Guid.Empty;
        if (context.Configuration.MaximumLetters is > 0 and var maximum && await storage.GetLetterCountAsync(content.Receiver).ConfigureAwait(false) >= maximum)
        {
            return LetterSendSuccess.MailboxFull;
        }

        // Serialize letter fee deduction, save, and refund per sender to prevent concurrent double-spend.
        return await player.RunPersistenceExclusiveAsync(async () =>
        {
            if (player.HasOfferedItems)
            {
                return ShowFailure(player);
            }

            // Paying comes before saving. Otherwise the money could be gone when the letter is on its way.
            if (!player.TryRemoveMoney(price))
            {
                return ShowMissingMoney(player);
            }

            LetterHeader? letter = null;
            LetterBody? body = null;
            var saved = false;
            var outcomeUnknown = false;
            try
            {
                (letter, body, saved, outcomeUnknown) = await SaveWithSenderProgressAsync(player, content).ConfigureAwait(false);
            }
            finally
            {
                if (!saved && !outcomeUnknown)
                {
                    if (body is not null)
                    {
                        await player.PersistenceContext.DeleteAsync(body).ConfigureAwait(false);
                    }

                    if (letter is not null)
                    {
                        await player.PersistenceContext.DeleteAsync(letter).ConfigureAwait(false);
                    }

                    if (!player.TryAddMoney(price))
                    {
                        player.Logger.LogWarning("The price of a letter couldn't be given back.");
                    }
                }
            }

            if (!saved || letter is null)
            {
                return ShowFailure(player);
            }

            await context.FriendServer.ForwardLetterAsync(letter).ConfigureAwait(false);
            await context.EventPublisher.GameEventAsync(new LetterReceivedEvent(context.Id, player.GameContext.Clock.UtcNow, receiverCharacterId, content.Receiver, content.Sender, content.Title)).ConfigureAwait(false);
            return LetterSendSuccess.Success;
        }).ConfigureAwait(false);
    }

    private static LetterSendSuccess ShowMissingMoney(Player player)
    {
        player.ShowMessage(() => PlayerMessage.NotEnoughMoneyToSendLetter);
        return LetterSendSuccess.NotEnoughMoney;
    }

    private static LetterSendSuccess ShowFailure(Player player)
    {
        player.ShowMessage(() => PlayerMessage.ErrorDuringSendingLetter);
        return LetterSendSuccess.TryAgain;
    }
}
