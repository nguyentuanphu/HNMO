// <copyright file="BotAccountBelongings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services.BotAccounts;

using HNMO.Interfaces;

/// <summary>
/// What an account owns, as the saved data or the game says.
/// </summary>
/// <param name="Bag">The items of the bag and the worn ones.</param>
/// <param name="Money">The zen in the bag.</param>
/// <param name="Vault">The items of the vault.</param>
/// <param name="VaultMoney">The zen in the vault.</param>
internal sealed record BotAccountBelongings(IReadOnlyList<BotAccountItem> Bag, long Money, IReadOnlyList<BotAccountItem> Vault, long VaultMoney)
{
    /// <summary>Gets the points which the character can still spend.</summary>
    public int Points { get; init; }

    /// <summary>Gets the number of the class.</summary>
    public int Class { get; init; }

    /// <summary>Gets the position in the guild; <c>null</c> without a guild.</summary>
    public GuildPosition? Guild { get; init; }

    /// <summary>Gets the WCoinC; <c>null</c>, if it isn't known.</summary>
    public long? Coins { get; init; }

    /// <summary>
    /// Finds what is different.
    /// </summary>
    /// <param name="other">What to compare with.</param>
    /// <returns>The differences; empty when both are the same.</returns>
    public IReadOnlyList<string> FindDifferences(BotAccountBelongings other)
    {
        var result = new List<string>();
        AddItems("bag", this.Bag, other.Bag);
        AddItems("vault", this.Vault, other.Vault);
        Add("bag: zen", this.Money, other.Money);
        Add("vault: zen", this.VaultMoney, other.VaultMoney);
        Add("points", this.Points, other.Points);
        Add("class", this.Class, other.Class);
        Add("guild", this.Guild, other.Guild);
        if (this.Coins is not null && other.Coins is not null)
        {
            Add("coins", this.Coins, other.Coins);
        }

        return result;

        void AddItems(string place, IReadOnlyList<BotAccountItem> mine, IReadOnlyList<BotAccountItem> theirs)
        {
            result.AddRange(mine.Except(theirs).Select(i => $"{place}: -{i}"));
            result.AddRange(theirs.Except(mine).Select(i => $"{place}: +{i}"));
        }

        void Add(string name, object? mine, object? theirs)
        {
            if (!Equals(mine, theirs))
            {
                result.Add($"{name} {mine ?? "-"} -> {theirs ?? "-"}");
            }
        }
    }
}
