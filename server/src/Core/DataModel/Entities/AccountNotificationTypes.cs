// <copyright file="AccountNotificationTypes.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Entities;

/// <summary>
/// The types of notifications for an account.
/// </summary>
[Flags]
public enum AccountNotificationTypes
{
    /// <summary>No notification.</summary>
    None = 0,

    /// <summary>An attempt to log in.</summary>
    LoginAttempt = 1,

    /// <summary>A received letter.</summary>
    LetterReceived = 2,

    /// <summary>A friend who is online.</summary>
    FriendOnline = 4,
}
