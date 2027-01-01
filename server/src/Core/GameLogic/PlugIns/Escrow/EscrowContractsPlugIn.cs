// <copyright file="EscrowContractsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using Microsoft.Extensions.Logging;

/// <summary>Peer-to-peer escrow contract system (<c>/contract</c>, <c>/escrow</c>).</summary>
[Guid("5A9D3F10-6C4E-4B18-9A72-1E3D5F7A9B02")]
[PlugIn]
[Display(Name = nameof(PlugInResources.EscrowContractsPlugIn_Name), Description = nameof(PlugInResources.EscrowContractsPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class EscrowContractsPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<EscrowConfiguration>, ISupportDefaultCustomConfiguration
{
    public const string SectionKey = "escrow";

    /// <summary>English prompt queued when a seller cancels an open contract offline.</summary>
    public const string OfflineCancelPromptEn = "Contract cancelled. Claim your returned goods in game with /escrow claim.";

    /// <summary>Vietnamese prompt queued when a seller cancels an open contract offline.</summary>
    public const string OfflineCancelPromptVi = "Hợp đồng đã hủy. Hãy nhận lại vật phẩm/tài sản trong game bằng lệnh /escrow claim.";

    /// <summary>Window during which direct player-to-player escrow disputes stay open after reservation lapse.</summary>
    public static readonly TimeSpan DisputeWindowAfterLapse = TimeSpan.FromHours(24);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    private static readonly string[] CoinCurrencies = ["WCoinC", "WCoinP", "GoblinPoints"];

    /// <summary>Lifecycle status of an escrow contract.</summary>
    public enum EscrowContractStatus
    {
        Pending = 0,
        Paid = 1,
        Held = 2,
        Released = 3,
        Disputed = 4,
        Resolved = 5,
        Cancelled = 6,
    }

    /// <inheritdoc />
    public EscrowConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the backing state store.</summary>
    public IHnmoStateStore StateStore { get; set; } = HnmoStateStore.Shared;

    /// <summary>Finds the active <see cref="EscrowContractsPlugIn"/> on <paramref name="context"/>.</summary>
    public static EscrowContractsPlugIn? Find(IGameContext context)
        => new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<EscrowContractsPlugIn>();

    /// <summary>Determines whether a direct player-to-player escrow dispute may still be opened at <paramref name="utcNow"/>.</summary>
    /// <param name="contract">The contract.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns><c>true</c> while within <see cref="DisputeWindowAfterLapse"/> after <see cref="EscrowContract.ReservationLapsedUtc"/>.</returns>
    public static bool CanOpenDispute(EscrowContract contract, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(contract);
        if (contract.Status is EscrowContractStatus.Released or EscrowContractStatus.Resolved or EscrowContractStatus.Cancelled)
        {
            return false;
        }

        return contract.ReservationLapsedUtc is not { } lapsed
            || utcNow.ToUniversalTime() < lapsed.ToUniversalTime() + DisputeWindowAfterLapse;
    }

    /// <summary>Formats a UTC timestamp in the host's configured time zone (defaulting to <see cref="TimeZoneInfo.Local"/>).</summary>
    /// <param name="utcTime">The UTC timestamp.</param>
    /// <param name="timeZoneId">Optional configured time zone ID.</param>
    /// <returns>The formatted local timestamp with offset.</returns>
    public static string FormatHostTime(DateTime utcTime, string? timeZoneId)
    {
        var tz = EscrowConfiguration.ResolveTimeZone(timeZoneId);
        var utc = DateTime.SpecifyKind(utcTime.ToUniversalTime(), DateTimeKind.Utc);
        var local = TimeZoneInfo.ConvertTimeFromUtc(utc, tz);
        var offset = tz.GetUtcOffset(utc);
        var sign = offset < TimeSpan.Zero ? "-" : "+";
        return $"{local.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)} (UTC{sign}{offset.Duration():hh\\:mm})";
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new EscrowConfiguration();

    /// <summary>Computes the escrow fee for <paramref name="amount"/> (minimum fee applies only when percentage &gt; 0; max 0 = uncapped).</summary>
    /// <param name="amount">The positive contract price.</param>
    /// <returns>The computed fee amount.</returns>
    public long ComputeFee(long amount)
    {
        if (amount <= 0)
        {
            return 0;
        }

        var cfg = this.Configuration ?? new EscrowConfiguration();
        var effectivePercent = cfg.EffectiveFeePercent;
        if (effectivePercent <= 0.0)
        {
            return 0;
        }

        var raw = (long)Math.Round(amount * (effectivePercent / 100.0), MidpointRounding.AwayFromZero);
        var fee = Math.Max(Math.Max(0, cfg.MinFee), raw);
        return cfg.MaxFee > 0 ? Math.Min(cfg.MaxFee, fee) : fee;
    }

    /// <summary>Computes the complete fee breakdown honoring the configured <see cref="EscrowFeePayer"/>.</summary>
    /// <param name="amount">The positive contract price.</param>
    /// <returns>The fee, total buyer debit, net seller proceeds, and payer.</returns>
    public (long Fee, long TotalBuyerDebit, long NetSellerProceeds, EscrowFeePayer Payer) ComputeFeeBreakdown(long amount)
    {
        var cfg = this.Configuration ?? new EscrowConfiguration();
        var fee = this.ComputeFee(amount);
        return cfg.FeePayer switch
        {
            EscrowFeePayer.Buyer => (fee, amount + fee, amount, EscrowFeePayer.Buyer),
            EscrowFeePayer.Split => ComputeSplitBreakdown(amount, fee),
            _ => (fee, amount, Math.Max(0L, amount - fee), EscrowFeePayer.Seller),
        };
    }

    /// <summary>Applies a contract transition strictly under <paramref name="player"/>'s persistence lock.</summary>
    /// <param name="player">The player whose persistence lock guards the transition.</param>
    /// <param name="contractId">The contract identifier.</param>
    /// <param name="transition">Mutation callback returning <c>true</c> if the contract was updated.</param>
    /// <returns>The updated contract, or <c>null</c> if not found.</returns>
    public ValueTask<EscrowContract?> TransitionWithPlayerLockAsync(
        Player player,
        string contractId,
        Func<EscrowContract, DateTime, bool> transition)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(transition);
        return player.RunPersistenceExclusiveAsync(() =>
        {
            var cfg = this.Configuration ?? new EscrowConfiguration();
            var nowUtc = player.GameContext.Clock.UtcNow;
            EscrowContract? result = null;
            this.StateStore.Update<EscrowState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new EscrowState();
                if (state.OpenContracts.FirstOrDefault(c => string.Equals(c.Id, contractId, StringComparison.Ordinal)) is { } contract)
                {
                    transition(contract, nowUtc);
                    result = contract;
                }

                return state;
            });
            return ValueTask.FromResult(result);
        });
    }

    /// <summary>
    /// Creates and persists a fully validated escrow contract honoring all host switches, account age,
    /// second-password check, banned items, holding cooldowns, high-value confirmations, self-target guard,
    /// open-contract limit, deadline clamp, and fee math. Persists nothing on any validation failure.
    /// </summary>
    /// <param name="request">The creation request.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>The creation outcome containing either a validation error or the created player-facing view.</returns>
    public EscrowCreateResult CreateContractValidated(EscrowCreateRequest? request, DateTime utcNow)
    {
        if (request is null)
        {
            return EscrowCreateResult.Fail(EscrowCreateError.InvalidRequest, "Invalid escrow request.", "Yêu cầu ký gửi không hợp lệ.");
        }

        var cfg = this.Configuration ?? new EscrowConfiguration();
        if (!cfg.Enabled)
        {
            return EscrowCreateResult.Fail(EscrowCreateError.FeatureDisabled, "Escrow contracts are disabled.", "Hợp đồng ký gửi đang tắt.");
        }

        if (!request.IsAuthenticated || string.IsNullOrWhiteSpace(request.SellerLogin))
        {
            return EscrowCreateResult.Fail(EscrowCreateError.NotSignedIn, "You must be signed in to create a contract.", "Bạn cần đăng nhập để tạo hợp đồng.");
        }

        if (cfg.RequireSecondPassword && !FixedTimeEquals(request.AccountSecurityCode, request.ProvidedSecondPassword))
        {
            return EscrowCreateResult.Fail(EscrowCreateError.SecondPasswordInvalid, "Invalid second password.", "Mật khẩu cấp 2 không hợp lệ.");
        }

        var now = utcNow.ToUniversalTime();
        var minAgeDays = cfg.EffectiveMinAccountAgeDays;
        if (minAgeDays > 0 && request.AccountRegisteredUtc.HasValue)
        {
            if (now - request.AccountRegisteredUtc.Value.ToUniversalTime() < TimeSpan.FromDays(minAgeDays))
            {
                return EscrowCreateResult.Fail(
                    EscrowCreateError.AccountTooNew,
                    $"Account must be at least {minAgeDays} day(s) old to use escrow.",
                    $"Tài khoản phải đạt tối thiểu {minAgeDays} ngày tuổi để tạo hợp đồng.");
            }
        }

        var items = request.OfferedItems ?? [];
        var offeredJewels = request.OfferedJewels ?? new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        if (request.OfferedZen < 0 || offeredJewels.Values.Any(v => v < 0))
        {
            return EscrowCreateResult.Fail(EscrowCreateError.InvalidRequest, "Offered amounts cannot be negative.", "Số lượng tài sản ký gửi không được âm.");
        }

        var totalJewels = offeredJewels.Values.Sum();
        if (items.Count == 0 && request.OfferedZen == 0 && totalJewels == 0)
        {
            return EscrowCreateResult.Fail(EscrowCreateError.EmptyGoods, "Offer at least one item, Zen, or jewel stack.", "Hãy đặt ít nhất 1 vật phẩm, Zen hoặc ngọc.");
        }

        if (ContainsBannedItem(items, cfg.BannedItems))
        {
            return EscrowCreateResult.Fail(EscrowCreateError.BannedItem, "An offered item is banned from escrow.", "Có vật phẩm bị cấm giao dịch ký gửi.");
        }

        var currency = request.PriceCurrency?.Trim() ?? string.Empty;
        var matchedCurrency = cfg.AllowedCurrencies.FirstOrDefault(c => string.Equals(c, currency, StringComparison.OrdinalIgnoreCase));
        if (request.PriceAmount <= 0 || matchedCurrency is null)
        {
            return EscrowCreateResult.Fail(EscrowCreateError.InvalidPrice, "Price must be positive and use an allowed currency.", "Giá phải lớn hơn 0 và dùng loại tiền tệ được phép.");
        }

        var sellerLogin = request.SellerLogin.Trim();
        var sellerCharacter = request.SellerCharacter?.Trim() ?? string.Empty;
        var targetBuyer = request.TargetBuyer?.Trim() ?? string.Empty;
        if (!string.IsNullOrEmpty(targetBuyer)
            && (string.Equals(targetBuyer, sellerLogin, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrEmpty(sellerCharacter) && string.Equals(targetBuyer, sellerCharacter, StringComparison.OrdinalIgnoreCase))))
        {
            return EscrowCreateResult.Fail(EscrowCreateError.SelfTargetBuyer, "Target buyer cannot be yourself.", "Người mua mục tiêu không thể là chính bạn.");
        }

        if (IsHighValue(matchedCurrency, request.PriceAmount, request.OfferedZen, totalJewels, cfg) && !request.ConfirmHighValue)
        {
            return EscrowCreateResult.Fail(
                EscrowCreateError.HighValueConfirmationRequired,
                "High-value contract requires explicit confirmation.",
                "Hợp đồng giá trị cao cần xác nhận rõ ràng trước khi tạo.");
        }

        var deadlineHours = Math.Clamp(
            request.DeadlineHours ?? cfg.EffectiveDefaultDeadlineHours,
            EscrowConfiguration.MinDeadlineHours,
            cfg.EffectiveMaxDeadlineHours);
        var deadlineUtc = now.AddHours(deadlineHours);
        var (fee, buyerDebit, sellerProceeds, feePayer) = this.ComputeFeeBreakdown(request.PriceAmount);
        var realm = NormalizeRealm(request.Realm);
        var cleanItems = items.Select(static i => i with { Name = i.Name ?? string.Empty }).ToList();
        var cleanJewels = offeredJewels
            .Where(static kv => kv.Value > 0 && !string.IsNullOrWhiteSpace(kv.Key))
            .ToDictionary(static kv => kv.Key.Trim(), static kv => kv.Value, StringComparer.OrdinalIgnoreCase);

        EscrowCreateError? stateError = null;
        EscrowContract? created = null;

        this.StateStore.Update<EscrowState>(cfg.FileName, SectionKey, existing =>
        {
            var state = existing ?? new EscrowState();
            foreach (var item in cleanItems)
            {
                if (item.Serial is { } serial && serial != Guid.Empty
                    && state.ItemCooldownsUtc.TryGetValue(serial.ToString("D"), out var cooldownEnd)
                    && cooldownEnd.ToUniversalTime() > now)
                {
                    stateError = EscrowCreateError.ItemOnCooldown;
                    return state;
                }
            }

            var openCount = state.OpenContracts.Count(c =>
                string.Equals(c.SellerLogin, sellerLogin, StringComparison.OrdinalIgnoreCase)
                && c.Status is EscrowContractStatus.Pending or EscrowContractStatus.Paid or EscrowContractStatus.Held or EscrowContractStatus.Disputed);
            if (openCount >= cfg.EffectiveMaxOpenContractsPerAccount)
            {
                stateError = EscrowCreateError.TooManyOpenContracts;
                return state;
            }

            var firstItem = cleanItems.FirstOrDefault();
            created = new EscrowContract
            {
                SellerLogin = sellerLogin,
                SellerCharacter = sellerCharacter,
                TargetBuyer = targetBuyer,
                Realm = realm,
                Currency = matchedCurrency,
                Price = request.PriceAmount,
                FeePayer = feePayer.ToString(),
                FeeAmount = fee,
                TotalBuyerDebit = buyerDebit,
                NetSellerProceeds = sellerProceeds,
                CreatedUtc = now,
                DeadlineUtc = deadlineUtc,
                Status = EscrowContractStatus.Pending,
                OfferedItems = cleanItems,
                OfferedZen = request.OfferedZen,
                OfferedJewels = cleanJewels,
                ItemSerial = firstItem?.Serial,
                ItemName = firstItem?.Name,
                ItemLevel = firstItem?.Level,
                BankName = cfg.IsHostVndActive ? cfg.BankName : null,
                SellerBondAmount = cfg.SellerBondAmount > 0 ? cfg.SellerBondAmount : 0,
            };

            state.OpenContracts.Add(created);
            return state;
        });

        if (stateError is { } err)
        {
            return err switch
            {
                EscrowCreateError.ItemOnCooldown => EscrowCreateResult.Fail(err, "An offered item is on post-escrow holding cooldown.", "Vật phẩm đang trong thời gian chờ sau ký gửi."),
                EscrowCreateError.TooManyOpenContracts => EscrowCreateResult.Fail(err, $"Maximum of {cfg.EffectiveMaxOpenContractsPerAccount} open contracts reached.", $"Bạn đã đạt tối đa {cfg.EffectiveMaxOpenContractsPerAccount} hợp đồng đang mở."),
                _ => EscrowCreateResult.Fail(err, "Unable to create contract.", "Không thể tạo hợp đồng."),
            };
        }

        var contract = created!;
        var view = new EscrowCreatedView
        {
            Id = contract.Id,
            Status = contract.Status,
            CreatedUtc = contract.CreatedUtc,
            DeadlineUtc = contract.DeadlineUtc,
            CreatedDisplay = FormatHostTime(contract.CreatedUtc, cfg.TimeZoneId),
            DeadlineDisplay = FormatHostTime(contract.DeadlineUtc, cfg.TimeZoneId),
            SellerLogin = contract.SellerLogin,
            SellerCharacter = contract.SellerCharacter,
            TargetBuyer = contract.TargetBuyer,
            GoodsSummary = BuildGoodsSummary(contract),
            Currency = contract.Currency,
            Price = contract.Price,
            FeePayer = contract.FeePayer,
            FeeAmount = contract.FeeAmount,
            TotalBuyerDebit = contract.TotalBuyerDebit,
            NetSellerProceeds = contract.NetSellerProceeds,
        };
        return EscrowCreateResult.Ok(view);
    }

    /// <summary>Creates and persists a new escrow contract for <paramref name="item"/>, ensuring its permanent origin ID (<see cref="Item.Serial"/>) is populated for duplicate detection.</summary>
    /// <param name="item">The escrowed item.</param>
    /// <param name="sellerLogin">The seller account login.</param>
    /// <param name="buyerLogin">The buyer account login.</param>
    /// <param name="currency">The contract currency.</param>
    /// <param name="price">The contract price.</param>
    /// <param name="createdUtc">The UTC creation timestamp.</param>
    /// <param name="deadlineUtc">The UTC contract deadline.</param>
    /// <returns>The created escrow contract.</returns>
    public EscrowContract CreateContract(
        Item item,
        string sellerLogin,
        string buyerLogin,
        string currency,
        long price,
        DateTime createdUtc,
        DateTime deadlineUtc)
    {
        ArgumentNullException.ThrowIfNull(item);
        var cfg = this.Configuration ?? new EscrowConfiguration();
        var serial = item.EnsureSerial();
        var (fee, buyerDebit, sellerProceeds, feePayer) = this.ComputeFeeBreakdown(price);
        var contract = new EscrowContract
        {
            SellerLogin = sellerLogin,
            BuyerLogin = buyerLogin,
            TargetBuyer = buyerLogin,
            Currency = currency,
            Price = price,
            FeePayer = feePayer.ToString(),
            FeeAmount = fee,
            TotalBuyerDebit = buyerDebit,
            NetSellerProceeds = sellerProceeds,
            CreatedUtc = createdUtc.ToUniversalTime(),
            DeadlineUtc = deadlineUtc.ToUniversalTime(),
            Status = EscrowContractStatus.Pending,
            ItemSerial = serial,
            ItemName = item.Definition?.Name.ToString() ?? string.Empty,
            ItemLevel = item.Level,
        };

        this.StateStore.Update<EscrowState>(cfg.FileName, SectionKey, existing =>
        {
            var state = existing ?? new EscrowState();
            state.OpenContracts.Add(contract);
            return state;
        });

        return contract;
    }

    /// <summary>Cancels an open <see cref="EscrowContractStatus.Pending"/> contract owned by <paramref name="sellerLogin"/> offline and queues returned goods to owed deliveries with EN/VI claim prompts.</summary>
    /// <param name="contractId">The contract identifier.</param>
    /// <param name="sellerLogin">The cancelling seller account login.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>Outcome tuple with the queued owed delivery on success.</returns>
    public (bool Success, string? Error, EscrowOwedDelivery? OwedDelivery) CancelContractOffline(string contractId, string sellerLogin, DateTime utcNow)
    {
        if (string.IsNullOrWhiteSpace(contractId) || string.IsNullOrWhiteSpace(sellerLogin))
        {
            return (false, "invalidRequest", null);
        }

        var cfg = this.Configuration ?? new EscrowConfiguration();
        var now = utcNow.ToUniversalTime();
        string? error = null;
        EscrowOwedDelivery? delivery = null;

        this.StateStore.Update<EscrowState>(cfg.FileName, SectionKey, existing =>
        {
            var state = existing ?? new EscrowState();
            var contract = state.OpenContracts.FirstOrDefault(c => string.Equals(c.Id, contractId.Trim(), StringComparison.Ordinal));
            if (contract is null)
            {
                error = "notFound";
                return state;
            }

            if (!string.Equals(contract.SellerLogin, sellerLogin.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                error = "forbidden";
                return state;
            }

            if (contract.Status != EscrowContractStatus.Pending)
            {
                error = "cannotCancel";
                return state;
            }

            contract.Status = EscrowContractStatus.Cancelled;
            contract.CancelledUtc = now;
            state.OpenContracts.Remove(contract);
            state.HistoryContracts.Add(contract);

            var returnedItems = contract.OfferedItems.Count > 0
                ? contract.OfferedItems.Select(static i => i with { }).ToList()
                : contract.ItemSerial.HasValue || !string.IsNullOrEmpty(contract.ItemName)
                    ? [new EscrowOfferedItem { Serial = contract.ItemSerial, Name = contract.ItemName ?? string.Empty, Level = contract.ItemLevel ?? 0 }]
                    : [];

            delivery = new EscrowOwedDelivery
            {
                ContractId = contract.Id,
                AccountLogin = contract.SellerLogin,
                Items = returnedItems,
                Zen = contract.OfferedZen,
                Jewels = new Dictionary<string, long>(contract.OfferedJewels, StringComparer.OrdinalIgnoreCase),
                QueuedUtc = now,
                PromptEn = OfflineCancelPromptEn,
                PromptVi = OfflineCancelPromptVi,
            };
            state.OwedDeliveries.Add(delivery);

            var rep = GetOrCreateReputation(state, contract.SellerLogin);
            rep.CancelledCount++;
            return state;
        });

        return error is null ? (true, null, delivery) : (false, error, null);
    }

    /// <summary>Records the post-completion holding cooldown for all item serials on <paramref name="contract"/>.</summary>
    /// <param name="contract">The completed contract.</param>
    /// <param name="utcNow">The completion UTC timestamp.</param>
    /// <returns>The cooldown expiry UTC timestamp, or <c>null</c> if cooldown hours is 0.</returns>
    public DateTime? RecordCompletionCooldown(EscrowContract contract, DateTime utcNow)
    {
        ArgumentNullException.ThrowIfNull(contract);
        var cfg = this.Configuration ?? new EscrowConfiguration();
        var hours = cfg.EffectivePostEscrowTradeCooldownHours;
        if (hours <= 0)
        {
            return null;
        }

        var until = utcNow.ToUniversalTime().AddHours(hours);
        contract.TradeCooldownUntilUtc = until;
        this.StateStore.Update<EscrowState>(cfg.FileName, SectionKey, existing =>
        {
            var state = existing ?? new EscrowState();
            foreach (var serial in CollectItemSerials(contract))
            {
                state.ItemCooldownsUtc[serial.ToString("D")] = until;
            }

            return state;
        });
        return until;
    }

    /// <summary>Checks whether an item serial is currently inside its post-escrow trade/escrow holding cooldown.</summary>
    /// <param name="serial">The item origin serial.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns><c>true</c> if still on cooldown; otherwise <c>false</c>.</returns>
    public bool IsItemOnCooldown(Guid serial, DateTime utcNow)
    {
        if (serial == Guid.Empty)
        {
            return false;
        }

        var cfg = this.Configuration ?? new EscrowConfiguration();
        var state = this.StateStore.Read<EscrowState>(cfg.FileName, SectionKey);
        return state?.ItemCooldownsUtc.TryGetValue(serial.ToString("D"), out var until) == true
            && until.ToUniversalTime() > utcNow.ToUniversalTime();
    }

    /// <summary>Claims pending owed Zen deliveries for <paramref name="player"/> inside their persistence lock (leaving non-Zen items queued if unsupported here).</summary>
    /// <param name="player">The claiming player.</param>
    /// <returns>The number of deliveries fully marked claimed.</returns>
    public ValueTask<int> ClaimOwedDeliveriesAsync(Player player)
    {
        ArgumentNullException.ThrowIfNull(player);
        return player.RunPersistenceExclusiveAsync(() =>
        {
            var login = player.Account?.LoginName ?? string.Empty;
            if (string.IsNullOrWhiteSpace(login))
            {
                return ValueTask.FromResult(0);
            }

            var cfg = this.Configuration ?? new EscrowConfiguration();
            var claimedCount = 0;
            this.StateStore.Update<EscrowState>(cfg.FileName, SectionKey, existing =>
            {
                var state = existing ?? new EscrowState();
                foreach (var delivery in state.OwedDeliveries)
                {
                    if (delivery.Claimed || !string.Equals(delivery.AccountLogin, login, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    // Only mark fully claimed when there are no pending physical items/jewels requiring manual restoration.
                    if (delivery.Items.Count > 0 || delivery.Jewels.Count > 0)
                    {
                        continue;
                    }

                    if (delivery.Zen > 0)
                    {
                        if (delivery.Zen > int.MaxValue || !player.TryAddMoney((int)delivery.Zen))
                        {
                            continue;
                        }
                    }

                    delivery.Claimed = true;
                    claimedCount++;
                }

                return state;
            });

            return ValueTask.FromResult(claimedCount);
        });
    }

    /// <summary>Records a contract as paid, preserving any prior <see cref="EscrowContract.PaidUtc"/> timestamp.</summary>
    /// <param name="contractId">The contract identifier.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>The updated contract, or <c>null</c> if not found.</returns>
    public EscrowContract? MarkPaid(string contractId, DateTime utcNow)
        => this.MutateContract(contractId, c =>
        {
            if (c.Status != EscrowContractStatus.Pending)
            {
                return;
            }

            c.PaidUtc ??= utcNow.ToUniversalTime();
            c.Status = EscrowContractStatus.Paid;
        });

    /// <summary>Records a contract as held, preserving any prior <see cref="EscrowContract.HeldUtc"/> timestamp.</summary>
    /// <param name="contractId">The contract identifier.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>The updated contract, or <c>null</c> if not found.</returns>
    public EscrowContract? MarkHeld(string contractId, DateTime utcNow)
        => this.MutateContract(contractId, c =>
        {
            if (c.Status is not (EscrowContractStatus.Pending or EscrowContractStatus.Paid))
            {
                return;
            }

            c.HeldUtc ??= utcNow.ToUniversalTime();
            c.Status = EscrowContractStatus.Held;
        });

    /// <summary>Releases a contract idempotently, keeping the original <see cref="EscrowContract.ReleasedUtc"/> on repeated calls.</summary>
    /// <param name="contractId">The contract identifier.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>The contract and whether this call performed the release transition.</returns>
    public (EscrowContract? Contract, bool NewlyReleased) ReleaseIdempotent(string contractId, DateTime utcNow)
    {
        var newlyReleased = false;
        var contract = this.MutateContract(contractId, c =>
        {
            if (c.Status == EscrowContractStatus.Released)
            {
                return;
            }

            c.Status = EscrowContractStatus.Released;
            c.ReleasedUtc ??= utcNow.ToUniversalTime();
            newlyReleased = true;
        });
        return (contract, newlyReleased);
    }

    /// <summary>Opens a dispute on <paramref name="contractId"/> if allowed within the <c>24 h</c> post-lapse window.</summary>
    /// <param name="contractId">The contract identifier.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns><c>true</c> if the dispute was opened.</returns>
    public bool TryOpenDispute(string contractId, DateTime utcNow)
    {
        var opened = false;
        this.MutateContract(contractId, c =>
        {
            if (!CanOpenDispute(c, utcNow))
            {
                return;
            }

            c.Status = EscrowContractStatus.Disputed;
            c.DisputedUtc ??= utcNow.ToUniversalTime();
            opened = true;
        });
        return opened;
    }

    /// <summary>Records unmatched funds for refund tracking idempotently by <paramref name="reference"/>.</summary>
    /// <param name="reference">The unique transfer reference.</param>
    /// <param name="accountLogin">The account login associated with the funds.</param>
    /// <param name="amount">The unmatched amount.</param>
    /// <param name="currency">The currency label.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <returns>The recorded or existing unmatched-fund entry.</returns>
    public UnmatchedFundEntry RecordUnmatchedFund(string reference, string accountLogin, long amount, string currency, DateTime utcNow)
    {
        var cfg = this.Configuration ?? new EscrowConfiguration();
        UnmatchedFundEntry? result = null;
        this.StateStore.Update<EscrowState>(cfg.FileName, SectionKey, existing =>
        {
            var state = existing ?? new EscrowState();
            if (state.UnmatchedFunds.FirstOrDefault(u => string.Equals(u.Reference, reference, StringComparison.Ordinal)) is { } found)
            {
                result = found;
                return state;
            }

            result = new UnmatchedFundEntry
            {
                Reference = reference,
                AccountLogin = accountLogin,
                Amount = amount,
                Currency = currency,
                RecordedUtc = utcNow.ToUniversalTime(),
            };
            state.UnmatchedFunds.Add(result);
            return state;
        });
        return result!;
    }

    /// <summary>Persists dispute resolution before invoking an optional ban-save callback so ban failures never roll back the resolution.</summary>
    /// <param name="contractId">The contract identifier.</param>
    /// <param name="resolutionNote">The resolution summary.</param>
    /// <param name="utcNow">The current UTC timestamp.</param>
    /// <param name="persistBanAsync">Optional ban-persistence callback whose failure is logged without reverting the resolution.</param>
    /// <param name="logger">Optional logger for ban-save failures.</param>
    /// <returns><c>true</c> if the contract dispute resolution was persisted.</returns>
    public async ValueTask<bool> ResolveDisputeAsync(
        string contractId,
        string resolutionNote,
        DateTime utcNow,
        Func<Task>? persistBanAsync = null,
        ILogger? logger = null)
    {
        var resolved = false;
        this.MutateContract(contractId, c =>
        {
            if (c.Status is EscrowContractStatus.Released or EscrowContractStatus.Resolved or EscrowContractStatus.Cancelled)
            {
                return;
            }

            c.Status = EscrowContractStatus.Resolved;
            c.ResolvedUtc ??= utcNow.ToUniversalTime();
            c.ResolutionNote = resolutionNote;
            resolved = true;
        });

        if (!resolved || persistBanAsync is null)
        {
            return resolved;
        }

        try
        {
            await persistBanAsync().ConfigureAwait(false);
        }
#pragma warning disable CA1031 // Dispute resolution must remain persisted even if saving an associated ban fails.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            logger?.LogWarning(ex, "Associated ban persistence failed after resolving escrow dispute {ContractId}.", contractId);
        }

        return true;
    }

    /// <summary>Builds the sanitized public browse snapshot (max 100 open non-targeted contracts, newest first, zero logins/private transfer details/serials).</summary>
    /// <param name="realmFilter">Optional realm filter.</param>
    /// <returns>The public browse snapshot.</returns>
    public EscrowPublicBrowseView BuildPublicBrowseView(string? realmFilter = null)
    {
        var cfg = this.Configuration ?? new EscrowConfiguration();
        var state = this.StateStore.Read<EscrowState>(cfg.FileName, SectionKey) ?? new EscrowState();
        var realmNormalized = string.IsNullOrWhiteSpace(realmFilter) ? null : NormalizeRealm(realmFilter);

        var openPublic = state.OpenContracts
            .Where(c => c.Status == EscrowContractStatus.Pending && string.IsNullOrWhiteSpace(c.TargetBuyer))
            .Where(c => realmNormalized is null || string.Equals(c.Realm, realmNormalized, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(static c => c.CreatedUtc)
            .Take(EscrowPublicBrowseView.MaxContracts)
            .Select(c => new EscrowPublicContractView
            {
                Id = c.Id,
                Realm = c.Realm,
                SellerCharacter = c.SellerCharacter,
                OfferedItems = c.OfferedItems.Select(static i => i with { Serial = null }).ToArray(),
                OfferedZen = c.OfferedZen,
                OfferedJewels = new Dictionary<string, long>(c.OfferedJewels, StringComparer.OrdinalIgnoreCase),
                Currency = c.Currency,
                Price = c.Price,
                FeePayer = c.FeePayer,
                FeeAmount = c.FeeAmount,
                TotalBuyerDebit = c.TotalBuyerDebit,
                NetSellerProceeds = c.NetSellerProceeds,
                CreatedUtc = c.CreatedUtc,
                DeadlineUtc = c.DeadlineUtc,
                CreatedDisplay = FormatHostTime(c.CreatedUtc, cfg.TimeZoneId),
                DeadlineDisplay = FormatHostTime(c.DeadlineUtc, cfg.TimeZoneId),
                BankName = cfg.IsHostVndActive ? c.BankName : null,
                SellerBondAmount = c.SellerBondAmount,
            })
            .ToArray();

        var aggregateFees = state.OpenContracts
            .Concat(state.HistoryContracts)
            .Where(static c => c.Status == EscrowContractStatus.Released)
            .Sum(static c => c.FeeAmount);

        return new EscrowPublicBrowseView
        {
            Enabled = cfg.Enabled,
            FeePercent = cfg.EffectiveFeePercent,
            MinFee = cfg.MinFee,
            MaxFee = cfg.MaxFee,
            FeePayer = cfg.FeePayer.ToString(),
            AllowedCurrencies = [.. cfg.AllowedCurrencies],
            CooldownHours = cfg.EffectivePostEscrowTradeCooldownHours,
            DirectVndActive = cfg.IsDirectVndActive,
            HostVndActive = cfg.IsHostVndActive,
            TradeCreditActive = cfg.IsTradeCreditActive,
            AggregateFees = aggregateFees,
            Contracts = openPublic,
        };
    }

    /// <summary>Builds the authenticated account-scoped view (max 60 contracts, viewer-only login, counterparty character name only, 100 ledger, 50 payouts).</summary>
    /// <param name="viewerLogin">The authenticated viewer account login.</param>
    /// <returns>The account-scoped view.</returns>
    public EscrowAccountView BuildAccountView(string viewerLogin)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(viewerLogin);
        var login = viewerLogin.Trim();
        var cfg = this.Configuration ?? new EscrowConfiguration();
        var state = this.StateStore.Read<EscrowState>(cfg.FileName, SectionKey) ?? new EscrowState();

        var contracts = state.OpenContracts
            .Concat(state.HistoryContracts)
            .Where(c => string.Equals(c.SellerLogin, login, StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.BuyerLogin, login, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(static c => c.CreatedUtc)
            .Take(EscrowAccountView.MaxContracts)
            .Select(c =>
            {
                var isSeller = string.Equals(c.SellerLogin, login, StringComparison.OrdinalIgnoreCase);
                return new EscrowAccountContractView
                {
                    Id = c.Id,
                    Realm = c.Realm,
                    Status = c.Status,
                    Role = isSeller ? "seller" : "buyer",
                    SellerLogin = isSeller ? c.SellerLogin : null,
                    SellerCharacter = c.SellerCharacter,
                    BuyerLogin = isSeller ? null : c.BuyerLogin,
                    BuyerCharacter = c.BuyerCharacter,
                    OfferedItems = c.OfferedItems.Select(static i => i with { Serial = null }).ToArray(),
                    OfferedZen = c.OfferedZen,
                    OfferedJewels = new Dictionary<string, long>(c.OfferedJewels, StringComparer.OrdinalIgnoreCase),
                    Currency = c.Currency,
                    Price = c.Price,
                    FeePayer = c.FeePayer,
                    FeeAmount = c.FeeAmount,
                    TotalBuyerDebit = c.TotalBuyerDebit,
                    NetSellerProceeds = c.NetSellerProceeds,
                    CreatedUtc = c.CreatedUtc,
                    DeadlineUtc = c.DeadlineUtc,
                    CreatedDisplay = FormatHostTime(c.CreatedUtc, cfg.TimeZoneId),
                    DeadlineDisplay = FormatHostTime(c.DeadlineUtc, cfg.TimeZoneId),
                };
            })
            .ToArray();

        var owed = state.OwedDeliveries
            .Where(d => !d.Claimed && string.Equals(d.AccountLogin, login, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(static d => d.QueuedUtc)
            .ToArray();

        var reputation = state.Reputation.FirstOrDefault(r => string.Equals(r.AccountLogin, login, StringComparison.OrdinalIgnoreCase))
            ?? new EscrowReputationEntry { AccountLogin = login };

        var ledger = state.TradeCreditLedger
            .Where(e => string.Equals(e.AccountLogin, login, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(static e => e.CreatedUtc)
            .Take(EscrowAccountView.MaxLedgerEntries)
            .ToArray();

        var payouts = state.PayoutRequests
            .Where(p => string.Equals(p.AccountLogin, login, StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(static p => p.CreatedUtc)
            .Take(EscrowAccountView.MaxPayoutRequests)
            .ToArray();

        return new EscrowAccountView
        {
            ViewerLogin = login,
            Contracts = contracts,
            OwedDeliveries = owed,
            Reputation = reputation,
            TradeCreditLedger = ledger,
            PayoutRequests = payouts,
        };
    }

    /// <summary>Sends <c>HnmoEscrowState</c> camelCase JSON via <see cref="IHnmoEscrowViewPlugIn"/>.</summary>
    public async ValueTask SendStateAsync(Player player, string? prefillTarget = null, bool openWindow = true, string noticeEn = "", string noticeVi = "", bool isError = false)
    {
        var cfg = this.Configuration ?? new EscrowConfiguration();
        var login = player.Account?.LoginName ?? string.Empty;
        var state = this.StateStore.Read<EscrowState>(cfg.FileName, SectionKey) ?? new EscrowState();

        var payload = new
        {
            enabled = cfg.Enabled,
            accountLogin = login,
            characterName = player.SelectedCharacter?.Name ?? string.Empty,
            prefillTarget = prefillTarget ?? string.Empty,
            requiresPin = cfg.RequireSecondPassword,
            feePercent = cfg.EffectiveFeePercent,
            minFee = cfg.MinFee,
            maxFee = cfg.MaxFee,
            feePayer = cfg.FeePayer.ToString(),
            allowedCurrencies = cfg.AllowedCurrencies,
            highValueCoins = cfg.HighValueThresholdCoins,
            highValueZen = cfg.HighValueThresholdZen,
            highValueJewels = cfg.HighValueThresholdJewels,
            cooldownHours = cfg.EffectivePostEscrowTradeCooldownHours,
            directVndEnabled = cfg.IsDirectVndActive,
            hostVndEnabled = cfg.IsHostVndActive,
            tradeCreditEnabled = cfg.IsTradeCreditActive,
            tradeCreditAccount = 0L,
            reputation = 0,
            bagItems = Array.Empty<object>(),
            jewelBalances = Array.Empty<object>(),
            openContracts = state.OpenContracts.Where(c => string.Equals(c.SellerLogin, login, StringComparison.OrdinalIgnoreCase) || string.Equals(c.BuyerLogin, login, StringComparison.OrdinalIgnoreCase)),
            lapsedReservations = Array.Empty<object>(),
            historyContracts = state.HistoryContracts.Take(20),
            owedDeliveries = state.OwedDeliveries.Where(d => !d.Claimed && string.Equals(d.AccountLogin, login, StringComparison.OrdinalIgnoreCase)),
            tradeCreditLedger = Array.Empty<object>(),
            tradeCreditCashOuts = Array.Empty<object>(),
            openWindow,
            noticeEn,
            noticeVi,
            isError,
        };

        var json = JsonSerializer.Serialize(payload, JsonOptions);
        await player.ShowAsync<IHnmoEscrowViewPlugIn>(v => v.ShowEscrowAsync(json, true)).ConfigureAwait(false);
    }

    private static (long Fee, long TotalBuyerDebit, long NetSellerProceeds, EscrowFeePayer Payer) ComputeSplitBreakdown(long amount, long fee)
    {
        var sellerShare = fee / 2;
        var buyerShare = fee - sellerShare;
        return (fee, amount + buyerShare, Math.Max(0L, amount - sellerShare), EscrowFeePayer.Split);
    }

    private static bool FixedTimeEquals(string? expected, string? supplied)
    {
        if (string.IsNullOrEmpty(expected) || string.IsNullOrEmpty(supplied))
        {
            return false;
        }

        var expectedBytes = Encoding.UTF8.GetBytes(expected);
        var suppliedBytes = Encoding.UTF8.GetBytes(supplied);
        return CryptographicOperations.FixedTimeEquals(expectedBytes, suppliedBytes);
    }

    private static bool ContainsBannedItem(IReadOnlyList<EscrowOfferedItem> items, List<string> bannedList)
    {
        if (items.Count == 0 || bannedList.Count == 0)
        {
            return false;
        }

        foreach (var item in items)
        {
            var key = $"{item.Group}:{item.Number}";
            if (bannedList.Any(b => string.Equals(b?.Trim(), key, StringComparison.OrdinalIgnoreCase)))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsHighValue(string currency, long price, long offeredZen, long totalJewels, EscrowConfiguration cfg)
    {
        if (cfg.HighValueThresholdZen > 0 && offeredZen >= cfg.HighValueThresholdZen)
        {
            return true;
        }

        if (cfg.HighValueThresholdJewels > 0 && totalJewels >= cfg.HighValueThresholdJewels)
        {
            return true;
        }

        if (string.Equals(currency, "Zen", StringComparison.OrdinalIgnoreCase))
        {
            return cfg.HighValueThresholdZen > 0 && price >= cfg.HighValueThresholdZen;
        }

        if (CoinCurrencies.Any(c => string.Equals(c, currency, StringComparison.OrdinalIgnoreCase)))
        {
            return cfg.HighValueThresholdCoins > 0 && price >= cfg.HighValueThresholdCoins;
        }

        if (currency.StartsWith("Jewel", StringComparison.OrdinalIgnoreCase))
        {
            return cfg.HighValueThresholdJewels > 0 && price >= cfg.HighValueThresholdJewels;
        }

        return false;
    }

    private static string NormalizeRealm(string? realm)
    {
        return realm?.Trim().ToLowerInvariant() switch
        {
            "s9" or "seasonnine" => "s9",
            "arena" => "arena",
            "classic" => "classic",
            _ => "s6",
        };
    }

    private static string BuildGoodsSummary(EscrowContract contract)
    {
        var parts = new List<string>();
        if (contract.OfferedItems.Count > 0)
        {
            parts.Add($"{contract.OfferedItems.Count} item(s)");
        }

        if (contract.OfferedZen > 0)
        {
            parts.Add($"{contract.OfferedZen:N0} Zen");
        }

        if (contract.OfferedJewels.Count > 0)
        {
            parts.Add($"{contract.OfferedJewels.Values.Sum()} jewel(s)");
        }

        return string.Join(", ", parts);
    }

    private static IEnumerable<Guid> CollectItemSerials(EscrowContract contract)
    {
        if (contract.ItemSerial is { } serial && serial != Guid.Empty)
        {
            yield return serial;
        }

        foreach (var item in contract.OfferedItems)
        {
            if (item.Serial is { } itemSerial && itemSerial != Guid.Empty && itemSerial != contract.ItemSerial)
            {
                yield return itemSerial;
            }
        }
    }

    private static EscrowReputationEntry GetOrCreateReputation(EscrowState state, string accountLogin)
    {
        var existing = state.Reputation.FirstOrDefault(r => string.Equals(r.AccountLogin, accountLogin, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            return existing;
        }

        existing = new EscrowReputationEntry { AccountLogin = accountLogin };
        state.Reputation.Add(existing);
        return existing;
    }

    private EscrowContract? MutateContract(string contractId, Action<EscrowContract> mutate)
    {
        var cfg = this.Configuration ?? new EscrowConfiguration();
        EscrowContract? result = null;
        this.StateStore.Update<EscrowState>(cfg.FileName, SectionKey, existing =>
        {
            var state = existing ?? new EscrowState();
            if (state.OpenContracts.FirstOrDefault(c => string.Equals(c.Id, contractId, StringComparison.Ordinal)) is { } contract)
            {
                mutate(contract);
                result = contract;
            }

            return state;
        });
        return result;
    }

    public sealed class EscrowState
    {
        public List<EscrowContract> OpenContracts { get; set; } = [];
        public List<EscrowContract> HistoryContracts { get; set; } = [];
        public List<UnmatchedFundEntry> UnmatchedFunds { get; set; } = [];
        public List<EscrowOwedDelivery> OwedDeliveries { get; set; } = [];
        public List<EscrowReputationEntry> Reputation { get; set; } = [];
        public List<EscrowTradeCreditEntry> TradeCreditLedger { get; set; } = [];
        public List<EscrowPayoutRequest> PayoutRequests { get; set; } = [];
        public Dictionary<string, DateTime> ItemCooldownsUtc { get; set; } = new(StringComparer.Ordinal);
    }

    public sealed class UnmatchedFundEntry
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
        public string Reference { get; set; } = string.Empty;
        public string AccountLogin { get; set; } = string.Empty;
        public long Amount { get; set; }
        public string Currency { get; set; } = string.Empty;
        public DateTime RecordedUtc { get; set; }
        public bool Refunded { get; set; }
    }

    public sealed class EscrowContract
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
        public string SellerLogin { get; set; } = string.Empty;
        public string SellerCharacter { get; set; } = string.Empty;
        public string BuyerLogin { get; set; } = string.Empty;
        public string BuyerCharacter { get; set; } = string.Empty;
        public string TargetBuyer { get; set; } = string.Empty;
        public string Realm { get; set; } = "s6";
        public string Currency { get; set; } = "Zen";
        public long Price { get; set; }
        public string FeePayer { get; set; } = nameof(EscrowFeePayer.Seller);
        public long FeeAmount { get; set; }
        public long TotalBuyerDebit { get; set; }
        public long NetSellerProceeds { get; set; }
        public DateTime CreatedUtc { get; set; }
        public DateTime DeadlineUtc { get; set; }
        public EscrowContractStatus Status { get; set; } = EscrowContractStatus.Pending;
        public DateTime? PaidUtc { get; set; }
        public DateTime? HeldUtc { get; set; }
        public DateTime? ReleasedUtc { get; set; }
        public DateTime? CancelledUtc { get; set; }
        public DateTime? TradeCooldownUntilUtc { get; set; }
        public DateTime? ReservationLapsedUtc { get; set; }
        public DateTime? DisputedUtc { get; set; }
        public DateTime? ResolvedUtc { get; set; }
        public string? ResolutionNote { get; set; }
        public Guid? ItemSerial { get; set; }
        public string? ItemName { get; set; }
        public byte? ItemLevel { get; set; }
        public List<EscrowOfferedItem> OfferedItems { get; set; } = [];
        public long OfferedZen { get; set; }
        public Dictionary<string, long> OfferedJewels { get; set; } = new(StringComparer.OrdinalIgnoreCase);
        public string? BankName { get; set; }
        public long SellerBondAmount { get; set; }
    }
}
