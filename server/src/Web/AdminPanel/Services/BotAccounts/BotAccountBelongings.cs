// <copyright file="BotAccountBelongings.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services.BotAccounts;

/// <summary>
/// What an account owns, as the saved data or the game says.
/// </summary>
/// <param name="Bag">The items of the bag and the worn ones.</param>
/// <param name="Money">The zen in the bag.</param>
/// <param name="Vault">The items of the vault.</param>
/// <param name="VaultMoney">The zen in the vault.</param>
internal sealed record BotAccountBelongings(IReadOnlyList<BotAccountItem> Bag, long Money, IReadOnlyList<BotAccountItem> Vault, long VaultMoney)
{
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
        AddMoney("bag", this.Money, other.Money);
        AddMoney("vault", this.VaultMoney, other.VaultMoney);
        return result;

        void AddItems(string place, IReadOnlyList<BotAccountItem> mine, IReadOnlyList<BotAccountItem> theirs)
        {
            result.AddRange(mine.Except(theirs).Select(i => $"{place}: -{i}"));
            result.AddRange(theirs.Except(mine).Select(i => $"{place}: +{i}"));
        }

        void AddMoney(string place, long mine, long theirs)
        {
            if (mine != theirs)
            {
                result.Add($"{place}: zen {mine} -> {theirs}");
            }
        }
    }
}
