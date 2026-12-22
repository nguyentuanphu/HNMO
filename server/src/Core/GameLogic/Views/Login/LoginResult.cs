// <copyright file="LoginResult.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Login;

/// <summary>
/// The results of the login.
/// </summary>
public enum LoginResult : byte
{
    /// <summary>The password is wrong.</summary>
    InvalidPassword = 0,

    /// <summary>The player is logged in.</summary>
    Ok = 1,

    /// <summary>There is no such account.</summary>
    AccountInvalid = 2,

    /// <summary>The account is already in the game.</summary>
    AccountAlreadyConnected = 3,

    /// <summary>The server is full.</summary>
    ServerIsFull = 4,

    /// <summary>The account is blocked.</summary>
    AccountBlocked = 5,

    /// <summary>The client has the wrong version.</summary>
    WrongVersion = 6,

    /// <summary>There was an error in the connection.</summary>
    ConnectionError = 7,

    /// <summary>There were too many failed logins, so that the login is locked.</summary>
    ConnectionClosed3Fails = 8,

    /// <summary>There is no payment information.</summary>
    NoChargeInfo = 9,

    /// <summary>The term of the subscription is over.</summary>
    SubscriptionTermOver = 10,

    /// <summary>The time of the subscription is over.</summary>
    SubscriptionTimeOver = 11,

    /// <summary>Only players over 15 years can play.</summary>
    OnlyPlayersOver15Yrs = 0x11,

    /// <summary>The account is blocked for a while.</summary>
    TemporaryBlocked = 0x0E,

    /// <summary>Players of this country can't play.</summary>
    BadCountry = 0xD2,
}
