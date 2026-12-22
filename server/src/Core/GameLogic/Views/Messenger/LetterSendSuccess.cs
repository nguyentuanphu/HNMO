// <copyright file="LetterSendSuccess.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Views.Messenger;

/// <summary>
/// The results of sending a letter.
/// </summary>
public enum LetterSendSuccess : byte
{
    /// <summary>It failed, but can be tried again.</summary>
    TryAgain = 0,

    /// <summary>The letter was sent.</summary>
    Success = 1,

    /// <summary>The mailbox of the receiver is full.</summary>
    MailboxFull = 2,

    /// <summary>There is no such receiver.</summary>
    ReceiverNotExists = 3,

    /// <summary>Nobody can send letters to the own character.</summary>
    CantSendToYourself = 4,

    /// <summary>There is too little money.</summary>
    NotEnoughMoney = 7,
}
