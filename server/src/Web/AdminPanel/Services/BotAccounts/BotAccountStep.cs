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

    /// <summary>Three of them make a party and leave it.</summary>
    Party,

    /// <summary>One uses a jewel on an item.</summary>
    Jewel,

    /// <summary>Two want the same item from the store of the third at the same moment.</summary>
    Store,

    /// <summary>One buys in the cash shop with its coins.</summary>
    CashShop,

    /// <summary>One founds a guild, another one joins.</summary>
    Guild,

    /// <summary>The fourth does the first quests of its class.</summary>
    Quest,

    /// <summary>They log out, and what is saved is compared.</summary>
    LogOut,

    /// <summary>They come back, and one takes the things out of the vault.</summary>
    ComeBack,

    /// <summary>The member leaves the guild, and its master ends it.</summary>
    LeaveGuild,

    /// <summary>One loses its connection in the middle of a trade.</summary>
    LostConnection,

    /// <summary>The accounts are removed.</summary>
    RemoveAccounts,
}
