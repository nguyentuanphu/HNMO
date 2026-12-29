// <copyright file="EscrowPayments.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>The payments of buyers which are being taken, sharing the store of the contracts.</summary>
/// <param name="store">The store.</param>
public sealed class EscrowPayments(EscrowStore store)
{
    /// <summary>Records a payment before it is taken. An attempt which stopped is taken over by its repeated request.</summary>
    /// <param name="payment">The payment.</param>
    /// <returns><c>true</c>, if it may be taken; <c>false</c>, if the attempt is running or its payment went back to the buyer.</returns>
    public bool TryBegin(EscrowPendingPayment payment)
    {
        ArgumentNullException.ThrowIfNull(payment);
        return store.Mutate(data =>
        {
            Prune(data);
            if (Find(data, payment.Scope) is { } existing)
            {
                if (existing.Refunded || PayoutClaims.IsRunning(existing.AttemptId))
                {
                    return (false, false);
                }

                existing.AttemptId = payment.AttemptId;
                return (true, true);
            }

            data.PendingPayments.Add(payment);
            return (true, true);
        });
    }

    /// <summary>Forgets a payment which certainly wasn't taken, or which was already put back.</summary>
    /// <param name="scope">The scope of the attempt.</param>
    public void Drop(string scope) => store.Mutate(data =>
    {
        var changed = data.PendingPayments.RemoveAll(p => IsScope(p, scope) && !p.Refunded) > 0;
        return (changed, changed);
    });

    /// <summary>Gives a payment which was taken for a contract that can't be completed back to the buyer, once.</summary>
    /// <param name="scope">The scope of the attempt.</param>
    /// <param name="utcNow">The time.</param>
    /// <returns><c>true</c>, if it waits for the buyer now.</returns>
    public bool Refund(string scope, DateTime utcNow) => store.Mutate(data =>
    {
        if (Find(data, scope) is not { Refunded: false } payment)
        {
            return (false, false);
        }

        var delivery = new EscrowOwedDelivery
        {
            ContractId = payment.ContractId,
            RecipientLogin = payment.BuyerLogin,
            ReasonEn = $"Payment for escrow contract {payment.ContractId} returned",
            ReasonVi = $"Hoàn tiền hợp đồng ký gửi {payment.ContractId}",
            CreatedAtUtc = utcNow,
        };
        if (payment.Currency == EscrowCurrency.Zen)
        {
            delivery.Zen = payment.Amount;
        }
        else if (payment.Currency is >= EscrowCurrency.JewelBless and <= EscrowCurrency.JewelLife)
        {
            delivery.Jewels = [new EscrowJewelLine { JewelKey = payment.Currency.ToString(), Quantity = (int)Math.Min(int.MaxValue, payment.Amount) }];
        }
        else
        {
            delivery.CoinCurrency = payment.Currency;
            delivery.Coins = payment.Amount;
        }

        data.OwedDeliveries.Add(delivery);
        payment.Refunded = true;
        payment.AttemptId = string.Empty;
        Prune(data);
        return (true, true);
    });

    /// <summary>Gets the payments of a buyer whose attempt isn't running anymore and which aren't settled yet.</summary>
    /// <param name="buyerLogin">The login name of the buyer.</param>
    /// <returns>The payments.</returns>
    public IReadOnlyList<EscrowPendingPayment> PeekUnsettled(string buyerLogin) => store.Read(data => data.PendingPayments
        .Where(p => !p.Refunded
            && !PayoutClaims.IsRunning(p.AttemptId)
            && string.Equals(p.BuyerLogin, buyerLogin, StringComparison.OrdinalIgnoreCase))
        .ToList());

    /// <summary>Forgets the payments which went back to the buyer, once their contract is closed.</summary>
    /// <param name="data">The data.</param>
    internal static void Prune(EscrowStoreData data) => data.PendingPayments.RemoveAll(p => p.Refunded
        && data.Contracts.FirstOrDefault(c => string.Equals(c.ContractId, p.ContractId, StringComparison.OrdinalIgnoreCase))
            is null or { Status: EscrowContractStatus.Completed or EscrowContractStatus.Cancelled or EscrowContractStatus.Expired });

    private static EscrowPendingPayment? Find(EscrowStoreData data, string scope)
        => data.PendingPayments.FirstOrDefault(p => IsScope(p, scope));

    private static bool IsScope(EscrowPendingPayment payment, string scope)
        => string.Equals(payment.Scope, scope, StringComparison.Ordinal);
}
