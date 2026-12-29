// <copyright file="EscrowEngine.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

/// <summary>
/// Pure atomic rule engine for in-game escrow contracts (16.1 + 16.3):
/// fees, safety thresholds, account age, banned items, post-escrow cooldowns, reputation, and concurrency-safe transitions.
/// </summary>
public sealed class EscrowEngine
{
    private const int MaxFeeLedgerEntries = 500;
    private readonly EscrowConfiguration _cfg;
    private readonly EscrowStore _store;

    /// <summary>Initializes a new instance of the <see cref="EscrowEngine"/> class.</summary>
    /// <param name="configuration">Active escrow configuration.</param>
    /// <param name="store">Persistent atomic escrow store.</param>
    public EscrowEngine(EscrowConfiguration configuration, EscrowStore store)
    {
        this._cfg = configuration ?? new EscrowConfiguration();
        this._store = store ?? throw new ArgumentNullException(nameof(store));
    }

    /// <summary>Gets configuration snapshot.</summary>
    public EscrowConfiguration Configuration => this._cfg;

    /// <summary>Gets underlying atomic store.</summary>
    public EscrowStore Store => this._store;

    /// <summary>Gets the reference of the coins which the seller of a contract gets; it makes them count once.</summary>
    /// <param name="contractId">The contract id.</param>
    /// <returns>The reference.</returns>
    public static string SellerCoinReference(string contractId) => $"escrow:{contractId}";

    /// <summary>Converts UTC timestamp into canonical Sydney formatted string.</summary>
    /// <param name="utc">UTC time.</param>
    /// <returns>Sydney formatted timestamp.</returns>
    public static string ToSydneyText(DateTime utc)
    {
        var tz = HnmoStateStore.ResolveTimeZone(null);
        var local = HnmoStateStore.ToTimeZone(DateTime.SpecifyKind(utc, DateTimeKind.Utc), tz);
        return local.ToString("yyyy-MM-dd HH:mm 'Sydney'", CultureInfo.InvariantCulture);
    }

    /// <summary>Computes host fee breakdown for <paramref name="priceAmount"/> using current configuration.</summary>
    /// <param name="cfg">Active configuration.</param>
    /// <param name="priceAmount">Gross contract asking price.</param>
    /// <returns>Computed breakdown.</returns>
    public static EscrowFeeBreakdown ComputeFee(EscrowConfiguration cfg, long priceAmount)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        if (priceAmount <= 0 || cfg.FeePercent <= 0)
        {
            return new EscrowFeeBreakdown(0, 0, 0, priceAmount, priceAmount);
        }

        var pct = Math.Clamp(cfg.FeePercent, 0.0, 25.0);
        var raw = (long)Math.Round(priceAmount * (pct / 100.0), MidpointRounding.AwayFromZero);
        if (raw < cfg.MinFee)
        {
            raw = cfg.MinFee;
        }

        if (cfg.MaxFee > 0 && raw > cfg.MaxFee)
        {
            raw = cfg.MaxFee;
        }

