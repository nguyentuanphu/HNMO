// <copyright file="MoneyLimit.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

/// <summary>
/// The maximum money in the inventory of a character.
/// </summary>
/// <param name="Maximum">The limit.</param>
/// <param name="Clamps">
/// Whether a payment above the limit is cut, so that the rest is lost. Otherwise such a payment fails completely.
/// </param>
public sealed record MoneyLimit(int Maximum, bool Clamps)
{
    /// <summary>
    /// Gets what a character receives of a share. Nothing of it goes to other characters, and when nobody receives
    /// anything, money on the ground stays there.
    /// </summary>
    /// <param name="share">The share.</param>
    /// <param name="moneyRate">The money rate of the character.</param>
    /// <param name="currentMoney">The money the character has.</param>
    /// <returns>
    /// The money to add. 0 means that the payment failed, or that it succeeded without anything to add.
    /// </returns>
    public int GetPayment(uint share, float moneyRate, int currentMoney)
    {
        var payment = Math.Clamp((long)(share * (double)moneyRate), 0, int.MaxValue);
        var space = Math.Max(0, (long)this.Maximum - currentMoney);
        if (payment > space)
        {
            payment = this.Clamps ? space : 0;
        }

        return (int)payment;
    }
}
