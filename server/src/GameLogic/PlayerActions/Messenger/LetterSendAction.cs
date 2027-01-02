// <copyright file="LetterSendAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Messenger;

using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Messenger;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// Action to send a letter to another player.
/// </summary>
public class LetterSendAction
{
    /// <summary>
    /// Sends the letter.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="receiver">The receiver.</param>
    /// <param name="message">The message.</param>
    /// <param name="title">The title.</param>
    /// <param name="rotation">The rotation.</param>
    /// <param name="animation">The animation.</param>
    /// <param name="letterId">The client side letter id.</param>
    public async ValueTask SendLetterAsync(Player player, string receiver, string message, string title, byte rotation, byte animation, uint letterId)
    {
        using var loggerScope = player.Logger.BeginScope(this.GetType());
        var sendPrice = player.GameContext.Configuration.LetterSendPrice;
        if (player.Money < sendPrice)
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.NotEnoughMoneyToSendLetter)).ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<ILetterSendResultPlugIn>(p => p.LetterSendResultAsync(LetterSendSuccess.NotEnoughMoney, letterId)).ConfigureAwait(false);
            return;
        }

        if (player.SelectedCharacter is null)
        {
            await player.InvokeViewPlugInAsync<ILetterSendResultPlugIn>(p => p.LetterSendResultAsync(LetterSendSuccess.TryAgain, letterId)).ConfigureAwait(false);
            return;
        }

        if (player.BackupInventory is not null)
        {
            // An open trade or crafting dialog keeps a backup of the money, which comes back when it's cancelled.
            var vietnamese = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
            await player.ShowBlueMessageAsync(vietnamese
                ? "Hãy đóng cửa sổ giao dịch hoặc ép đồ trước khi gửi thư."
                : "Close the trade or crafting window before sending a letter.").ConfigureAwait(false);
            await player.InvokeViewPlugInAsync<ILetterSendResultPlugIn>(p => p.LetterSendResultAsync(LetterSendSuccess.TryAgain, letterId)).ConfigureAwait(false);
            return;
        }

        LetterHeader? letter;
        var isPaid = false;
        var isSaved = false;
        try
        {
            using (var context = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration))
            {
                var maximumLetters = player.GameContext.Configuration.MaximumLetters;
                var receiverAccount = await context.GetAccountByCharacterNameAsync(receiver).ConfigureAwait(false);
                if (receiverAccount?.IsBot == true)
                {
                    // Accept letters to bots and keep them unread, capped so mailboxes cannot grow unbounded.
                    const int botMaximumLetters = 10;
                    var botLimit = maximumLetters > 0 ? Math.Min(maximumLetters, botMaximumLetters) : botMaximumLetters;
                    if (await context.GetLetterCountAsync(receiver).ConfigureAwait(false) >= botLimit)
                    {
                        await player.InvokeViewPlugInAsync<ILetterSendResultPlugIn>(p => p.LetterSendResultAsync(LetterSendSuccess.MailboxFull, letterId)).ConfigureAwait(false);
                        return;
                    }
                }
                else if (maximumLetters > 0 && await context.GetLetterCountAsync(receiver).ConfigureAwait(false) >= maximumLetters)
                {
                    // The mailbox holds as many letters as the client shows (classic: 50); more would only pile up.
                    await player.InvokeViewPlugInAsync<ILetterSendResultPlugIn>(p => p.LetterSendResultAsync(LetterSendSuccess.MailboxFull, letterId)).ConfigureAwait(false);
                    return;
                }

                letter = this.CreateLetter(context, player, receiver, message, title, rotation, animation);
                if (!await context.CanSaveLetterAsync(letter).ConfigureAwait(false))
                {
                    await player.InvokeViewPlugInAsync<ILetterSendResultPlugIn>(p => p.LetterSendResultAsync(LetterSendSuccess.ReceiverNotExists, letterId)).ConfigureAwait(false);
                    return;
                }

                // Take the postage and save the letter under the persistence lock so a concurrent map change,
                // trade, crafting dialog, or death cannot save against stale money.
                var lockedOutcome = await player.RunPersistenceExclusiveAsync(async () =>
                {
                    if (player.BackupInventory is not null)
                    {
                        return "backup";
                    }

                    isPaid = player.TryRemoveMoney(sendPrice);
                    if (!isPaid)
                    {
                        return "no_money";
                    }

                    try
                    {
                        isSaved = await context.SaveChangesAsync().ConfigureAwait(false);
                    }
                    catch
                    {
                        // Given back without a check of the maximum: it's the player's own zen.
                        player.Money += sendPrice;
                        isPaid = false;
                        throw;
                    }

                    if (!isSaved)
                    {
                        player.Money += sendPrice;
                        isPaid = false;
                    }

                    return isSaved ? "saved" : "not_saved";
                }).ConfigureAwait(false);

                if (lockedOutcome == "backup")
                {
                    var vietnamese = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
                    await player.ShowBlueMessageAsync(vietnamese
                        ? "Hãy đóng cửa sổ giao dịch hoặc ép đồ trước khi gửi thư."
                        : "Close the trade or crafting window before sending a letter.").ConfigureAwait(false);
                    await player.InvokeViewPlugInAsync<ILetterSendResultPlugIn>(p => p.LetterSendResultAsync(LetterSendSuccess.TryAgain, letterId)).ConfigureAwait(false);
                    return;
                }

                if (lockedOutcome == "no_money")
                {
                    await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.NotEnoughMoneyToSendLetter)).ConfigureAwait(false);
                    await player.InvokeViewPlugInAsync<ILetterSendResultPlugIn>(p => p.LetterSendResultAsync(LetterSendSuccess.NotEnoughMoney, letterId)).ConfigureAwait(false);
                    return;
                }
            }

            if (!isSaved)
            {
                throw new InvalidOperationException("The letter couldn't be saved.");
            }

            await player.InvokeViewPlugInAsync<ILetterSendResultPlugIn>(p => p.LetterSendResultAsync(LetterSendSuccess.Success, letterId)).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            player.Logger.LogError(ex, "Unexpected error when trying to send a letter");
            if (isPaid && !isSaved)
            {
                // Given back without a check of the maximum: it's the player's own zen.
                player.Money += sendPrice;
            }

            await player.InvokeViewPlugInAsync<ILetterSendResultPlugIn>(p => p.LetterSendResultAsync(LetterSendSuccess.TryAgain, letterId)).ConfigureAwait(false);
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.ErrorDuringSendingLetter)).ConfigureAwait(false);
            return;
        }

        // Try to forward it to the player, if he is online
        if (player.GameContext is IGameServerContext gameServerContext)
        {
            await gameServerContext.FriendServer.ForwardLetterAsync(letter).ConfigureAwait(false);

            // E.g. the Discord bot can notify the receiver.
            await gameServerContext.EventPublisher.GameEventAsync(new LetterReceivedEvent(gameServerContext.Id, DateTime.UtcNow, letter.ReceiverName ?? receiver, letter.SenderName ?? player.Name, letter.Subject ?? string.Empty)).ConfigureAwait(false);
        }
    }

    private LetterHeader CreateLetter(IContext context, Player player, string receiver, string message, string title, byte rotation, byte animation)
    {
        var letterHeader = context.CreateNew<LetterHeader>();
        letterHeader.LetterDate = DateTime.UtcNow;
        letterHeader.SenderName = player.SelectedCharacter!.Name;
        letterHeader.ReceiverName = receiver;
        letterHeader.Subject = title;

        var letterBody = context.CreateNew<LetterBody>();
        letterBody.Header = letterHeader;
        letterBody.Message = message;
        letterBody.SenderAppearance = context.CreateNew<AppearanceData>();
        letterBody.SenderAppearance.CharacterClass = player.AppearanceData.CharacterClass;
        player.AppearanceData.EquippedItems.Select(i => i.MakePersistent(context, player.GameContext.Configuration)).ForEach(letterBody.SenderAppearance.EquippedItems.Add);
        letterBody.Rotation = rotation;
        letterBody.Animation = animation;
        return letterHeader;
    }
}