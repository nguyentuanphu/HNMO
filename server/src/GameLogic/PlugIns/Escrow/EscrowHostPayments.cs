// <copyright file="EscrowHostPayments.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

using System.IO;
using System.Text.Json;
using HNMO.Interfaces;

/// <summary>
/// The payment services report to the Shared Host, but an escrow contract belongs to its season. The Shared Host finds the
/// season with the contract and writes the payment down for it; the season carries it out.
/// </summary>
public static class EscrowHostPayments
{
    /// <summary>Writes a payment down for the season which has its contract.</summary>
    /// <param name="memo">The message of the transfer.</param>
    /// <param name="amountVnd">The amount.</param>
    /// <param name="externalId">The id of the payment service.</param>
    /// <param name="nowUtc">The time.</param>
    /// <param name="stateFile">The state file; <c>null</c> for the default.</param>
    /// <returns><c>false</c>, when no season waits for it: then the host has to look at it.</returns>
    public static bool TryHandOver(string memo, long amountVnd, string externalId, DateTime nowUtc, string? stateFile = null)
    {
        var reference = EscrowHostVndEngine.ExtractHnmoReference(memo);
        if (string.IsNullOrEmpty(reference))
        {
            return false;
        }

        foreach (var season in HnmoSeasonInstance.AllSeasons.Select(static s => s.Key))
        {
            if (IsExpected(season, reference, amountVnd, stateFile))
            {
                BankTopUpOutbox.Add(
                    HnmoStateOwnership.PaidEscrowSection,
                    new BankPaidEntry { Reference = externalId, Season = season, AmountVnd = amountVnd, Note = memo, PaidUtc = nowUtc },
                    stateFile);
                return true;
            }
        }

        return false;
    }

    /// <summary>Carries out the payments which the Shared Host wrote down for this season, each once.</summary>
    /// <param name="engine">The engine of the season.</param>
    /// <param name="store">The store of the season.</param>
    /// <param name="paid">The payments of this season.</param>
    /// <param name="nowUtc">The time.</param>
    /// <returns>The payments which were carried out now, with the result and the contract.</returns>
    public static IReadOnlyList<(BankPaidEntry Payment, string Result, EscrowContract? Contract)> CarryOut(
        EscrowHostVndEngine engine,
        EscrowStore store,
        IReadOnlyList<BankPaidEntry> paid,
        DateTime nowUtc)
    {
        var done = store.Read(static data => data.CarriedOutHostPayments.ToHashSet(StringComparer.OrdinalIgnoreCase));
        var results = new List<(BankPaidEntry, string, EscrowContract?)>();
        foreach (var payment in paid.Where(p => !done.Contains(p.Reference)))
        {
            var (result, contract) = engine.ConfirmHostPaymentReceived(payment.Note, payment.AmountVnd, payment.Reference, nowUtc);
            if (result == "HostVndDisabledOrUnacknowledged")
            {
                // It waits until the host switches it on again.
                continue;
            }

            store.Mutate(data =>
            {
                if (result is not ("Ok" or "AlreadyProcessed" or "LatePaymentRefundOwed" or "ItemBound")
                    && data.Contracts.FirstOrDefault(c => c.ContractId == contract?.ContractId) is { HostVnd: { } payout })
                {
                    // It ended while the payment was on its way: the money goes back.
                    payout.PayoutStatus = "RefundOwed";
                    payout.PaidAtUtc ??= nowUtc;
                    payout.PaymentTxId = payment.Reference;
                }

                data.CarriedOutHostPayments.Add(payment.Reference);
                return (true, true);
            });
            results.Add((payment, result, contract));
        }

        return results;
    }

    private static bool IsExpected(string season, string reference, long amountVnd, string? stateFile)
    {
        var path = HnmoStateStore.ResolveRealmStateFilePath(stateFile ?? HnmoStateStore.StateFileName, season);
        if (path is null || !File.Exists(path) || HnmoStateStore.TryReadSections(path) is not { } sections || !sections.TryGetValue("escrow", out var section))
        {
            return false;
        }

        var contracts = section.Deserialize<EscrowStoreData>()?.Contracts ?? [];
        return contracts.Any(c => c.HostVnd is { } host
            && ((string.Equals(host.PaymentReference, reference, StringComparison.OrdinalIgnoreCase)
                    && (host.PaidAtUtc is not null || (c.Status == EscrowContractStatus.ReservedForPayment && amountVnd >= c.PriceAmount)))
                || host.SupersededPaymentReferences.Contains(reference, StringComparer.OrdinalIgnoreCase)));
    }
}
