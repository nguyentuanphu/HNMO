// <copyright file="BotAccountStep.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services.BotAccounts;

/// <summary>
/// A part of the test with real accounts.
/// </summary>
public enum BotAccountStep
{
    /// <summary>The accounts are made.</summary>
    MakeAccounts,

    /// <summary>They sign in through the game port and see what they own.</summary>
    SignIn,

    /// <summary>One puts an item and zen into the vault.</summary>
    Vault,

    /// <summary>They trade items and zen.</summary>
    Trade,

    /// <summary>One mixes at the Chaos Goblin.</summary>
    Mix,

    /// <summary>They log out, and what is saved is compared.</summary>
    LogOut,

    /// <summary>They come back, and one takes the things out of the vault.</summary>
    ComeBack,

    /// <summary>One loses its connection in the middle of a trade.</summary>
    LostConnection,

    /// <summary>The accounts are removed.</summary>
    RemoveAccounts,
}
