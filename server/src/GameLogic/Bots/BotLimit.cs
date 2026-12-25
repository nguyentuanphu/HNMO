// <copyright file="BotLimit.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

/// <summary>
/// The number of bots of a host who hasn't linked an account: at most <see cref="MaximumWithoutAccount"/>. The bot accounts
/// which exist already are kept; they come online again after the host linked an account and the bots start anew.
/// </summary>
public static class BotLimit
{
    /// <summary>The highest number of bots without a linked account.</summary>
    public const int MaximumWithoutAccount = 10;

    /// <summary>
    /// Gets a value indicating whether the host has to link an account before there can be more bots.
    /// </summary>
    public static bool IsLimited => !LinkCheck();

    /// <summary>
    /// Gets or sets the check whether the host linked an account.
    /// </summary>
    internal static Func<bool> LinkCheck { get; set; } = IsHostLinked;

    /// <summary>
    /// Gets the number of bot accounts which may be online.
    /// </summary>
    /// <param name="accounts">The number of accounts which the host wants.</param>
    /// <param name="charactersPerAccount">The number of bots of each account.</param>
    /// <returns>The number of accounts.</returns>
    public static int GetAccounts(int accounts, int charactersPerAccount)
        => IsLimited ? Math.Min(accounts, MaximumWithoutAccount / Math.Max(charactersPerAccount, 1)) : accounts;

    /// <summary>
    /// Determines whether the host linked an account, without asking the hub.
    /// </summary>
    /// <returns><c>true</c>, if it did.</returns>
    internal static bool IsHostLinked() => DeveloperHub.IsHostLinkedToHub().IsLinked;
}
