// <copyright file="EscrowHostVndEngine.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

/// <summary>
/// Pure atomic rule engine for Host-mediated VND real-money escrow contracts (ROADMAP 16.2):
/// buyer pays via Host VietQR (<c>HNMO-XXXX</c>), Casso/SePay webhook or admin confirmation
/// releases goods atomically, records host VND fee in <see cref="EscrowFeeLedgerEntry"/>,
/// queues net seller payout within N days, and supports a post-delivery dispute window.
/// </summary>
public sealed partial class EscrowHostVndEngine
{
    /// <summary>Mode discriminator for Host-mediated VND contracts.</summary>
    public const string ModeName = "HostVnd";

    /// <summary>The payout status of a contract whose payment arrived while an admin held it.</summary>
    public const string PaidOnHoldStatus = "PaidOnHold";

    private const int MaxFeeLedgerEntries = 500;
    private readonly EscrowConfiguration _cfg;
    private readonly EscrowStore _store;

    /// <summary>Initializes a new instance of the <see cref="EscrowHostVndEngine"/> class.</summary>
    /// <param name="configuration">Active escrow configuration.</param>
    /// <param name="store">Persistent atomic escrow store.</param>
    public EscrowHostVndEngine(EscrowConfiguration configuration, EscrowStore store)
    {
        this._cfg = configuration ?? new EscrowConfiguration();
        this._store = store ?? throw new ArgumentNullException(nameof(store));
    }

    /// <summary>Returns whether Host-mediated VND mode is both enabled and legally acknowledged.</summary>
    /// <param name="cfg">Active configuration.</param>
    /// <returns><see langword="true"/> only when enabled and compliance-acknowledged.</returns>
    public static bool IsCompliantAndEnabled(EscrowConfiguration cfg) =>
        cfg is { Enabled: true, HostVndEnabled: true, HostVndComplianceAcknowledged: true };

    /// <summary>Computes host VND fee and net seller payout for <paramref name="priceVnd"/>.</summary>
    /// <param name="cfg">Active configuration.</param>
    /// <param name="priceVnd">Gross VND sale amount.</param>
    /// <returns>Host fee and net seller VND payout.</returns>
    public static (long HostFeeVnd, long NetSellerPayoutVnd) ComputeHostFeeVnd(EscrowConfiguration cfg, long priceVnd)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        if (priceVnd <= 0 || cfg.HostVndFeePercent <= 0)
        {
            return (0, Math.Max(0, priceVnd));
        }

        var pct = Math.Clamp(cfg.HostVndFeePercent, 0.0, 25.0);
        var fee = (long)Math.Round(priceVnd * (pct / 100.0), MidpointRounding.AwayFromZero);
        if (fee < cfg.HostVndMinFeeVnd)
        {
            fee = cfg.HostVndMinFeeVnd;
        }

        if (cfg.HostVndMaxFeeVnd > 0 && fee > cfg.HostVndMaxFeeVnd)
        {
            fee = cfg.HostVndMaxFeeVnd;
        }

