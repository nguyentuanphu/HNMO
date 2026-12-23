// <copyright file="PlayerViews.Social.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Players;

using HNMO.DataModel.Entities;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Messenger;

/// <content>What the client is told about chatting, friends and letters.</content>
internal sealed partial class PlayerViews : IChatViewPlugIn, IFriendAddedPlugIn, IFriendDeletedPlugIn, IShowFriendInvitationResultPlugIn, ILetterSendResultPlugIn, IShowLetterPlugIn, ILetterDeletedPlugIn
{
    /// <inheritdoc />
    public ValueTask ChatMessageAsync(string message, string sender, ChatMessageType type) => this.Write($"{type} {sender}: {message}");

    /// <inheritdoc />
    public ValueTask FriendAddedAsync(string friendName) => this.Write($"friend {friendName}");

    /// <inheritdoc />
    public ValueTask FriendDeletedAsync(string deletedFriend) => this.Write($"no friend {deletedFriend}");

    /// <inheritdoc />
    public ValueTask ShowFriendInvitationResultAsync(bool result, uint requestId) => this.Write($"invited {result} {requestId}");

    /// <inheritdoc />
    public ValueTask LetterSendResultAsync(LetterSendSuccess success, uint letterId) => this.Write($"letter {letterId} {success}");

    /// <inheritdoc />
    public ValueTask ShowLetterAsync(LetterBody letterBody) => this.Write($"letter from {letterBody.Header!.SenderName}: {letterBody.Message}");

    /// <inheritdoc />
    public ValueTask LetterDeletedAsync(ushort letterIndex) => this.Write($"no letter {letterIndex}");
}
