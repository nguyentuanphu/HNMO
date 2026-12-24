// <copyright file="AccountNotificationKeywords.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.AccountLinking;

using HNMO.DataModel.Entities;

/// <summary>The words with which players switch notifications on and off.</summary>
/// <remarks>Unconfirmed: the names of the members besides <see cref="Format"/>.</remarks>
public static class AccountNotificationKeywords
{
    private static readonly (AccountNotificationTypes Type, string Word)[] Words =
    [
        (AccountNotificationTypes.LoginAttempt, "login"),
        (AccountNotificationTypes.LetterReceived, "letter"),
        (AccountNotificationTypes.FriendOnline, "friend"),
    ];

    /// <summary>Finds a kind of notification.</summary>
    /// <param name="word">The word.</param>
    /// <returns>The kind; <c>null</c> if the word is unknown.</returns>
    public static AccountNotificationTypes? Find(string? word) => Words.FirstOrDefault(x => x.Word == word) is { Word: not null } found ? found.Type : null;

    /// <summary>Lists the words of the kinds which are switched on.</summary>
    /// <param name="types">The kinds.</param>
    /// <returns>The words; "-" without any.</returns>
    public static string Format(AccountNotificationTypes types)
    {
        var words = string.Join(", ", Words.Where(x => types.HasFlag(x.Type)).Select(x => x.Word));
        return words.Length > 0 ? words : "-";
    }
}
