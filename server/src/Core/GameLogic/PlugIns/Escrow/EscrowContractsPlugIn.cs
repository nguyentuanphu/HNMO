// <copyright file="EscrowContractsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;
using Microsoft.Extensions.Logging;

/// <summary>Peer-to-peer escrow contract system (<c>/contract</c>).</summary>
[Guid("5A9D3F10-6C4E-4B18-9A72-1E3D5F7A9B02")]
[PlugIn]
[Display(Name = nameof(PlugInResources.EscrowContractsPlugIn_Name), Description = nameof(PlugInResources.EscrowContractsPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class EscrowContractsPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<EscrowConfiguration>, ISupportDefaultCustomConfiguration
{
    public const string SectionKey = "escrow";

    /// <summary>Window during which direct player-to-player escrow disputes stay open after reservation lapse.</summary>
    public static readonly TimeSpan DisputeWindowAfterLapse = TimeSpan.FromHours(24);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <summary>Lifecycle status of an escrow contract.</summary>
    public enum EscrowContractStatus
    {
        Pending = 0,
        Paid = 1,
        Held = 2,
        Released = 3,
        Disputed = 4,
        Resolved = 5,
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
        if (contract.Status is EscrowContractStatus.Released or EscrowContractStatus.Resolved)
        {
            return false;
        }

        return contract.ReservationLapsedUtc is not { } lapsed
            || utcNow.ToUniversalTime() < lapsed.ToUniversalTime() + DisputeWindowAfterLapse;
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new EscrowConfiguration();

    /// <summary>Computes the escrow fee for <paramref name="amount"/>.</summary>
    public long ComputeFee(long amount)
    {
        var cfg = this.Configuration ?? new EscrowConfiguration();
        var raw = (long)Math.Round(amount * (cfg.FeePercent / 100.0), MidpointRounding.AwayFromZero);
        var fee = Math.Max(cfg.MinFee, raw);
        return cfg.MaxFee > 0 ? Math.Min(cfg.MaxFee, fee) : fee;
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
        var contract = new EscrowContract
        {
            SellerLogin = sellerLogin,
            BuyerLogin = buyerLogin,
            Currency = currency,
            Price = price,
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
            if (c.Status is EscrowContractStatus.Released or EscrowContractStatus.Resolved)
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
            feePercent = cfg.FeePercent,
            minFee = cfg.MinFee,
            maxFee = cfg.MaxFee,
            feePayer = cfg.FeePayer.ToString(),
            allowedCurrencies = cfg.AllowedCurrencies,
            highValueCoins = cfg.HighValueThresholdCoins,
            highValueZen = cfg.HighValueThresholdZen,
            highValueJewels = cfg.HighValueThresholdJewels,
            cooldownHours = cfg.PostEscrowTradeCooldownHours,
            directVndEnabled = cfg.DirectVndEnabled,
            hostVndEnabled = cfg.HostVndEnabled,
            tradeCreditEnabled = cfg.TradeCreditEnabled,
            tradeCreditAccount = 0L,
            reputation = 0,
            bagItems = Array.Empty<object>(),
            jewelBalances = Array.Empty<object>(),
            openContracts = state.OpenContracts.Where(c => string.Equals(c.SellerLogin, login, StringComparison.OrdinalIgnoreCase) || string.Equals(c.BuyerLogin, login, StringComparison.OrdinalIgnoreCase)),
            lapsedReservations = Array.Empty<object>(),
            historyContracts = state.HistoryContracts.Take(20),
            owedDeliveries = Array.Empty<object>(),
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
        public string BuyerLogin { get; set; } = string.Empty;
        public string Currency { get; set; } = "Zen";
        public long Price { get; set; }
        public DateTime CreatedUtc { get; set; }
        public DateTime DeadlineUtc { get; set; }
        public EscrowContractStatus Status { get; set; } = EscrowContractStatus.Pending;
        public DateTime? PaidUtc { get; set; }
        public DateTime? HeldUtc { get; set; }
        public DateTime? ReleasedUtc { get; set; }
        public DateTime? ReservationLapsedUtc { get; set; }
        public DateTime? DisputedUtc { get; set; }
        public DateTime? ResolvedUtc { get; set; }
        public string? ResolutionNote { get; set; }
        public Guid? ItemSerial { get; set; }
        public string? ItemName { get; set; }
        public byte? ItemLevel { get; set; }
    }
}
