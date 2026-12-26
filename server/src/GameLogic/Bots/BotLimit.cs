// <copyright file="BotLimit.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using HNMO.Integrity;

/// <summary>
/// The number of bots this host may have in a season, see <see cref="HostFeatureRules.BotLimit"/>. The bot accounts which
/// exist already are kept; they come online again when the limit ends and the bots start anew.
/// </summary>
public static class BotLimit
{
    /// <summary>Gets a value indicating whether this host can't have as many bots as it likes.</summary>
    public static bool IsLimited => Maximum is not null;

    /// <summary>Gets the highest number of bots which can be online; <c>null</c>, if there is no limit.</summary>
    public static int? Maximum => MaximumForTests is { } test ? test() : FromRules(HostFeatureSource.Current());

    /// <summary>Gets or sets the limit which is used instead of the one of the host's rules (tests).</summary>
    internal static Func<int?>? MaximumForTests { get; set; }

    /// <summary>
    /// Gets the number of bot accounts which may be online.
    /// </summary>
    /// <param name="accounts">The number of accounts which the host wants.</param>
    /// <param name="charactersPerAccount">The number of bots of each account.</param>
    /// <returns>The number of accounts.</returns>
    public static int GetAccounts(int accounts, int charactersPerAccount)
        => Maximum is { } most ? Math.Min(accounts, most / Math.Max(charactersPerAccount, 1)) : accounts;

    /// <summary>Gets the limit of the host's rules.</summary>
    /// <param name="rules">The rules; <c>null</c>, if nothing is held back.</param>
    /// <returns>The highest number of bots; <c>null</c>, if there is no limit.</returns>
    internal static int? FromRules(HostFeatureRules? rules)
        => rules is null ? null : rules.IsAllowed(HostFeatureKeys.Bots) ? rules.BotLimit : 0;
}