        fee = Math.Clamp(fee, 0, priceVnd);
        return (fee, priceVnd - fee);
    }

    /// <summary>Extracts a normalized <c>HNMO-XXXX</c> reference token from bank transfer memo text.</summary>
    /// <param name="description">Bank transfer memo/description.</param>
    /// <returns>Normalized <c>HNMO-XXXX</c> code or empty string.</returns>
    public static string ExtractHnmoReference(string? description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return string.Empty;
        }

        var match = HnmoRefRegex().Match(description);
        if (!match.Success)
        {
            return string.Empty;
        }

        var suffix = match.Groups["code"].Value.ToUpperInvariant();
        return $"HNMO-{suffix}";
    }

    /// <summary>Builds a privacy-safe projection hiding seller payout bank details from non-seller/non-admin callers.</summary>
    /// <param name="contract">Source contract.</param>
    /// <param name="viewerLogin">Viewer login.</param>
    /// <param name="isAdmin">Whether viewer is an admin.</param>
    /// <returns>Privacy-safe projection.</returns>
    public static EscrowContract ProjectForViewer(EscrowContract contract, string viewerLogin, bool isAdmin = false)
    {
        if (contract.HostVnd is null)
        {
            return contract;
        }

        var isSeller = !string.IsNullOrWhiteSpace(viewerLogin)
            && string.Equals(contract.SellerLogin, viewerLogin, StringComparison.OrdinalIgnoreCase);
        var isBuyer = !string.IsNullOrWhiteSpace(viewerLogin)
            && string.Equals(contract.AcceptedByLogin, viewerLogin, StringComparison.OrdinalIgnoreCase);

        var showSellerBank = isAdmin || isSeller;
        var showHostPayment = isAdmin || isSeller || isBuyer;

        return new EscrowContract
        {
            ContractId = contract.ContractId,
            Mode = contract.Mode,
            Status = contract.Status,
            CreatedAtUtc = contract.CreatedAtUtc,
            CreatedAtSydney = contract.CreatedAtSydney,
            ExpiresAtUtc = contract.ExpiresAtUtc,
            ExpiresAtSydney = contract.ExpiresAtSydney,
            ClosedAtUtc = contract.ClosedAtUtc,
            SellerLogin = contract.SellerLogin,
            SellerCharacter = contract.SellerCharacter,
            TargetBuyer = contract.TargetBuyer,
            AcceptedByLogin = contract.AcceptedByLogin,
            AcceptedByCharacter = contract.AcceptedByCharacter,
            Items = contract.Items,
            EscrowedZen = contract.EscrowedZen,
            EscrowedJewels = contract.EscrowedJewels,
            PriceCurrency = contract.PriceCurrency,
            PriceAmount = contract.PriceAmount,
            FeePayer = contract.FeePayer,
            FeeAmount = contract.FeeAmount,
            BuyerTotalDebit = contract.BuyerTotalDebit,
            NetSellerProceeds = contract.NetSellerProceeds,
            Note = contract.Note,
            FrozenByAdmin = contract.FrozenByAdmin,
            AdminReason = contract.AdminReason,
            HostVnd = new EscrowHostVndDetails
            {
                SellerBankBin = showSellerBank ? contract.HostVnd.SellerBankBin : string.Empty,
                SellerBankName = contract.HostVnd.SellerBankName,
                SellerBankAccountNumber = showSellerBank ? contract.HostVnd.SellerBankAccountNumber : string.Empty,
                SellerBankAccountName = showSellerBank ? contract.HostVnd.SellerBankAccountName : string.Empty,
                HostBankBin = showHostPayment ? contract.HostVnd.HostBankBin : string.Empty,
                HostBankName = contract.HostVnd.HostBankName,
                HostBankAccountNumber = showHostPayment ? contract.HostVnd.HostBankAccountNumber : string.Empty,
                HostBankAccountName = showHostPayment ? contract.HostVnd.HostBankAccountName : string.Empty,
                PaymentReference = showHostPayment ? contract.HostVnd.PaymentReference : string.Empty,
                ReservedAtUtc = contract.HostVnd.ReservedAtUtc,
                PaymentDeadlineUtc = contract.HostVnd.PaymentDeadlineUtc,
                PaymentDeadlineSydney = contract.HostVnd.PaymentDeadlineSydney,
                PaymentTxId = contract.HostVnd.PaymentTxId,
                PaidAtUtc = contract.HostVnd.PaidAtUtc,
                DisputeWindowEndsUtc = contract.HostVnd.DisputeWindowEndsUtc,
                PayoutDueAtUtc = contract.HostVnd.PayoutDueAtUtc,
                PayoutDueAtSydney = contract.HostVnd.PayoutDueAtSydney,
                PayoutStatus = contract.HostVnd.PayoutStatus,
                HostFeeVnd = contract.HostVnd.HostFeeVnd,
                NetSellerPayoutVnd = contract.HostVnd.NetSellerPayoutVnd,
                PayoutPaidAtUtc = contract.HostVnd.PayoutPaidAtUtc,
                PayoutReference = contract.HostVnd.PayoutReference,
                DisputeReason = contract.HostVnd.DisputeReason,
                DisputeResolution = contract.HostVnd.DisputeResolution,
            },
        };
    }

    /// <summary>Creates a Host-mediated VND escrow contract atomically.</summary>
    /// <param name="sellerLogin">Seller account login.</param>
    /// <param name="sellerCharacter">Seller character name.</param>
    /// <param name="targetBuyer">Optional target buyer.</param>
    /// <param name="items">Escrowed items.</param>
    /// <param name="escrowedZen">Escrowed Zen.</param>
    /// <param name="escrowedJewels">Escrowed jewels.</param>
    /// <param name="priceVnd">Asking VND price.</param>
    /// <param name="sellerBankBin">Seller payout NAPAS BIN.</param>
    /// <param name="sellerBankName">Seller bank label.</param>
    /// <param name="sellerBankAccountNumber">Seller payout account number.</param>
    /// <param name="sellerBankAccountName">Seller payout holder name.</param>
    /// <param name="deadlineHours">Listing expiry hours.</param>
    /// <param name="confirmHighValue">High-value confirmation flag.</param>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <returns>Error code and created contract.</returns>
    public (string Error, EscrowContract? Contract) CreateHostVndContract(
        string sellerLogin,
        string sellerCharacter,
        string? targetBuyer,
        IReadOnlyList<EscrowItemSnapshot>? items,
        long escrowedZen,
        IReadOnlyList<EscrowJewelLine>? escrowedJewels,
        long priceVnd,
        string sellerBankBin,
        string sellerBankName,
        string sellerBankAccountNumber,
        string sellerBankAccountName,
        int deadlineHours,
        bool confirmHighValue,
        DateTime utcNow)
    {
        if (!IsCompliantAndEnabled(this._cfg))
        {
            return ("HostVndDisabledOrUnacknowledged", null);
        }

        if (string.IsNullOrWhiteSpace(sellerLogin))
        {
            return ("NotAuthenticated", null);
        }

        if (priceVnd < 1000)
        {
            return ("InvalidVndPrice", null);
        }

        if (string.IsNullOrWhiteSpace(sellerBankBin) || string.IsNullOrWhiteSpace(sellerBankAccountNumber) || string.IsNullOrWhiteSpace(sellerBankAccountName))
        {
            return ("MissingBankDetails", null);
        }

        if (string.IsNullOrWhiteSpace(this._cfg.HostVndBankAccountNumber))
        {
            return ("HostBankNotConfigured", null);
        }

        var itemList = items?.ToList() ?? [];
        var jewelList = escrowedJewels?.Where(j => j.Quantity > 0).ToList() ?? [];
        if (itemList.Count == 0 && escrowedZen <= 0 && jewelList.Count == 0)
        {
            return ("EmptyGoods", null);
        }

        foreach (var it in itemList)
        {
            if (EscrowEngine.IsBannedItem(this._cfg, it.Group, it.Number, it.NameEn))
            {
                return ("BannedItem", null);
            }
        }

        var trimmedBuyer = (targetBuyer ?? string.Empty).Trim();
        if (string.Equals(trimmedBuyer, sellerLogin, StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmedBuyer, sellerCharacter, StringComparison.OrdinalIgnoreCase))
        {
            return ("SelfTargetNotAllowed", null);
        }

        if (priceVnd >= 1_000_000 && !confirmHighValue)
        {
            return ("NeedsHighValueConfirmation", null);
        }

        var (fee, netPayout) = ComputeHostFeeVnd(this._cfg, priceVnd);
        var effectiveDeadline = Math.Clamp(
            deadlineHours <= 0 ? this._cfg.DefaultDeadlineHours : deadlineHours,
            1,
            Math.Max(1, this._cfg.MaxDeadlineHours));
        var expiresAt = utcNow.AddHours(effectiveDeadline);

        return this._store.Mutate(data =>
        {
            var openCount = data.Contracts.Count(c =>
                c.Status is EscrowContractStatus.Open or EscrowContractStatus.ReservedForPayment
                && string.Equals(c.SellerLogin, sellerLogin, StringComparison.OrdinalIgnoreCase));
            if (openCount >= Math.Max(1, this._cfg.MaxOpenContractsPerAccount))
            {
                return (false, ("TooManyOpenContracts", (EscrowContract?)null));
            }

            var contract = new EscrowContract
            {
                ContractId = "HV-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
                Mode = ModeName,
                Status = EscrowContractStatus.Open,
                CreatedAtUtc = utcNow,
                CreatedAtSydney = EscrowEngine.ToSydneyText(utcNow),
                ExpiresAtUtc = expiresAt,
                ExpiresAtSydney = EscrowEngine.ToSydneyText(expiresAt),
                SellerLogin = sellerLogin,
                SellerCharacter = sellerCharacter,
                TargetBuyer = trimmedBuyer,
                Items = itemList,
                EscrowedZen = Math.Max(0, escrowedZen),
                EscrowedJewels = jewelList,
                PriceCurrency = EscrowCurrency.Zen,
                PriceAmount = priceVnd,
                FeePayer = EscrowFeePayer.Seller,
                FeeAmount = fee,
                BuyerTotalDebit = priceVnd,
                NetSellerProceeds = netPayout,
                HostVnd = new EscrowHostVndDetails
                {
                    SellerBankBin = sellerBankBin.Trim(),
                    SellerBankName = string.IsNullOrWhiteSpace(sellerBankName) ? "Bank" : sellerBankName.Trim(),
                    SellerBankAccountNumber = sellerBankAccountNumber.Trim(),
                    SellerBankAccountName = sellerBankAccountName.Trim(),
                    HostBankBin = this._cfg.HostVndBankBin.Trim(),
                    HostBankName = this._cfg.HostVndBankName.Trim(),
                    HostBankAccountNumber = this._cfg.HostVndBankAccountNumber.Trim(),
                    HostBankAccountName = this._cfg.HostVndBankAccountName.Trim(),
                    PaymentReference = EscrowDirectVndEngine.GeneratePaymentReference(),
                    HostFeeVnd = fee,
                    NetSellerPayoutVnd = netPayout,
                },
            };

            data.Contracts.Insert(0, contract);
            return (true, ("Ok", (EscrowContract?)contract));
        });
    }

    /// <summary>Reserves an open Host-mediated VND contract for buyer payment to Host VietQR.</summary>
    /// <param name="buyerLogin">Buyer account login.</param>
    /// <param name="buyerCharacter">Buyer character name.</param>
    /// <param name="contractId">Contract identifier.</param>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <returns>Status code and reserved contract.</returns>
    public (string Error, EscrowContract? Contract) ReserveForHostPayment(
        string buyerLogin,
        string buyerCharacter,
        string contractId,
        DateTime utcNow)
    {
        if (!IsCompliantAndEnabled(this._cfg))
        {
            return ("HostVndDisabledOrUnacknowledged", null);
        }

        return this._store.Mutate(data =>
        {
            var c = data.Contracts.FirstOrDefault(x => string.Equals(x.ContractId, contractId, StringComparison.OrdinalIgnoreCase));
            if (c?.HostVnd is null)
            {
                return (false, ("NotFound", (EscrowContract?)null));
            }

            if (c.FrozenByAdmin || c.Status == EscrowContractStatus.Frozen)
            {
                return (false, ("Frozen", (EscrowContract?)null));
            }

            if (c.Status != EscrowContractStatus.Open || IsClosedByPayment(c))
            {
                return (false, ("AlreadyClosed", (EscrowContract?)null));
            }

            if (utcNow >= c.ExpiresAtUtc)
            {
                c.Status = EscrowContractStatus.Expired;
                c.ClosedAtUtc = utcNow;
                QueueSellerReturnLocked(data, c, utcNow, "Expired Host VND escrow return", "Hoàn trả hợp đồng VND hệ thống hết hạn");
                return (true, ("Expired", (EscrowContract?)null));
            }

            if (string.Equals(c.SellerLogin, buyerLogin, StringComparison.OrdinalIgnoreCase))
            {
                return (false, ("OwnContract", (EscrowContract?)null));
            }

            if (!string.IsNullOrWhiteSpace(c.TargetBuyer)
                && !string.Equals(c.TargetBuyer, buyerLogin, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(c.TargetBuyer, buyerCharacter, StringComparison.OrdinalIgnoreCase))
            {
                return (false, ("WrongBuyer", (EscrowContract?)null));
            }

            var deadline = utcNow.AddMinutes(Math.Max(5, this._cfg.HostVndPaymentWindowMinutes));
            c.Status = EscrowContractStatus.ReservedForPayment;
            c.AcceptedByLogin = buyerLogin;
            c.AcceptedByCharacter = buyerCharacter;
            c.HostVnd.ReservedAtUtc = utcNow;
            c.HostVnd.PaymentDeadlineUtc = deadline;
            c.HostVnd.PaymentDeadlineSydney = EscrowEngine.ToSydneyText(deadline);
            return (true, ("Ok", (EscrowContract?)c));
        });
    }

    /// <summary>
    /// Matches an incoming host bank transfer (from Casso/SePay webhook or admin manual confirm)
    /// against reserved <c>HostVnd</c> contracts by reference and amount, releases escrowed items to buyer,
    /// records the host VND fee in the ledger, and queues net seller VND payout within N days.
    /// </summary>
    /// <param name="descriptionOrReference">Bank transfer memo or explicit reference code.</param>
    /// <param name="amountVnd">Incoming VND amount.</param>
    /// <param name="externalTxId">Unique bank/provider transaction id for idempotency.</param>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <param name="confirmedByHand">True when the host confirms it on the page instead of the bank provider.</param>
    /// <returns>
    /// Status code and matched contract: <c>Ok</c>, <c>NoMatch</c>, <c>AlreadyProcessed</c>, <c>ItemBound</c>, or
    /// <c>Underpaid</c> and <c>LatePaymentRefundOwed</c>, where the money is noted in <see cref="EscrowContract.LatePayments"/>.
    /// </returns>
    public (string Error, EscrowContract? Contract) ConfirmHostPaymentReceived(
        string? descriptionOrReference,
        long amountVnd,
        string? externalTxId,
        DateTime utcNow,
        bool confirmedByHand = false)
    {
        if (!IsCompliantAndEnabled(this._cfg))
        {
            return ("HostVndDisabledOrUnacknowledged", null);
        }

        var normalizedTxId = NormalizeExternalTxId(externalTxId);
        var reference = ExtractHnmoReference(descriptionOrReference);
        if (string.IsNullOrEmpty(reference))
        {
            return ("NoMatch", null);
        }

        return this._store.Mutate(data =>
        {
            var c = data.Contracts.FirstOrDefault(x =>
                x.HostVnd is not null
                && string.Equals(x.HostVnd.PaymentReference, reference, StringComparison.OrdinalIgnoreCase));
            if (c?.HostVnd is null)
            {
                var superseded = data.Contracts.FirstOrDefault(x =>
                    x.HostVnd is not null
                    && x.HostVnd.SupersededPaymentReferences.Any(r => string.Equals(r, reference, StringComparison.OrdinalIgnoreCase)));
                return superseded is null
                    ? (false, ("NoMatch", (EscrowContract?)null))
                    : NoteLatePaymentLocked(data, superseded, reference, amountVnd, normalizedTxId, confirmedByHand, utcNow, "LatePaymentRefundOwed");
            }

            if (IsKnownTransferLocked(data, normalizedTxId))
            {
                return (false, ("AlreadyProcessed", (EscrowContract?)c));
            }

            if (c.HostVnd.PaidAtUtc is { } paidAt)
            {
                if (c.HostVnd.ReservedAtUtc > paidAt)
                {
                    // The noted payment is the one of an earlier buyer; this money comes from the next one.
                    return NoteLatePaymentLocked(data, c, reference, amountVnd, normalizedTxId, confirmedByHand, utcNow, "LatePaymentRefundOwed");
                }

                if (c.PaymentConfirmedByHand && normalizedTxId.Length > 0 && !confirmedByHand)
                {
                    // The provider's message about the money which the host had confirmed already; the next one is another transfer.
                    c.PaymentConfirmedByHand = false;
                    c.HostVnd.PaymentTxId = normalizedTxId;
                    if (c.HostVnd.PaidOnHoldVnd > 0)
                    {
                        c.HostVnd.PaidOnHoldVnd = amountVnd;
                    }

                    return (true, ("AlreadyProcessed", (EscrowContract?)c));
                }

                return confirmedByHand || normalizedTxId.Length == 0 || !IsSameProvider(c.HostVnd.PaymentTxId, normalizedTxId)
                    ? (false, ("AlreadyProcessed", (EscrowContract?)c))
                    : NoteLatePaymentLocked(data, c, reference, amountVnd, normalizedTxId, confirmedByHand, utcNow, "LatePaymentRefundOwed");
            }

            var isHeld = c.Status == EscrowContractStatus.Frozen && c.StatusBeforeFreeze == EscrowContractStatus.ReservedForPayment;
            if ((c.Status != EscrowContractStatus.ReservedForPayment && !isHeld) || string.IsNullOrWhiteSpace(c.AcceptedByLogin))
            {
                return NoteLatePaymentLocked(data, c, reference, amountVnd, normalizedTxId, confirmedByHand, utcNow, "LatePaymentRefundOwed");
            }

            if (amountVnd < c.PriceAmount)
            {
                return NoteLatePaymentLocked(data, c, reference, amountVnd, normalizedTxId, confirmedByHand, utcNow, "Underpaid");
            }

            c.HostVnd.PaidAtUtc = utcNow;
            c.HostVnd.PaymentTxId = normalizedTxId;
            c.PaymentConfirmedByHand = confirmedByHand;
            if (isHeld)
            {
                // The buyer paid in time. Nothing is delivered before the admin ends the hold (EscrowEngine.SetFrozen, CancelContract).
                c.HostVnd.PaidOnHoldVnd = amountVnd;
                c.HostVnd.PayoutStatus = PaidOnHoldStatus;
                return (true, ("PaymentOnHold", (EscrowContract?)c));
            }

            return (true, (CompletePaidLocked(this._cfg, data, c, utcNow), (EscrowContract?)c));
        });
    }

    /// <summary>Opens a dispute while buyer transfer is pending or within the post-delivery payout hold window.</summary>
    /// <param name="actorLogin">Buyer or seller login.</param>
    /// <param name="contractId">Contract identifier.</param>
    /// <param name="reason">Dispute explanation.</param>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <returns>Status code and affected contract.</returns>
    public (string Error, EscrowContract? Contract) OpenHostDispute(string actorLogin, string contractId, string reason, DateTime utcNow)
    {
        return this._store.Mutate(data =>
        {
            var c = data.Contracts.FirstOrDefault(x => string.Equals(x.ContractId, contractId, StringComparison.OrdinalIgnoreCase));
            if (c?.HostVnd is null)
            {
                return (false, ("NotFound", (EscrowContract?)null));
            }

            if (c.FrozenByAdmin || c.Status == EscrowContractStatus.Frozen)
            {
                return (false, ("Frozen", (EscrowContract?)null));
            }

            var isParticipant = string.Equals(c.SellerLogin, actorLogin, StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.AcceptedByLogin, actorLogin, StringComparison.OrdinalIgnoreCase);
            if (!isParticipant)
            {
                return (false, ("NotParticipant", (EscrowContract?)null));
            }

            var hv = c.HostVnd;
            var inWindow = c.Status == EscrowContractStatus.ReservedForPayment
                || (c.Status == EscrowContractStatus.Completed
                    && hv.PayoutStatus == "Queued"
                    && (hv.DisputeWindowEndsUtc is null || utcNow <= hv.DisputeWindowEndsUtc));
            if (!inWindow)
            {
                return (false, ("DisputeWindowClosed", (EscrowContract?)null));
            }

            c.Status = EscrowContractStatus.Disputed;
            hv.PayoutStatus = "Disputed";
            hv.DisputeReason = string.IsNullOrWhiteSpace(reason) ? "Participant opened dispute" : reason.Trim();
            return (true, ("Ok", (EscrowContract?)c));
        });
    }

    /// <summary>Admin marks a queued Host-mediated seller payout as transferred.</summary>
    /// <param name="contractId">Contract identifier.</param>
    /// <param name="payoutRef">Bank payout reference code.</param>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <returns>Error code and updated contract.</returns>
    public (string Error, EscrowContract? Contract) MarkPayoutPaid(string contractId, string payoutRef, DateTime utcNow)
    {
        return this._store.Mutate(data =>
        {
            var c = data.Contracts.FirstOrDefault(x => string.Equals(x.ContractId, contractId, StringComparison.OrdinalIgnoreCase));
            if (c?.HostVnd is null)
            {
                return (false, ("NotFound", (EscrowContract?)null));
            }

            if (c.HostVnd.PayoutStatus != "Queued" || c.Status == EscrowContractStatus.Disputed)
            {
                return (false, ("NotQueuedForPayout", (EscrowContract?)null));
            }

            if (c.HostVnd.PaidAtUtc is null)
            {
                return (false, ("NotPaid", (EscrowContract?)null));
            }

            if (c.HostVnd.DisputeWindowEndsUtc is { } windowEnds && utcNow < windowEnds)
            {
                return (false, ("DisputeWindowOpen", (EscrowContract?)null));
            }

            if (string.IsNullOrWhiteSpace(payoutRef))
            {
                return (false, ("BankReferenceRequired", (EscrowContract?)null));
            }

            c.HostVnd.PayoutStatus = "Paid";
            c.HostVnd.PayoutPaidAtUtc = utcNow;
            c.HostVnd.PayoutReference = payoutRef.Trim();
            return (true, ("Ok", (EscrowContract?)c));
        });
    }

    /// <summary>Admin marks a buyer refund owed after a dispute or late payment as transferred.</summary>
    /// <param name="contractId">Contract identifier.</param>
    /// <param name="refundRef">Bank refund reference code.</param>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <returns>Error code and updated contract.</returns>
    public (string Error, EscrowContract? Contract) MarkRefunded(string contractId, string refundRef, DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(refundRef))
        {
            return ("BankReferenceRequired", null);
        }

        return this._store.Mutate(data =>
        {
            var c = data.Contracts.FirstOrDefault(x => string.Equals(x.ContractId, contractId, StringComparison.OrdinalIgnoreCase));
            if (c?.HostVnd is null)
            {
                return (false, ("NotFound", (EscrowContract?)null));
            }

            if (c.HostVnd.PayoutStatus != "RefundOwed")
            {
                return (false, ("RefundNotOwed", (EscrowContract?)null));
            }

            c.HostVnd.PayoutStatus = "Refunded";
            c.HostVnd.RefundReference = refundRef.Trim();
            c.HostVnd.RefundedAtUtc = utcNow;
            return (true, ("Ok", (EscrowContract?)c));
        });
    }

    /// <summary>The host sent a payment of <see cref="EscrowContract.LatePayments"/> back; the sale's own payout stays as it is.</summary>
    /// <param name="contractId">Contract identifier.</param>
    /// <param name="latePaymentId">The payment.</param>
    /// <param name="refundRef">Bank refund reference code.</param>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <returns>Error code and the payment.</returns>
    public (string Error, EscrowLatePayment? Payment) MarkLatePaymentRefunded(string contractId, string latePaymentId, string refundRef, DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(refundRef))
        {
            return ("BankReferenceRequired", null);
        }

        return this._store.Mutate(data =>
        {
            var payment = data.Contracts
                .FirstOrDefault(x => string.Equals(x.ContractId, contractId, StringComparison.OrdinalIgnoreCase))?
                .LatePayments.FirstOrDefault(p => string.Equals(p.Id, latePaymentId, StringComparison.OrdinalIgnoreCase));
            if (payment is null)
            {
                return (false, ("NotFound", (EscrowLatePayment?)null));
            }

            if (payment.RefundedAtUtc is not null)
            {
                return (false, ("RefundNotOwed", (EscrowLatePayment?)payment));
            }

            payment.RefundedAtUtc = utcNow;
            payment.RefundReference = refundRef.Trim();
            return (true, ("Ok", (EscrowLatePayment?)payment));
        });
    }

    /// <summary>Admin resolves a Host-mediated dispute: either clear seller payout or cancel payout for buyer bank refund.</summary>
    /// <param name="contractId">Contract identifier.</param>
    /// <param name="releasePayoutToSeller">True to resume payout to seller; false to mark buyer refund owed.</param>
    /// <param name="adminNote">Resolution note.</param>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <returns>Error code, resolved contract, and losing account login.</returns>
    public (string Error, EscrowContract? Contract, string LosingLogin) ResolveHostDispute(
        string contractId,
        bool releasePayoutToSeller,
        string adminNote,
        DateTime utcNow)
    {
        return this._store.Mutate(data =>
        {
            var c = data.Contracts.FirstOrDefault(x => string.Equals(x.ContractId, contractId, StringComparison.OrdinalIgnoreCase));
            if (c?.HostVnd is null || c.Status != EscrowContractStatus.Disputed)
            {
                return (false, ("NotDisputed", (EscrowContract?)null, string.Empty));
            }

            var hv = c.HostVnd;
            c.AdminReason = adminNote;
            hv.DisputeResolution = string.IsNullOrWhiteSpace(adminNote)
                ? (releasePayoutToSeller ? "Payout cleared for seller" : "Cancelled payout — refund VND to buyer")
                : adminNote.Trim();

            string loser;
            if (releasePayoutToSeller)
            {
                if (hv.PaidAtUtc is null)
                {
                    c.Status = EscrowContractStatus.Cancelled;
                    hv.PayoutStatus = "None";
                    QueueSellerReturnLocked(data, c, utcNow, "Host VND dispute closed before payment", "Hoàn hàng tranh chấp VND hệ thống");
                    loser = c.AcceptedByLogin;
                }
                else
                {
                    c.Status = EscrowContractStatus.Completed;
                    hv.PayoutStatus = "Queued";
                    loser = c.AcceptedByLogin;
                }
            }
            else
            {
                c.Status = EscrowContractStatus.Cancelled;
                if (hv.PaidAtUtc is null)
                {
                    hv.PayoutStatus = "None";
                    QueueSellerReturnLocked(data, c, utcNow, "Host VND dispute closed before payment", "Hoàn hàng tranh chấp VND hệ thống");
                }
                else
                {
                    hv.PayoutStatus = "RefundOwed";
                }

                loser = c.SellerLogin;
            }

            if (!string.IsNullOrWhiteSpace(loser))
            {
                EscrowEngine.ApplyReputationLocked(data, loser, completedDelta: 0, cancelledDelta: 0, disputesLostDelta: 1);
            }

            return (true, ("Ok", (EscrowContract?)c, loser));
        });
    }

    /// <summary>
    /// Whether money for the contract was received which the host has to send back, or sent back already: it isn't for sale
    /// any more, so it never goes back to open or reserved. An admin ends it with a cancel, which returns the goods.
    /// </summary>
    /// <param name="contract">The contract.</param>
    /// <returns><c>true</c>, if it can't be sold any more.</returns>
    public static bool IsClosedByPayment(EscrowContract contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        return contract.HostVnd is { } host
            && host.PayoutStatus != PaidOnHoldStatus
            && (host.PaidAtUtc is not null || host.PayoutStatus == "RefundOwed");
    }

    /// <summary>
    /// Releases unpaid expired Host VND reservations back to Open or Expired. One with received money
    /// (<see cref="IsClosedByPayment"/>) is held for an admin instead.
    /// </summary>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <returns>Number of updated contracts.</returns>
    public int ProcessHostTimeouts(DateTime utcNow)
    {
        return this._store.Mutate(data =>
        {
            var changed = 0;
            foreach (var c in data.Contracts.Where(x => x.HostVnd is not null && x.Status == EscrowContractStatus.ReservedForPayment))
            {
                if (c.HostVnd!.PaymentDeadlineUtc is { } dl && utcNow >= dl)
                {
                    if (IsClosedByPayment(c))
                    {
                        c.StatusBeforeFreeze = c.Status;
                        c.Status = EscrowContractStatus.Frozen;
                        c.FrozenAtUtc = utcNow;
                        c.FrozenByAdmin = true;
                        c.AdminReason = $"Money for this contract was received and is owed back; it isn't put on sale again ({EscrowEngine.ToSydneyText(utcNow)}).";
                    }
                    else if (utcNow >= c.ExpiresAtUtc)
                    {
                        c.Status = EscrowContractStatus.Expired;
                        c.ClosedAtUtc = utcNow;
                        QueueSellerReturnLocked(data, c, utcNow, "Expired Host VND escrow return", "Hoàn trả hợp đồng VND hệ thống hết hạn");
                    }
                    else
                    {
                        c.Status = EscrowContractStatus.Open;
                        if (!string.IsNullOrWhiteSpace(c.HostVnd.PaymentReference))
                        {
                            c.LapsedBuyers[c.HostVnd.PaymentReference] = c.AcceptedByLogin;
                        }

                        c.AcceptedByLogin = string.Empty;
                        c.AcceptedByCharacter = string.Empty;
                        c.HostVnd.ReservedAtUtc = null;
                        c.HostVnd.PaymentDeadlineUtc = null;
                        c.HostVnd.PaymentDeadlineSydney = string.Empty;
                        if (!string.IsNullOrWhiteSpace(c.HostVnd.PaymentReference)
                            && !c.HostVnd.SupersededPaymentReferences.Contains(c.HostVnd.PaymentReference, StringComparer.OrdinalIgnoreCase))
                        {
                            c.HostVnd.SupersededPaymentReferences.Add(c.HostVnd.PaymentReference);
                        }

                        c.HostVnd.PaymentReference = EscrowDirectVndEngine.GeneratePaymentReference();
                    }

                    changed++;
                }
            }

            return (changed > 0, changed);
        });
    }

    /// <summary>Delivers the goods of a paid contract to its buyer and queues the payout of the seller. Called under the store's lock.</summary>
    /// <param name="cfg">The configuration.</param>
    /// <param name="data">The state.</param>
    /// <param name="c">The contract; its payment is noted already.</param>
    /// <param name="utcNow">The time.</param>
    /// <returns>"Ok", or "ItemBound" when the goods can't be delivered: the contract is frozen then, and the money owed back.</returns>
    internal static string CompletePaidLocked(EscrowConfiguration cfg, EscrowStoreData data, EscrowContract c, DateTime utcNow)
    {
        if (EscrowEngine.RefuseBoundCompletionLocked(c, "The host payment confirmation", utcNow))
        {
            c.HostVnd!.PaidOnHoldVnd = 0;
            return "ItemBound";
        }

        var hv = c.HostVnd!;
        c.Status = EscrowContractStatus.Completed;
        c.ClosedAtUtc = utcNow;
        hv.PaymentTxId = string.IsNullOrEmpty(hv.PaymentTxId) ? $"HOST-{Guid.NewGuid():N}"[..16] : hv.PaymentTxId;
        hv.DisputeWindowEndsUtc = utcNow.AddHours(Math.Max(1, cfg.HostVndDisputeWindowHours));
        var payoutDue = utcNow.AddDays(Math.Max(0, cfg.HostVndPayoutDays));
        hv.PayoutDueAtUtc = payoutDue;
        hv.PayoutDueAtSydney = EscrowEngine.ToSydneyText(payoutDue);
        hv.PayoutStatus = "Queued";
        hv.PaidOnHoldVnd = 0;

        EscrowEngine.RecordCooldownAndDeliverToBuyerLocked(cfg, data, c, c.AcceptedByLogin, utcNow);

        if (hv.HostFeeVnd > 0)
        {
            EscrowEngine.RecordFeeLedgerLocked(data, new EscrowFeeLedgerEntry
            {
                TimestampUtc = utcNow,
                TimestampSydney = EscrowEngine.ToSydneyText(utcNow),
                ContractId = c.ContractId,
                Mode = ModeName,
                Currency = "VND",
                FeeAmount = hv.HostFeeVnd,
            });
        }

        EscrowEngine.ApplyReputationLocked(data, c.SellerLogin, completedDelta: 1, cancelledDelta: 0);
        EscrowEngine.ApplyReputationLocked(data, c.AcceptedByLogin, completedDelta: 1, cancelledDelta: 0);
        return "Ok";
    }

    /// <summary>
    /// Puts the money which arrived while the contract was held on the list of transfers to send back, because the contract
    /// is cancelled. Called under the store's lock.
    /// </summary>
    /// <param name="contract">The contract.</param>
    internal static void OwePaymentOnHoldBackLocked(EscrowContract contract)
    {
        if (contract.HostVnd is not { PayoutStatus: PaidOnHoldStatus } host)
        {
            return;
        }

        contract.LatePayments.Add(new EscrowLatePayment
        {
            PaymentReference = host.PaymentReference,
            BuyerLogin = contract.AcceptedByLogin,
            AmountVnd = host.PaidOnHoldVnd,
            TxId = host.PaymentTxId,
            EnteredByHand = contract.PaymentConfirmedByHand,
            ReceivedAtUtc = host.PaidAtUtc ?? DateTime.UtcNow,
        });

        // The entry of the list knows the transfer from now on, so the provider's repeated message is still found.
        contract.PaymentConfirmedByHand = false;
        host.PaidAtUtc = null;
        host.PaymentTxId = string.Empty;
        host.PaidOnHoldVnd = 0;
        host.PayoutStatus = "None";
    }

    private static void QueueSellerReturnLocked(EscrowStoreData data, EscrowContract contract, DateTime utcNow, string en, string vi)
    {
        data.OwedDeliveries.Add(new EscrowOwedDelivery
        {
            ContractId = contract.ContractId,
            RecipientLogin = contract.SellerLogin,
            ReasonEn = en,
            ReasonVi = vi,
            Items = contract.Items.ToList(),
            Zen = contract.EscrowedZen,
            Jewels = contract.EscrowedJewels.ToList(),
            CreatedAtUtc = utcNow,
        });
    }

    /// <summary>Notes money which carries a code of the contract but isn't its sale's payment. The sale's own fields are never touched.</summary>
    private static (bool Changed, (string Error, EscrowContract? Contract) Result) NoteLatePaymentLocked(
        EscrowStoreData data,
        EscrowContract contract,
        string reference,
        long amountVnd,
        string txId,
        bool enteredByHand,
        DateTime utcNow,
        string code)
    {
        if (IsKnownTransferLocked(data, txId))
        {
            return (false, ("AlreadyProcessed", contract));
        }

        var known = contract.LatePayments.Where(p => string.Equals(p.PaymentReference, reference, StringComparison.OrdinalIgnoreCase)).ToList();
        if (enteredByHand && known.Count > 0)
        {
            return (false, ("AlreadyProcessed", contract));
        }

        if (!enteredByHand && txId.Length > 0 && known.FirstOrDefault(p => p.EnteredByHand) is { } byHand)
        {
            // The provider's message about the money which the host had entered already: its amount is the real one.
            byHand.EnteredByHand = false;
            byHand.TxId = txId;
            byHand.AmountVnd = amountVnd;
            return (true, ("AlreadyProcessed", contract));
        }

        // Without an id, or from the other provider (both can watch one bank account), the same amount is the same transfer.
        if (known.Any(p => p.AmountVnd == amountVnd && (txId.Length == 0 || p.TxId.Length == 0 || !IsSameProvider(p.TxId, txId))))
        {
            return (false, ("AlreadyProcessed", contract));
        }

        contract.LatePayments.Add(new EscrowLatePayment
        {
            PaymentReference = reference,
            BuyerLogin = contract.LapsedBuyers.TryGetValue(reference, out var lapsed) ? lapsed
                : string.Equals(contract.HostVnd?.PaymentReference, reference, StringComparison.OrdinalIgnoreCase) ? contract.AcceptedByLogin
                : string.Empty,
            AmountVnd = amountVnd,
            TxId = txId,
            EnteredByHand = enteredByHand,
            ReceivedAtUtc = utcNow,
        });
        return (true, (code, contract));
    }

    private static bool IsKnownTransferLocked(EscrowStoreData data, string txId) =>
        txId.Length > 0
        && data.Contracts.Any(c => string.Equals(c.HostVnd?.PaymentTxId, txId, StringComparison.OrdinalIgnoreCase)
            || c.LatePayments.Any(p => string.Equals(p.TxId, txId, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Whether two ids (<c>provider:id</c>) come from the same bank provider, so that different ids are different transfers.</summary>
    private static bool IsSameProvider(string first, string second)
    {
        var colon = first.IndexOf(':');
        return colon > 0 && second.StartsWith(first[..(colon + 1)], StringComparison.OrdinalIgnoreCase);
    }

    private static string NormalizeExternalTxId(string? externalTxId)
    {
        var trimmed = externalTxId?.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            return string.Empty;
        }

        var colon = trimmed.IndexOf(':');
        if (colon >= 0 && string.IsNullOrWhiteSpace(trimmed[(colon + 1)..]))
        {
            return string.Empty;
        }

        return trimmed;
    }

    [GeneratedRegex(@"HNMO-?(?<code>[A-Z0-9]{4,16})", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex HnmoRefRegex();
}