        var totalFee = Math.Clamp(raw, 0, Math.Max(0, priceAmount));
        return cfg.FeePayer switch
        {
            EscrowFeePayer.Buyer => new EscrowFeeBreakdown(totalFee, 0, totalFee, priceAmount + totalFee, priceAmount),
            EscrowFeePayer.Split => new EscrowFeeBreakdown(
                totalFee,
                totalFee - (totalFee / 2),
                totalFee / 2,
                priceAmount + (totalFee / 2),
                Math.Max(0, priceAmount - (totalFee - (totalFee / 2)))),
            _ => new EscrowFeeBreakdown(totalFee, totalFee, 0, priceAmount, Math.Max(0, priceAmount - totalFee)),
        };
    }

    /// <summary>Checks whether <paramref name="registrationDateUtc"/> satisfies <see cref="EscrowConfiguration.MinAccountAgeDays"/>.</summary>
    /// <param name="cfg">Active configuration.</param>
    /// <param name="registrationDateUtc">Account creation UTC timestamp.</param>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <returns><see langword="true"/> if old enough.</returns>
    public static bool MeetsAccountAgeRequirement(EscrowConfiguration cfg, DateTime registrationDateUtc, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        if (cfg.MinAccountAgeDays <= 0 || registrationDateUtc == DateTime.MinValue)
        {
            return true;
        }

        return (utcNow - DateTime.SpecifyKind(registrationDateUtc, DateTimeKind.Utc)).TotalDays >= cfg.MinAccountAgeDays;
    }

    /// <summary>Checks whether an item is banned from escrow.</summary>
    /// <param name="cfg">Active configuration.</param>
    /// <param name="group">Item group.</param>
    /// <param name="number">Item number.</param>
    /// <param name="nameEn">Optional item English name.</param>
    /// <returns><see langword="true"/> when banned.</returns>
    public static bool IsBannedItem(EscrowConfiguration cfg, byte group, short number, string? nameEn = null)
    {
        ArgumentNullException.ThrowIfNull(cfg);
        if (cfg.BannedItems is null || cfg.BannedItems.Count == 0)
        {
            return false;
        }

        var code = $"{group}:{number}";
        var slashCode = $"{group}/{number}";
        return cfg.BannedItems.Any(b =>
            string.Equals(b?.Trim(), code, StringComparison.OrdinalIgnoreCase)
            || string.Equals(b?.Trim(), slashCode, StringComparison.OrdinalIgnoreCase)
            || (!string.IsNullOrWhiteSpace(nameEn) && string.Equals(b?.Trim(), nameEn.Trim(), StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Checks whether a currency is currently permitted by <see cref="EscrowConfiguration.AllowedCurrencies"/>.</summary>
    /// <param name="currency">Candidate currency.</param>
    /// <returns><see langword="true"/> when allowed.</returns>
    public bool IsCurrencyAllowed(EscrowCurrency currency)
    {
        if (currency == EscrowCurrency.TradeCredit && !EscrowTradeCreditEngine.IsCompliantAndEnabled(this._cfg))
        {
            return false;
        }

        return this._cfg.AllowedCurrencies is null || this._cfg.AllowedCurrencies.Count == 0 || this._cfg.AllowedCurrencies.Contains(currency);
    }

    /// <summary>Determines whether a contract exceeds configured high-value extra-confirmation thresholds.</summary>
    /// <param name="priceCurrency">Asking currency.</param>
    /// <param name="priceAmount">Asking price amount.</param>
    /// <param name="escrowedZen">Escrowed seller Zen.</param>
    /// <param name="escrowedJewels">Escrowed seller jewels.</param>
    /// <returns><see langword="true"/> when explicit confirmation is required.</returns>
    public bool IsHighValue(EscrowCurrency priceCurrency, long priceAmount, long escrowedZen, IReadOnlyCollection<EscrowJewelLine>? escrowedJewels)
    {
        if (priceCurrency == EscrowCurrency.Zen && this._cfg.HighValueThresholdZen > 0 && priceAmount >= this._cfg.HighValueThresholdZen)
        {
            return true;
        }

        if (priceCurrency is EscrowCurrency.WCoinC or EscrowCurrency.WCoinP or EscrowCurrency.GoblinPoints or EscrowCurrency.TradeCredit
            && this._cfg.HighValueThresholdCoins > 0
            && priceAmount >= this._cfg.HighValueThresholdCoins)
        {
            return true;
        }

        var askingJewels = priceCurrency is >= EscrowCurrency.JewelBless and <= EscrowCurrency.JewelLife ? priceAmount : 0;
        var sellerJewels = escrowedJewels?.Sum(j => Math.Max(0, j.Quantity)) ?? 0;
        if (this._cfg.HighValueThresholdJewels > 0 && (askingJewels >= this._cfg.HighValueThresholdJewels || sellerJewels >= this._cfg.HighValueThresholdJewels))
        {
            return true;
        }

        if (this._cfg.HighValueThresholdZen > 0 && escrowedZen >= this._cfg.HighValueThresholdZen)
        {
            return true;
        }

        return false;
    }

    /// <summary>Checks if <paramref name="login"/> holds a post-escrow trade lock covering the specified item.</summary>
    /// <param name="login">Account login.</param>
    /// <param name="group">Item group.</param>
    /// <param name="number">Item number.</param>
    /// <param name="level">Item level.</param>
    /// <param name="utcNow">Current UTC timestamp.</param>
    /// <param name="serial">Optional unique item serial to isolate the lock to that specific item.</param>
    /// <returns>Lock expiry UTC timestamp if locked; otherwise <c>null</c>.</returns>
    public DateTime? GetItemTradeLockUntil(string login, byte group, short number, byte level, DateTime utcNow, Guid? serial = null)
    {
        if (string.IsNullOrWhiteSpace(login) || this._cfg.PostEscrowTradeCooldownHours <= 0)
        {
            return null;
        }

        var hasSerial = serial is { } s && s != Guid.Empty;
        return this._store.Read(data =>
            data.ItemTradeCooldowns
                .Where(c => string.Equals(c.LoginName, login, StringComparison.OrdinalIgnoreCase)
                    && c.LockedUntilUtc > utcNow
                    && (hasSerial
                        ? (c.Serial == serial || (c.Serial is null && c.Group == group && c.Number == number && c.Level == level))
                        : (c.Group == group && c.Number == number && c.Level == level)))
                .OrderByDescending(c => c.LockedUntilUtc)
                .Select(c => (DateTime?)c.LockedUntilUtc)
                .FirstOrDefault());
    }

    /// <summary>Creates and persists a new open escrow contract atomically after validating rules.</summary>
    /// <param name="sellerLogin">Seller account login.</param>
    /// <param name="sellerCharacter">Seller character name.</param>
    /// <param name="targetBuyer">Optional named buyer login or character.</param>
    /// <param name="items">Escrowed items.</param>
    /// <param name="escrowedZen">Escrowed Zen amount.</param>
    /// <param name="escrowedJewels">Escrowed Jewel Bank jewels.</param>
    /// <param name="priceCurrency">Asking price currency.</param>
    /// <param name="priceAmount">Asking price amount.</param>
    /// <param name="deadlineHours">Expiry window in hours.</param>
    /// <param name="confirmHighValue">High-value confirmation flag.</param>
    /// <param name="utcNow">Current UTC time.</param>
    /// <returns>Result error code (<c>Ok</c> when created) and created contract.</returns>
    public (string Error, EscrowContract? Contract) CreateContract(
        string sellerLogin,
        string sellerCharacter,
        string? targetBuyer,
        IReadOnlyList<EscrowItemSnapshot>? items,
        long escrowedZen,
        IReadOnlyList<EscrowJewelLine>? escrowedJewels,
        EscrowCurrency priceCurrency,
        long priceAmount,
        int deadlineHours,
        bool confirmHighValue,
        DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(sellerLogin))
        {
            return ("NotAuthenticated", null);
        }

        var itemList = items?.ToList() ?? [];
        var jewelList = escrowedJewels?.Where(j => j.Quantity > 0).ToList() ?? [];
        if (itemList.Count == 0 && escrowedZen <= 0 && jewelList.Count == 0)
        {
            return ("EmptyGoods", null);
        }

        if (priceAmount <= 0 || !this.IsCurrencyAllowed(priceCurrency))
        {
            return ("InvalidPrice", null);
        }

        foreach (var it in itemList)
        {
            if (IsBannedItem(this._cfg, it.Group, it.Number, it.NameEn))
            {
                return ("BannedItem", null);
            }
        }

        if (this.IsHighValue(priceCurrency, priceAmount, escrowedZen, jewelList) && !confirmHighValue)
        {
            return ("NeedsHighValueConfirmation", null);
        }

        var trimmedBuyer = (targetBuyer ?? string.Empty).Trim();
        if (string.Equals(trimmedBuyer, sellerLogin, StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmedBuyer, sellerCharacter, StringComparison.OrdinalIgnoreCase))
        {
            return ("SelfTargetNotAllowed", null);
        }

        var effectiveDeadline = Math.Clamp(
            deadlineHours <= 0 ? this._cfg.DefaultDeadlineHours : deadlineHours,
            1,
            Math.Max(1, this._cfg.MaxDeadlineHours));
        var fee = ComputeFee(this._cfg, priceAmount);
        var expiresAt = utcNow.AddHours(effectiveDeadline);

        return this._store.Mutate(data =>
        {
            var openCount = data.Contracts.Count(c =>
                c.Status == EscrowContractStatus.Open
                && string.Equals(c.SellerLogin, sellerLogin, StringComparison.OrdinalIgnoreCase));
            if (openCount >= Math.Max(1, this._cfg.MaxOpenContractsPerAccount))
            {
                return (false, ("TooManyOpenContracts", (EscrowContract?)null));
            }

            var contract = new EscrowContract
            {
                ContractId = "C-" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant(),
                Mode = "InGame",
                Status = EscrowContractStatus.Open,
                CreatedAtUtc = utcNow,
                CreatedAtSydney = ToSydneyText(utcNow),
                ExpiresAtUtc = expiresAt,
                ExpiresAtSydney = ToSydneyText(expiresAt),
                SellerLogin = sellerLogin,
                SellerCharacter = sellerCharacter,
                TargetBuyer = trimmedBuyer,
                Items = itemList,
                EscrowedZen = Math.Max(0, escrowedZen),
                EscrowedJewels = jewelList,
                PriceCurrency = priceCurrency,
                PriceAmount = priceAmount,
                FeePayer = this._cfg.FeePayer,
                FeeAmount = fee.TotalFee,
                BuyerTotalDebit = fee.BuyerTotalDebit,
                NetSellerProceeds = fee.NetSellerProceeds,
            };
            data.Contracts.Insert(0, contract);
            return (true, ("Ok", (EscrowContract?)contract));
        });
    }

    /// <summary>
    /// Atomically validates and executes the swap in ONE store transaction:
    /// guarantees only ONE buyer can win any race, and fail/crash rolls back cleanly.
    /// </summary>
    /// <param name="buyerLogin">Buyer account login.</param>
    /// <param name="buyerCharacter">Buyer character name.</param>
    /// <param name="contractId">Target contract identifier.</param>
    /// <param name="confirmHighValue">High-value confirmation flag.</param>
    /// <param name="utcNow">Current UTC time.</param>
    /// <param name="paymentDebiter">Optional payment debiter callback invoked inside transaction lock.</param>
    /// <returns>Status code (<c>Ok</c>, <c>AlreadyClosed</c>, <c>Frozen</c>, <c>Expired</c>, <c>OwnContract</c>, <c>WrongBuyer</c>, <c>NeedsHighValueConfirmation</c>) and swap snapshot.</returns>
    /// <param name="paymentDebiter">Payment callback executed atomically under the store lock.</param>
    /// <param name="completedAttemptScope">Optional idempotency scope recorded on completion for safe replay.</param>
    /// <returns>Outcome status and contract.</returns>
    public (string Error, EscrowContract? Contract) AcceptContractAtomic(
        string buyerLogin,
        string buyerCharacter,
        string contractId,
        bool confirmHighValue,
        DateTime utcNow,
        Func<EscrowContract, bool>? paymentDebiter = null,
        string? completedAttemptScope = null)
    {
        if (string.IsNullOrWhiteSpace(buyerLogin) || string.IsNullOrWhiteSpace(contractId))
        {
            return ("InvalidRequest", null);
        }

        return this._store.Mutate(data =>
        {
            var contract = data.Contracts.FirstOrDefault(c => string.Equals(c.ContractId, contractId, StringComparison.OrdinalIgnoreCase));
            if (contract is null)
            {
                return (false, ("NotFound", (EscrowContract?)null));
            }

            if (contract.Status == EscrowContractStatus.Completed
                && !string.IsNullOrEmpty(completedAttemptScope)
                && string.Equals(contract.CompletedAttemptScope, completedAttemptScope, StringComparison.Ordinal)
                && string.Equals(contract.AcceptedByLogin, buyerLogin, StringComparison.OrdinalIgnoreCase))
            {
                return (false, ("ReplayCompleted", (EscrowContract?)contract));
            }

            if (contract.FrozenByAdmin || contract.Status == EscrowContractStatus.Frozen)
            {
                return (false, ("Frozen", (EscrowContract?)null));
            }

            if (contract.Status != EscrowContractStatus.Open)
            {
                return (false, ("AlreadyClosed", (EscrowContract?)null));
            }

            if (utcNow >= contract.ExpiresAtUtc)
            {
                ExpireSingleLocked(data, contract, utcNow);
                return (true, ("Expired", (EscrowContract?)null));
            }

            if (string.Equals(contract.SellerLogin, buyerLogin, StringComparison.OrdinalIgnoreCase))
            {
                return (false, ("OwnContract", (EscrowContract?)null));
            }

            if (!string.IsNullOrWhiteSpace(contract.TargetBuyer)
                && !string.Equals(contract.TargetBuyer, buyerLogin, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(contract.TargetBuyer, buyerCharacter, StringComparison.OrdinalIgnoreCase))
            {
                return (false, ("WrongBuyer", (EscrowContract?)null));
            }

            if (this.IsHighValue(contract.PriceCurrency, contract.PriceAmount, contract.EscrowedZen, contract.EscrowedJewels)
                && !confirmHighValue)
            {
                return (false, ("NeedsHighValueConfirmation", (EscrowContract?)null));
            }

            // K3: an item bound now is not sold; nothing is debited.
            if (AnyItemBound(contract))
            {
                return (false, ("ItemBound", (EscrowContract?)null));
            }

            if (paymentDebiter is not null && !paymentDebiter(contract))
            {
                return (false, ("PaymentFailed", (EscrowContract?)null));
            }

            contract.Status = EscrowContractStatus.Completed;
            contract.AcceptedByLogin = buyerLogin;
            contract.AcceptedByCharacter = buyerCharacter;
            contract.ClosedAtUtc = utcNow;
            contract.CompletedAttemptScope = completedAttemptScope;
            data.PendingPayments.RemoveAll(p => string.Equals(p.Scope, completedAttemptScope, StringComparison.Ordinal));
            EscrowPayments.Prune(data);

            DateTime? cooldownUntil = this._cfg.PostEscrowTradeCooldownHours > 0
                ? utcNow.AddHours(this._cfg.PostEscrowTradeCooldownHours)
                : null;

            // Enqueue buyer's goods delivery (items + escrowed Zen + escrowed jewels).
            data.OwedDeliveries.Add(new EscrowOwedDelivery
            {
                ContractId = contract.ContractId,
                RecipientLogin = buyerLogin,
                ReasonEn = $"Escrow contract {contract.ContractId} goods from {contract.SellerCharacter}",
                ReasonVi = $"Hàng hợp đồng ký gửi {contract.ContractId} từ {contract.SellerCharacter}",
                Items = contract.Items.ToList(),
                Zen = contract.EscrowedZen,
                Jewels = contract.EscrowedJewels.ToList(),
                CreatedAtUtc = utcNow,
                ItemTradeCooldownUntilUtc = cooldownUntil,
            });

            if (cooldownUntil is { } lockUntil)
            {
                foreach (var it in contract.Items)
                {
                    data.ItemTradeCooldowns.Add(new EscrowTradeCooldownEntry
                    {
                        LoginName = buyerLogin,
                        Group = it.Group,
                        Number = it.Number,
                        Level = it.Level,
                        Serial = it.Serial,
                        ItemName = it.NameEn,
                        LockedUntilUtc = lockUntil,
                    });
                }
            }

            // Enqueue seller's proceeds. Coins are given at once by their reference, and keep waiting here until they are written.
            if (contract.PriceCurrency == EscrowCurrency.Zen && contract.NetSellerProceeds > 0)
            {
                data.OwedDeliveries.Add(new EscrowOwedDelivery
                {
                    ContractId = contract.ContractId,
                    RecipientLogin = contract.SellerLogin,
                    ReasonEn = $"Escrow contract {contract.ContractId} Zen payout",
                    ReasonVi = $"Thanh toán Zen hợp đồng {contract.ContractId}",
                    Zen = contract.NetSellerProceeds,
                    CreatedAtUtc = utcNow,
                });
            }
            else if (contract.PriceCurrency is >= EscrowCurrency.JewelBless and <= EscrowCurrency.JewelLife && contract.NetSellerProceeds > 0)
            {
                data.OwedDeliveries.Add(new EscrowOwedDelivery
                {
                    ContractId = contract.ContractId,
                    RecipientLogin = contract.SellerLogin,
                    ReasonEn = $"Escrow contract {contract.ContractId} Jewel payout",
                    ReasonVi = $"Thanh toán Ngọc hợp đồng {contract.ContractId}",
                    Jewels = [new EscrowJewelLine { JewelKey = contract.PriceCurrency.ToString(), Quantity = (int)Math.Min(int.MaxValue, contract.NetSellerProceeds) }],
                    CreatedAtUtc = utcNow,
                });
            }

            else if (contract.PriceCurrency is EscrowCurrency.WCoinC or EscrowCurrency.WCoinP or EscrowCurrency.GoblinPoints && contract.NetSellerProceeds > 0)
            {
                data.OwedDeliveries.Add(new EscrowOwedDelivery
                {
                    ContractId = contract.ContractId,
                    RecipientLogin = contract.SellerLogin,
                    ReasonEn = $"Escrow {contract.ContractId} payout",
                    ReasonVi = $"Thanh toán xu hợp đồng {contract.ContractId}",
                    CoinCurrency = contract.PriceCurrency,
                    Coins = contract.NetSellerProceeds,
                    CoinReference = SellerCoinReference(contract.ContractId),
                    CreatedAtUtc = utcNow,
                });
            }

            if (contract.FeeAmount > 0)
            {
                RecordFeeLedgerLocked(data, new EscrowFeeLedgerEntry
                {
                    TimestampUtc = utcNow,
                    TimestampSydney = ToSydneyText(utcNow),
                    ContractId = contract.ContractId,
                    Mode = contract.Mode,
                    Currency = contract.PriceCurrency.ToString(),
                    FeeAmount = contract.FeeAmount,
                });
            }

            UpdateReputationLocked(data, contract.SellerLogin, completedDelta: 1, cancelledDelta: 0);
            UpdateReputationLocked(data, buyerLogin, completedDelta: 1, cancelledDelta: 0);

            return (true, ("Ok", (EscrowContract?)contract));
        });
    }

    /// <summary>Cancels an open contract atomically and enqueues return of all escrowed seller goods.</summary>
    /// <param name="actorLogin">Requesting actor login.</param>
    /// <param name="contractId">Contract identifier.</param>
    /// <param name="isAdmin">Whether triggered by admin override.</param>
    /// <param name="reason">Cancellation reason.</param>
    /// <param name="utcNow">Current UTC time.</param>
    /// <returns>Status code and affected contract.</returns>
    public (string Error, EscrowContract? Contract) CancelContract(
        string actorLogin,
        string contractId,
        bool isAdmin,
        string reason,
        DateTime utcNow)
    {
        return this._store.Mutate(data =>
        {
            var contract = data.Contracts.FirstOrDefault(c => string.Equals(c.ContractId, contractId, StringComparison.OrdinalIgnoreCase));
            if (contract is null)
            {
                return (false, ("NotFound", (EscrowContract?)null));
            }

            var canAdminCancelFrozen = isAdmin
                && (contract.Status == EscrowContractStatus.Frozen
                    || (contract.FrozenByAdmin && contract.Status is not (EscrowContractStatus.Completed or EscrowContractStatus.Cancelled or EscrowContractStatus.Expired)));
            if (contract.Status != EscrowContractStatus.Open && !canAdminCancelFrozen)
            {
                return (false, ("NotOpen", (EscrowContract?)null));
            }

            if (!isAdmin && contract.FrozenByAdmin)
            {
                return (false, ("Frozen", (EscrowContract?)null));
            }

            if (!isAdmin && !string.Equals(contract.SellerLogin, actorLogin, StringComparison.OrdinalIgnoreCase))
            {
                return (false, ("NotSeller", (EscrowContract?)null));
            }

            contract.Status = EscrowContractStatus.Cancelled;
            contract.FrozenByAdmin = false;
            contract.StatusBeforeFreeze = null;
            contract.FrozenAtUtc = null;
            contract.AdminReason = reason;
            contract.ClosedAtUtc = utcNow;
            EscrowHostVndEngine.OwePaymentOnHoldBackLocked(contract);

            var bondRefund = contract.DirectVnd is { SellerBondCoins: > 0, BondReleased: false, BondForfeited: false } dv ? dv.SellerBondCoins : 0;
            if (bondRefund > 0 && contract.DirectVnd is not null)
            {
                contract.DirectVnd.BondReleased = true;
            }

            data.OwedDeliveries.Add(new EscrowOwedDelivery
            {
                ContractId = contract.ContractId,
                RecipientLogin = contract.SellerLogin,
                ReasonEn = $"Cancelled escrow {contract.ContractId} return",
                ReasonVi = $"Hoàn trả hàng hủy hợp đồng {contract.ContractId}",
                Items = contract.Items.ToList(),
                Zen = contract.EscrowedZen,
                Jewels = contract.EscrowedJewels.ToList(),
                CoinCurrency = contract.DirectVnd?.SellerBondCurrency ?? EscrowCurrency.WCoinC,
                Coins = bondRefund,
                CreatedAtUtc = utcNow,
            });

            if (!isAdmin)
            {
                UpdateReputationLocked(data, contract.SellerLogin, completedDelta: 0, cancelledDelta: 1);
            }

            return (true, ("Ok", (EscrowContract?)contract));
        });
    }

    /// <summary>
    /// Removes a contract which was just created when the seller's save failed: the goods are still the seller's in the
    /// database, so the contract mustn't hold them too. Only an open contract which nobody has taken is removed.
    /// </summary>
    /// <param name="contractId">The contract.</param>
    /// <returns><c>true</c>, if it was removed.</returns>
    public bool WithdrawUnsavedContract(string contractId)
    {
        return this._store.Mutate(data =>
        {
            var contract = data.Contracts.FirstOrDefault(c => string.Equals(c.ContractId, contractId, StringComparison.OrdinalIgnoreCase));
            if (contract is null || contract.Status != EscrowContractStatus.Open || !string.IsNullOrEmpty(contract.AcceptedByLogin))
            {
                return (false, false);
            }

            data.Contracts.Remove(contract);
            RemoveFeeLedgerLocked(data, contract.ContractId);
            return (true, true);
        });
    }

    /// <summary>
    /// Whether the hold of a contract can be ended with "unfreeze". One whose money has to go back to the buyer
    /// (<see cref="EscrowHostVndEngine.IsClosedByPayment"/>) would be for sale again; it ends with a cancel.
    /// </summary>
    /// <param name="contract">The contract.</param>
    /// <returns><c>true</c>, if it's held and may go on.</returns>
    public static bool CanUnfreeze(EscrowContract contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        return (contract.Status == EscrowContractStatus.Frozen || contract.FrozenByAdmin)
            && !(StatusAfterHold(contract) is EscrowContractStatus.Open or EscrowContractStatus.ReservedForPayment
                && EscrowHostVndEngine.IsClosedByPayment(contract));
    }

    /// <summary>
    /// Freezes or unfreezes a contract by admin action. The time of a frozen contract stands still: when it's unfrozen,
    /// its deadlines move by the length of the hold. Some can't be unfrozen, see <see cref="CanUnfreeze"/>.
    /// </summary>
    /// <param name="contractId">Contract identifier.</param>
    /// <param name="freeze">True to freeze, false to unfreeze.</param>
    /// <param name="reason">Admin reason note.</param>
    /// <param name="utcNow">The time; the current one when it's not given.</param>
    /// <returns><see langword="true"/> when updated.</returns>
    public bool SetFrozen(string contractId, bool freeze, string reason, DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        return this._store.Mutate(data =>
        {
            var contract = data.Contracts.FirstOrDefault(c => string.Equals(c.ContractId, contractId, StringComparison.OrdinalIgnoreCase));
            if (contract is null || contract.Status is EscrowContractStatus.Completed or EscrowContractStatus.Cancelled or EscrowContractStatus.Expired)
            {
                return (false, false);
            }

            if (freeze)
            {
                if (contract.Status != EscrowContractStatus.Frozen)
                {
                    contract.StatusBeforeFreeze = contract.Status;
                    contract.FrozenAtUtc = now;
                }

                contract.FrozenByAdmin = true;
                contract.Status = EscrowContractStatus.Frozen;
            }
            else
            {
                if (!CanUnfreeze(contract))
                {
                    // Not frozen (any more): a second click mustn't put a reserved contract back on sale.
                    return (false, false);
                }

                if (contract.Status == EscrowContractStatus.Frozen)
                {
                    contract.Status = StatusAfterHold(contract);
                }

                contract.FrozenByAdmin = false;
                contract.StatusBeforeFreeze = null;
                MoveDeadlinesByHoldLocked(contract, now);
            }

            contract.AdminReason = reason;
            if (!freeze && contract.HostVnd is { PayoutStatus: EscrowHostVndEngine.PaidOnHoldStatus })
            {
                // The buyer paid the host during the hold: the contract goes on as paid.
                EscrowHostVndEngine.CompletePaidLocked(this._cfg, data, contract, now);
            }

            return (true, true);
        });
    }

    /// <summary>Expires all open contracts past deadline and returns seller goods into owed deliveries.</summary>
    /// <param name="utcNow">Current UTC time.</param>
    /// <returns>Number of expired contracts.</returns>
    public int ExpireDueContracts(DateTime utcNow)
    {
        return this._store.Mutate(data =>
        {
            var count = 0;
            foreach (var c in data.Contracts.Where(c => c.Status == EscrowContractStatus.Open && !c.FrozenByAdmin && utcNow >= c.ExpiresAtUtc))
            {
                ExpireSingleLocked(data, c, utcNow);
                count++;
            }

            return (count > 0, count);
        });
    }

    /// <summary>Returns owed deliveries queued for <paramref name="login"/>.</summary>
    /// <param name="login">Account login.</param>
    /// <returns>Queued deliveries.</returns>
    public List<EscrowOwedDelivery> PeekOwedDeliveries(string login) =>
        this._store.Read(d => d.OwedDeliveries.Where(o => string.Equals(o.RecipientLogin, login, StringComparison.OrdinalIgnoreCase)).ToList());

    /// <summary>
    /// Takes an owed delivery out of the store, so it can be handed over exactly once. When the hand-over
    /// fails (no room in the bag), <see cref="RestoreOwedDelivery"/> puts it back.
    /// </summary>
    /// <param name="deliveryId">Delivery id.</param>
    /// <returns>The stored delivery; <c>null</c> when it was already taken.</returns>
    public EscrowOwedDelivery? TakeOwedDelivery(string deliveryId)
    {
        return this._store.Mutate(d =>
        {
            var index = d.OwedDeliveries.FindIndex(o => string.Equals(o.DeliveryId, deliveryId, StringComparison.Ordinal));
            if (index < 0)
            {
                return (false, (EscrowOwedDelivery?)null);
            }

            var taken = d.OwedDeliveries[index];
            d.OwedDeliveries.RemoveAt(index);
            return (true, taken);
        });
    }

    /// <summary>Puts a delivery back which was taken with <see cref="TakeOwedDelivery"/> but couldn't be handed over.</summary>
    /// <param name="delivery">The delivery.</param>
    public void RestoreOwedDelivery(EscrowOwedDelivery delivery)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        this._store.Mutate(d =>
        {
            if (d.OwedDeliveries.Any(o => string.Equals(o.DeliveryId, delivery.DeliveryId, StringComparison.Ordinal)))
            {
                return (false, true);
            }

            d.OwedDeliveries.Add(delivery);
            return (true, true);
        });
    }

    /// <summary>
    /// K3: whether an item of <paramref name="contract"/> is bound now, by the serials in the snapshots (entries made
    /// before have none and aren't seen here; their claim checks the held item).
    /// </summary>
    /// <param name="contract">The contract.</param>
    /// <returns><c>true</c>, if an item is bound.</returns>
    public static bool AnyItemBound(EscrowContract contract)
    {
        ArgumentNullException.ThrowIfNull(contract);
        return contract.Items.Any(i => i.Serial is { } serial && serial != Guid.Empty && HNMO.Interfaces.GiftItemRegistry.IsBound(serial));
    }

    /// <summary>
    /// K3: refuses a completion (Direct VND, host VND, admin) of a contract with a bound item, before anything moves: the
    /// contract is frozen and gets an admin alert. The buyer's money was paid outside the game, so it can't be refunded
    /// here; the admin settles it. Called under the store's lock.
    /// </summary>
    /// <param name="contract">The contract.</param>
    /// <param name="how">What was refused (for the alert).</param>
    /// <param name="utcNow">The time.</param>
    /// <returns><c>true</c>, if the completion is refused.</returns>
    public static bool RefuseBoundCompletionLocked(EscrowContract contract, string how, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(contract);
        if (!AnyItemBound(contract))
        {
            return false;
        }

        contract.FrozenByAdmin = true;
        if (contract.Status != EscrowContractStatus.Frozen)
        {
            contract.StatusBeforeFreeze ??= contract.Status;
            contract.Status = EscrowContractStatus.Frozen;
            contract.FrozenAtUtc = utcNow;
        }

        contract.BoundAlertCode = "CompletionRefused";
        contract.BoundAlertAtUtc = utcNow;
        contract.AdminReason = $"K3: {how} was refused, an item is bound ({ToSydneyText(utcNow)}).";
        if (contract.HostVnd is { } host)
        {
            host.PayoutStatus = "RefundOwed";
        }

        return true;
    }

    /// <summary>
    /// K3: whether <paramref name="delivery"/> holds the goods of a completed, paid contract for its buyer, with no bound
    /// alert raised yet.
    /// </summary>
    /// <param name="delivery">The delivery.</param>
    /// <returns><c>true</c>, if it is a paid sale's goods.</returns>
    public bool IsPaidSaleDelivery(EscrowOwedDelivery delivery)
    {
        ArgumentNullException.ThrowIfNull(delivery);
        return this._store.Read(d => d.Contracts.Any(c =>
            string.Equals(c.ContractId, delivery.ContractId, StringComparison.OrdinalIgnoreCase)
            && c.Status == EscrowContractStatus.Completed
            && c.BoundAlertCode.Length == 0
            && string.Equals(c.AcceptedByLogin, delivery.RecipientLogin, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Gets a copy of the items of a contract (to read their held state).</summary>
    /// <param name="contractId">The contract.</param>
    /// <returns>The items; empty when the contract is gone.</returns>
    public IReadOnlyList<EscrowItemSnapshot> GetContractItems(string contractId) => this._store.Read(d =>
        d.Contracts.FirstOrDefault(c => string.Equals(c.ContractId, contractId, StringComparison.OrdinalIgnoreCase))?.Items.ToList() ?? []);

    /// <summary>
    /// K3 (round 8): freezes a paid sale whose held item is bound now, in one store change. Nothing is ever refunded or
    /// undone automatically: what is left of the goods (<paramref name="stillHeldItems"/> with the escrowed Zen and jewels
    /// of the delivery) and the seller's unclaimed payouts go to <see cref="EscrowStoreData.FrozenBoundDeliveries"/>, and
    /// the contract gets an alert for an admin, who settles it with the audited actions (return the goods, release the
    /// payout, mark settled). A payout being claimed (marked) stays with its claim: given, it is the seller's; not given, it
    /// is frozen when the claim ends. The alert code tells the admin what was found: <c>CoinPrice</c>,
    /// <c>OffPlatformPrice</c>, <c>PartlyDelivered</c>, <c>PayoutClaimed</c>, or <c>BoundAfterSale</c> (whole goods, payout
    /// waiting). Nothing here creates Zen, jewels or coins.
    /// </summary>
    /// <param name="deliveryId">The buyer's goods delivery.</param>
    /// <param name="stillHeldItems">The items of the delivery still in their escrow storage; only these are frozen.</param>
    /// <param name="allItemsStillHeld">Whether every item of the contract is still in its escrow storage (for the code).</param>
    /// <param name="utcNow">The time.</param>
    /// <returns>What was frozen; <c>null</c> when the delivery or its contract is gone, or it was frozen before.</returns>
    public EscrowBoundSaleFrozen? ResolveBoundSale(string deliveryId, IReadOnlyList<EscrowItemSnapshot> stillHeldItems, bool allItemsStillHeld, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(stillHeldItems);
        return this._store.Mutate(d =>
        {
            var delivery = d.OwedDeliveries.FirstOrDefault(o => string.Equals(o.DeliveryId, deliveryId, StringComparison.Ordinal));
            var contract = delivery is null ? null : d.Contracts.FirstOrDefault(c => string.Equals(c.ContractId, delivery.ContractId, StringComparison.OrdinalIgnoreCase));
            if (delivery is null || contract is null || contract.BoundAlertCode.Length > 0)
            {
                return (false, (EscrowBoundSaleFrozen?)null);
            }

            var payouts = SellerPayoutsLocked(d, contract);
            var isZen = contract.PriceCurrency == EscrowCurrency.Zen;
            var isJewel = contract.PriceCurrency is >= EscrowCurrency.JewelBless and <= EscrowCurrency.JewelLife;
            var isCoin = contract.PriceCurrency is EscrowCurrency.WCoinC or EscrowCurrency.WCoinP or EscrowCurrency.GoblinPoints;
            var whole = allItemsStillHeld
                && contract.Items.Select(i => i.StorageId).ToHashSet().SetEquals(delivery.Items.Select(i => i.StorageId))
                && delivery.Zen == contract.EscrowedZen
                && JewelTotal(delivery.Jewels) == JewelTotal(contract.EscrowedJewels);
            var payoutWaiting = contract.NetSellerProceeds <= 0
                || (isZen && payouts.Sum(p => p.Zen) == contract.NetSellerProceeds)
                || (isJewel && payouts.Sum(p => (long)p.Jewels.Sum(j => j.Quantity)) == contract.NetSellerProceeds);
            var reason = contract.PriceCurrency switch
            {
                _ when isCoin => "CoinPrice",
                _ when !isZen && !isJewel => "OffPlatformPrice",
                _ when !whole => "PartlyDelivered",
                _ when !payoutWaiting => "PayoutClaimed",
                _ => "BoundAfterSale",
            };

            // SF-B: whatever the code, the seller has the payout when it isn't among the unclaimed payouts (claimed, or being
            // claimed) or the price was coins (given at the accept); while the alert is open the goods don't go back to them.
            if (!payoutWaiting || isCoin)
            {
                contract.BoundPayoutClaimedBy = contract.SellerLogin;
            }

            delivery.Items = stillHeldItems.ToList();
            FreezeLocked(d, contract, delivery, payouts, reason, utcNow);
            return (true, (EscrowBoundSaleFrozen?)new EscrowBoundSaleFrozen(contract.ContractId, contract.AcceptedByLogin, contract.SellerLogin, contract.PriceCurrency, contract.BuyerTotalDebit, reason));
        });
    }

    /// <summary>
    /// K3: freezes a paid sale whose item was found bound while its goods were being given (after the check of
    /// <see cref="ResolveBoundSale"/>): what is left of the goods (<paramref name="remainingItems"/> with the escrowed Zen
    /// and jewels) and the seller's unclaimed payout are kept for an admin; nothing is refunded.
    /// </summary>
    /// <param name="deliveryId">The buyer's goods delivery.</param>
    /// <param name="remainingItems">The items not given.</param>
    /// <param name="reasonCode">The alert code.</param>
    /// <param name="utcNow">The time.</param>
    /// <returns><c>true</c>, if it was frozen.</returns>
    public bool FreezeBoundSale(string deliveryId, IReadOnlyList<EscrowItemSnapshot> remainingItems, string reasonCode, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(remainingItems);
        return this._store.Mutate(d =>
        {
            var delivery = d.OwedDeliveries.FirstOrDefault(o => string.Equals(o.DeliveryId, deliveryId, StringComparison.Ordinal));
            var contract = delivery is null ? null : d.Contracts.FirstOrDefault(c => string.Equals(c.ContractId, delivery.ContractId, StringComparison.OrdinalIgnoreCase));
            if (delivery is null || contract is null || contract.BoundAlertCode.Length > 0)
            {
                return (false, false);
            }

            delivery.Items = remainingItems.ToList();
            FreezeLocked(d, contract, delivery, SellerPayoutsLocked(d, contract), reasonCode, utcNow);
            return (true, true);
        });
    }

    /// <summary>Gets the deliveries frozen with bound alerts (K3).</summary>
    /// <returns>The deliveries.</returns>
    public IReadOnlyList<EscrowOwedDelivery> PeekFrozenBoundDeliveries() => this._store.Read(d => d.FrozenBoundDeliveries.ToList());

    /// <summary>
    /// K3 (admin): gives a frozen goods delivery (items, escrowed Zen and jewels) back to <paramref name="recipientLogin"/>,
    /// the account which held the items. Refused when the frozen payout was released to that same account: nobody gets
    /// both.
    /// </summary>
    /// <param name="deliveryId">The frozen goods delivery.</param>
    /// <param name="recipientLogin">The account's login.</param>
    /// <returns>What was done.</returns>
    public BoundAdminResult ReturnFrozenGoods(string deliveryId, string recipientLogin)
    {
        if (string.IsNullOrWhiteSpace(recipientLogin))
        {
            return BoundAdminResult.NoRecipient;
        }

        return this._store.Mutate(d =>
        {
            var frozen = d.FrozenBoundDeliveries.FirstOrDefault(o => string.Equals(o.DeliveryId, deliveryId, StringComparison.Ordinal));
            var contract = frozen is null ? null : d.Contracts.FirstOrDefault(c => string.Equals(c.ContractId, frozen.ContractId, StringComparison.OrdinalIgnoreCase));
            if (frozen is null || contract is null || frozen.Items.Count == 0)
            {
                return (false, contract?.BoundGoodsReturnedTo.Length > 0 ? BoundAdminResult.AlreadyDone : BoundAdminResult.NotFound);
            }

            if (string.Equals(PayoutReleasedToLocked(contract), recipientLogin, StringComparison.OrdinalIgnoreCase))
            {
                return (false, BoundAdminResult.WouldGetBoth);
            }

            // SF-B: the seller claimed the payout (or got the coins at the accept): the goods don't go back to the seller
            // while the alert is open; the admin settles the money by hand and marks it settled first.
            if (contract.BoundAlertSettledAtUtc is null && string.Equals(contract.BoundPayoutClaimedBy, recipientLogin, StringComparison.OrdinalIgnoreCase))
            {
                return (false, BoundAdminResult.ClaimedByThem);
            }

            d.FrozenBoundDeliveries.Remove(frozen);
            contract.BoundGoodsReturnedTo = recipientLogin;
            frozen.RecipientLogin = recipientLogin;
            frozen.ClaimId = string.Empty;
            frozen.DeliveryId = $"admin-return-{frozen.DeliveryId}";
            d.OwedDeliveries.Add(frozen);
            return (true, BoundAdminResult.Done);
        });
    }

    /// <summary>
    /// K3 (admin): releases a frozen seller payout to its recipient. Refused when the goods were returned to that same
    /// account: nobody gets both. The payout keeps its delivery id, so its receipt pays it once even if a claim gave it
    /// before it was frozen.
    /// </summary>
    /// <param name="deliveryId">The frozen payout delivery.</param>
    /// <returns>What was done.</returns>
    public BoundAdminResult ReleaseFrozenPayout(string deliveryId) => this._store.Mutate(d =>
    {
        var frozen = d.FrozenBoundDeliveries.FirstOrDefault(o => string.Equals(o.DeliveryId, deliveryId, StringComparison.Ordinal));
        var contract = frozen is null ? null : d.Contracts.FirstOrDefault(c => string.Equals(c.ContractId, frozen.ContractId, StringComparison.OrdinalIgnoreCase));
        if (frozen is null || contract is null || frozen.Items.Count > 0)
        {
            return (false, contract?.BoundPayoutReleased == true || contract?.BoundPayoutClaimedBy.Length > 0 ? BoundAdminResult.AlreadyDone : BoundAdminResult.NotFound);
        }

        if (string.Equals(contract.BoundGoodsReturnedTo, frozen.RecipientLogin, StringComparison.OrdinalIgnoreCase))
        {
            return (false, BoundAdminResult.WouldGetBoth);
        }

        d.FrozenBoundDeliveries.Remove(frozen);
        contract.BoundPayoutReleased = true;
        contract.BoundPayoutReleasedTo = frozen.RecipientLogin;
        frozen.ClaimId = string.Empty;
        d.OwedDeliveries.Add(frozen);
        return (true, BoundAdminResult.Done);
    });

    /// <summary>K3 (admin): marks a contract's bound alert settled (the admin settled the money by hand). What is frozen stays frozen.</summary>
    /// <param name="contractId">The contract.</param>
    /// <param name="adminName">The admin.</param>
    /// <param name="utcNow">The time.</param>
    /// <returns>What was done.</returns>
    public BoundAdminResult SettleBoundAlert(string contractId, string adminName, DateTime utcNow) => this._store.Mutate(d =>
    {
        var contract = d.Contracts.FirstOrDefault(c => string.Equals(c.ContractId, contractId, StringComparison.OrdinalIgnoreCase));
        if (contract is null || contract.BoundAlertCode.Length == 0)
        {
            return (false, BoundAdminResult.NotFound);
        }

        if (contract.BoundAlertSettledAtUtc is not null)
        {
            return (false, BoundAdminResult.AlreadyDone);
        }

        contract.BoundAlertSettledAtUtc = utcNow;
        contract.BoundAlertSettledBy = adminName ?? string.Empty;
        return (true, BoundAdminResult.Done);
    });

    /// <summary>
    /// K3 (MF-C): marks an owed delivery as being given by <paramref name="claimId"/>, before anything is given. A seller
    /// payout marked so counts as claimed for the bound check of its sale, so a buyer's claim meanwhile can't undo the sale
    /// with it. A mark of a claim not running any more (the server stopped) is taken over, except that a seller payout of a
    /// sale frozen meanwhile goes to the frozen deliveries instead (an admin releases it; its receipt pays it once).
    /// </summary>
    /// <param name="deliveryId">The delivery.</param>
    /// <param name="claimId">The claim, from <see cref="PayoutClaims.Begin"/>.</param>
    /// <returns><c>true</c>, if this claim may give it now.</returns>
    public bool BeginClaim(string deliveryId, string claimId) => this._store.Mutate(d =>
    {
        var delivery = d.OwedDeliveries.FirstOrDefault(o => string.Equals(o.DeliveryId, deliveryId, StringComparison.Ordinal));
        if (delivery is null || (delivery.ClaimId.Length > 0 && delivery.ClaimId != claimId && PayoutClaims.IsRunning(delivery.ClaimId)))
        {
            return (false, false);
        }

        if (delivery.ClaimId.Length > 0 && FreezeIfPayoutOfFrozenSaleLocked(d, delivery))
        {
            return (true, false);
        }

        delivery.ClaimId = claimId;
        return (true, true);
    });

    /// <summary>
    /// K3 (round 8): the contracts with a frozen sale whose seller payout is marked by a claim: the payout may still be
    /// being given (the admin page says so), or the claim stopped and the next one settles it.
    /// </summary>
    /// <returns>The contract ids.</returns>
    public IReadOnlySet<string> ContractsWithPayoutBeingClaimed() => this._store.Read(d => d.Contracts
        .Where(c => c.BoundAlertCode.Length > 0 && d.OwedDeliveries.Any(o => o.ClaimId.Length > 0 && IsSellerPayout(o, c)))
        .Select(c => c.ContractId)
        .ToHashSet(StringComparer.OrdinalIgnoreCase));

    /// <summary>
    /// K3 (MF-E): writes what is left of a delivery a claim gave only in part, while the claim still has it marked, in one
    /// store change: the parts given leave it, so a later claim doesn't give them again. Nothing changes when the delivery
    /// is gone or another claim has it.
    /// </summary>
    /// <param name="deliveryId">The delivery.</param>
    /// <param name="claimId">The claim which has it marked.</param>
    /// <param name="items">The items left.</param>
    /// <param name="zen">The Zen left.</param>
    /// <param name="jewels">The jewels left.</param>
    /// <param name="coins">The coins left.</param>
    /// <returns><c>true</c>, if it was written.</returns>
    public bool TrimClaimedDelivery(string deliveryId, string claimId, IReadOnlyList<EscrowItemSnapshot> items, long zen, IReadOnlyList<EscrowJewelLine> jewels, long coins)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(jewels);
        return this._store.Mutate(d =>
        {
            var delivery = d.OwedDeliveries.FirstOrDefault(o => string.Equals(o.DeliveryId, deliveryId, StringComparison.Ordinal) && o.ClaimId == claimId);
            if (delivery is null)
            {
                return (false, false);
            }

            delivery.Items = items.ToList();
            delivery.Zen = zen;
            delivery.Jewels = jewels.ToList();
            delivery.Coins = coins;
            return (true, true);
        });
    }

    /// <summary>
    /// K3 (MF-C, MF-D): ends the claim of a delivery. A given one leaves the store. One certainly not given keeps waiting,
    /// unmarked, except that a seller payout of a sale frozen meanwhile goes to the frozen deliveries. One whose outcome
    /// isn't known keeps its mark: it counts as claimed, and the next claim settles it by its receipt.
    /// </summary>
    /// <param name="deliveryId">The delivery.</param>
    /// <param name="claimId">The claim.</param>
    /// <param name="outcome">How the give ended.</param>
    public void EndClaim(string deliveryId, string claimId, GiveOutcome outcome) => this._store.Mutate(d =>
    {
        var delivery = d.OwedDeliveries.FirstOrDefault(o => string.Equals(o.DeliveryId, deliveryId, StringComparison.Ordinal));
        if (delivery is null || (delivery.ClaimId.Length > 0 && delivery.ClaimId != claimId))
        {
            return (false, false);
        }

        if (outcome == GiveOutcome.Given)
        {
            d.OwedDeliveries.Remove(delivery);
            return (true, true);
        }

        if (outcome == GiveOutcome.Unknown)
        {
            return (false, false);
        }

        if (!FreezeIfPayoutOfFrozenSaleLocked(d, delivery))
        {
            delivery.ClaimId = string.Empty;
        }

        return (true, true);
    });

    /// <summary>
    /// K3: takes bound held items out of a delivery that isn't a paid sale, in one store change: each goes back to the
    /// account which held it, or, with none recorded, to the stuck list for an admin. The rest of the delivery stays.
    /// </summary>
    /// <param name="deliveryId">The delivery.</param>
    /// <param name="items">The bound items.</param>
    /// <param name="utcNow">The time.</param>
    public void SetAsideBoundItems(string deliveryId, IReadOnlyList<EscrowItemSnapshot> items, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(items);
        this._store.Mutate(d =>
        {
            var delivery = d.OwedDeliveries.FirstOrDefault(o => string.Equals(o.DeliveryId, deliveryId, StringComparison.Ordinal));
            if (delivery is null)
            {
                return (false, false);
            }

            var ids = items.Select(i => i.StorageId).ToHashSet();
            var taken = delivery.Items.Where(i => ids.Contains(i.StorageId)).ToList();
            if (taken.Count == 0)
            {
                return (false, false);
            }

            delivery.Items = delivery.Items.Where(i => !ids.Contains(i.StorageId)).ToList();
            foreach (var group in taken.GroupBy(i => i.HeldByLogin, StringComparer.OrdinalIgnoreCase))
            {
                var back = new EscrowOwedDelivery
                {
                    DeliveryId = $"{deliveryId}-bound-{(string.IsNullOrWhiteSpace(group.Key) ? "stuck" : group.Key)}".ToLowerInvariant(),
                    ContractId = delivery.ContractId,
                    RecipientLogin = group.Key ?? string.Empty,
                    ReasonEn = $"Bound item of escrow {delivery.ContractId} returned",
                    ReasonVi = $"Hoàn trả vật phẩm đã khóa của hợp đồng {delivery.ContractId}",
                    Items = group.ToList(),
                    CreatedAtUtc = utcNow,
                };
                var list = string.IsNullOrWhiteSpace(group.Key) ? d.StuckBoundItems : d.OwedDeliveries;
                if (list.FirstOrDefault(o => o.DeliveryId == back.DeliveryId) is { } existing)
                {
                    existing.Items.AddRange(back.Items);
                }
                else
                {
                    list.Add(back);
                }
            }

            return (true, true);
        });
    }

    /// <summary>Gets the bound held items set aside for an admin (K3).</summary>
    /// <returns>The set-aside deliveries.</returns>
    public IReadOnlyList<EscrowOwedDelivery> PeekStuckBoundItems() => this._store.Read(d => d.StuckBoundItems.ToList());

    /// <summary>
    /// K3 (admin): gives a set-aside delivery back to <paramref name="recipientLogin"/> (the account which held the items,
    /// found by its id) as an owed delivery it claims in game.
    /// </summary>
    /// <param name="deliveryId">The set-aside delivery.</param>
    /// <param name="recipientLogin">The account's login.</param>
    /// <returns><c>true</c>, if it was moved.</returns>
    public bool ReturnStuckBoundItems(string deliveryId, string recipientLogin)
    {
        if (string.IsNullOrWhiteSpace(recipientLogin))
        {
            return false;
        }

        return this._store.Mutate(d =>
        {
            var stuck = d.StuckBoundItems.FirstOrDefault(o => string.Equals(o.DeliveryId, deliveryId, StringComparison.Ordinal));
            if (stuck is null)
            {
                return (false, false);
            }

            d.StuckBoundItems.Remove(stuck);
            stuck.RecipientLogin = recipientLogin;
            stuck.DeliveryId = $"admin-return-{stuck.DeliveryId}";
            d.OwedDeliveries.Add(stuck);
            return (true, true);
        });
    }

    /// <summary>Looks up reputation for <paramref name="login"/>.</summary>
    /// <param name="login">Account login.</param>
    /// <returns>Reputation snapshot.</returns>
    public EscrowReputationEntry GetReputation(string login) =>
        this._store.Read(d => d.Reputations.TryGetValue(login, out var rep) ? rep : new EscrowReputationEntry { LoginName = login });

    /// <summary>Changes the trade reputation of <paramref name="login"/>; the caller holds the store's lock.</summary>
    /// <param name="data">The escrow data being changed.</param>
    /// <param name="login">The account.</param>
    /// <param name="completedDelta">Completed contracts to add.</param>
    /// <param name="cancelledDelta">Cancelled contracts to add.</param>
    /// <param name="disputesLostDelta">Lost disputes to add.</param>
    internal static void ApplyReputationLocked(EscrowStoreData data, string login, int completedDelta, int cancelledDelta, int disputesLostDelta = 0)
    {
        if (string.IsNullOrWhiteSpace(login))
        {
            return;
        }

        if (!data.Reputations.TryGetValue(login, out var rep))
        {
            rep = new EscrowReputationEntry { LoginName = login };
            data.Reputations[login] = rep;
        }

        rep.Completed += completedDelta;
        rep.Cancelled += cancelledDelta;
        rep.DisputesLost += disputesLostDelta;
        rep.Score = Math.Max(0, (rep.Completed * 10) - (rep.Cancelled * 2) - (rep.DisputesLost * 25));
    }

    /// <summary>
    /// Puts the contract's goods into the buyer's owed deliveries and starts their trade hold; the caller holds the
    /// store's lock.
    /// </summary>
    /// <param name="cfg">The escrow configuration.</param>
    /// <param name="data">The escrow data being changed.</param>
    /// <param name="contract">The completed contract.</param>
    /// <param name="buyerLogin">The buyer's account.</param>
    /// <param name="utcNow">The current time.</param>
    internal static void RecordCooldownAndDeliverToBuyerLocked(
        EscrowConfiguration cfg,
        EscrowStoreData data,
        EscrowContract contract,
        string buyerLogin,
        DateTime utcNow)
    {
        DateTime? cooldownUntil = cfg.PostEscrowTradeCooldownHours > 0
            ? utcNow.AddHours(cfg.PostEscrowTradeCooldownHours)
            : null;
        if (cooldownUntil is { } until)
        {
            foreach (var it in contract.Items)
            {
                data.ItemTradeCooldowns.Add(new EscrowTradeCooldownEntry
                {
                    LoginName = buyerLogin,
                    Group = it.Group,
                    Number = it.Number,
                    Level = it.Level,
                    Serial = it.Serial,
                    ItemName = it.NameEn,
                    LockedUntilUtc = until,
                });
            }

            data.ItemTradeCooldowns.RemoveAll(c => c.LockedUntilUtc <= utcNow.AddDays(-1));
        }

        data.OwedDeliveries.Add(new EscrowOwedDelivery
        {
            ContractId = contract.ContractId,
            RecipientLogin = buyerLogin,
            ReasonEn = $"Escrow contract {contract.ContractId} purchase",
            ReasonVi = $"Nhận vật phẩm hợp đồng ký gửi {contract.ContractId}",
            Items = contract.Items.ToList(),
            Zen = contract.EscrowedZen,
            Jewels = contract.EscrowedJewels.ToList(),
            CreatedAtUtc = utcNow,
            ItemTradeCooldownUntilUtc = cooldownUntil,
        });
    }

    private static EscrowContractStatus StatusAfterHold(EscrowContract contract)
        => contract.Status == EscrowContractStatus.Frozen ? contract.StatusBeforeFreeze ?? EscrowContractStatus.Open : contract.Status;

    /// <summary>Moves the deadlines of a contract by the length of its hold, so nobody loses time by it.</summary>
    private static void MoveDeadlinesByHoldLocked(EscrowContract contract, DateTime utcNow)
    {
        var frozenAt = contract.FrozenAtUtc;
        contract.FrozenAtUtc = null;
        if (frozenAt is not { } since || utcNow <= since)
        {
            return;
        }

        var length = utcNow - since;
        contract.ExpiresAtUtc += length;
        contract.ExpiresAtSydney = ToSydneyText(contract.ExpiresAtUtc);
        if (contract.DirectVnd is { } direct)
        {
            // The dispute for a late answer of the seller counts from the time the buyer paid.
            direct.BuyerMarkedPaidAtUtc += length;
            if (direct.PaymentDeadlineUtc is { } deadline)
            {
                direct.PaymentDeadlineUtc = deadline + length;
                direct.PaymentDeadlineSydney = ToSydneyText(deadline + length);
            }
        }

        if (contract.HostVnd is { PaymentDeadlineUtc: { } hostDeadline } host)
        {
            host.PaymentDeadlineUtc = hostDeadline + length;
            host.PaymentDeadlineSydney = ToSydneyText(hostDeadline + length);
        }
    }

    private static void ExpireSingleLocked(EscrowStoreData data, EscrowContract contract, DateTime utcNow)
    {
        contract.Status = EscrowContractStatus.Expired;
        contract.ClosedAtUtc = utcNow;
        var bondRefund = contract.DirectVnd is { SellerBondCoins: > 0, BondReleased: false, BondForfeited: false } dv ? dv.SellerBondCoins : 0;
        if (bondRefund > 0 && contract.DirectVnd is not null)
        {
            contract.DirectVnd.BondReleased = true;
        }

        data.OwedDeliveries.Add(new EscrowOwedDelivery
        {
            ContractId = contract.ContractId,
            RecipientLogin = contract.SellerLogin,
            ReasonEn = $"Expired escrow {contract.ContractId} return",
            ReasonVi = $"Hoàn trả hàng hết hạn hợp đồng {contract.ContractId}",
            Items = contract.Items.ToList(),
            Zen = contract.EscrowedZen,
            Jewels = contract.EscrowedJewels.ToList(),
            CoinCurrency = contract.DirectVnd?.SellerBondCurrency ?? EscrowCurrency.WCoinC,
            Coins = bondRefund,
            CreatedAtUtc = utcNow,
        });
    }

    /// <summary>
    /// K3 (SF-A): closes a delivery left marked by a claim which stopped, whose receipts show it was given. A seller payout
    /// of a frozen sale is recorded as claimed by the seller, so the admin page says so and the goods don't go back to the
    /// seller as well.
    /// </summary>
    /// <param name="deliveryId">The delivery.</param>
    /// <param name="staleClaimId">The mark it was left with.</param>
    public void RecordStaleClaimGiven(string deliveryId, string staleClaimId) => this._store.Mutate(d =>
    {
        var delivery = d.OwedDeliveries.FirstOrDefault(o => string.Equals(o.DeliveryId, deliveryId, StringComparison.Ordinal) && o.ClaimId == staleClaimId);
        if (delivery is null)
        {
            return (false, false);
        }

        d.OwedDeliveries.Remove(delivery);
        var contract = d.Contracts.FirstOrDefault(c => string.Equals(c.ContractId, delivery.ContractId, StringComparison.OrdinalIgnoreCase));
        if (contract is not null && contract.BoundAlertCode.Length > 0 && IsSellerPayout(delivery, contract))
        {
            contract.BoundPayoutClaimedBy = delivery.RecipientLogin;
        }

        return (true, true);
    });

    /// <summary>The login a frozen payout was released to; records from before the login was kept count as the seller.</summary>
    private static string PayoutReleasedToLocked(EscrowContract contract)
        => contract.BoundPayoutReleasedTo.Length > 0 ? contract.BoundPayoutReleasedTo : contract.BoundPayoutReleased ? contract.SellerLogin : string.Empty;

    /// <summary>The seller's payouts of <paramref name="contract"/> still owed and not being claimed (a claim's mark counts as claimed).</summary>
    private static List<EscrowOwedDelivery> SellerPayoutsLocked(EscrowStoreData d, EscrowContract contract) => d.OwedDeliveries
        .Where(o => IsSellerPayout(o, contract) && o.ClaimId.Length == 0)
        .ToList();

    private static bool IsSellerPayout(EscrowOwedDelivery o, EscrowContract contract)
        => string.Equals(o.ContractId, contract.ContractId, StringComparison.OrdinalIgnoreCase)
            && string.Equals(o.RecipientLogin, contract.SellerLogin, StringComparison.OrdinalIgnoreCase)
            && o.Items.Count == 0
            && o.Coins == 0
            && (o.Zen > 0 || o.Jewels.Count > 0);

    private static bool FreezeIfPayoutOfFrozenSaleLocked(EscrowStoreData d, EscrowOwedDelivery delivery)
    {
        var contract = d.Contracts.FirstOrDefault(c => string.Equals(c.ContractId, delivery.ContractId, StringComparison.OrdinalIgnoreCase));
        if (contract is null || contract.BoundAlertCode.Length == 0 || contract.BoundPayoutReleased || !IsSellerPayout(delivery, contract))
        {
            return false;
        }

        d.OwedDeliveries.Remove(delivery);
        delivery.ClaimId = string.Empty;
        d.FrozenBoundDeliveries.Add(delivery);

        // It wasn't given: the seller hasn't claimed it after all.
        contract.BoundPayoutClaimedBy = string.Empty;
        return true;
    }

    private static long JewelTotal(IEnumerable<EscrowJewelLine> jewels) => jewels.Sum(j => (long)j.Quantity);

    private static void FreezeLocked(EscrowStoreData d, EscrowContract contract, EscrowOwedDelivery goods, IReadOnlyList<EscrowOwedDelivery> payouts, string reasonCode, DateTime utcNow)
    {
        d.OwedDeliveries.Remove(goods);
        goods.ClaimId = string.Empty;
        d.FrozenBoundDeliveries.Add(goods);
        foreach (var payout in payouts)
        {
            d.OwedDeliveries.Remove(payout);
            d.FrozenBoundDeliveries.Add(payout);
        }

        contract.BoundAlertCode = reasonCode;
        contract.BoundAlertAtUtc = utcNow;
        contract.AdminReason = $"K3: an item was bound after the sale; frozen for an admin, nothing refunded ({reasonCode}, {ToSydneyText(utcNow)}).";
    }

    /// <summary>Returns cumulative host fees grouped by currency without dropping entries trimmed past the 500-row ledger cap.</summary>
    /// <returns>Currency-keyed total fees.</returns>
    public Dictionary<string, long> GetCumulativeFeeTotals() => this._store.Read(data =>
    {
        EnsureFeeTotalsSeededLocked(data);
        return new Dictionary<string, long>(data.CumulativeFeeTotals, StringComparer.OrdinalIgnoreCase);
    });

    internal static void RecordFeeLedgerLocked(EscrowStoreData data, EscrowFeeLedgerEntry entry)
    {
        EnsureFeeTotalsSeededLocked(data);
        if (entry.FeeAmount > 0 && !string.IsNullOrWhiteSpace(entry.Currency))
        {
            var current = data.CumulativeFeeTotals.GetValueOrDefault(entry.Currency);
            data.CumulativeFeeTotals[entry.Currency] = checked(current + entry.FeeAmount);
        }

        data.FeeLedger.Insert(0, entry);
        if (data.FeeLedger.Count > MaxFeeLedgerEntries)
        {
            data.FeeLedger = data.FeeLedger.Take(MaxFeeLedgerEntries).ToList();
        }
    }

    internal static void RemoveFeeLedgerLocked(EscrowStoreData data, string contractId)
    {
        if (string.IsNullOrWhiteSpace(contractId))
        {
            return;
        }

        EnsureFeeTotalsSeededLocked(data);
        for (var i = data.FeeLedger.Count - 1; i >= 0; i--)
        {
            var entry = data.FeeLedger[i];
            if (!string.Equals(entry.ContractId, contractId, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (entry.FeeAmount > 0 && !string.IsNullOrWhiteSpace(entry.Currency) && data.CumulativeFeeTotals.TryGetValue(entry.Currency, out var current))
            {
                data.CumulativeFeeTotals[entry.Currency] = Math.Max(0, current - entry.FeeAmount);
            }

            data.FeeLedger.RemoveAt(i);
        }
    }

    private static void EnsureFeeTotalsSeededLocked(EscrowStoreData data)
    {
        if (data.FeeTotalsInitialized)
        {
            return;
        }

        data.CumulativeFeeTotals = data.FeeLedger
            .Where(f => f.FeeAmount > 0 && !string.IsNullOrWhiteSpace(f.Currency))
            .GroupBy(f => f.Currency, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.Sum(x => x.FeeAmount), StringComparer.OrdinalIgnoreCase);
        data.FeeTotalsInitialized = true;
    }

    private static void UpdateReputationLocked(EscrowStoreData data, string login, int completedDelta, int cancelledDelta) =>
        ApplyReputationLocked(data, login, completedDelta, cancelledDelta, 0);
}
