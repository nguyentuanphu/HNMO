// <copyright file="EscrowContractsPlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

using System.ComponentModel.DataAnnotations;
using System.Runtime.InteropServices;
using System.Text.Json;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views;

/// <summary>Peer-to-peer escrow contract system (<c>/contract</c>).</summary>
[Guid("5A9D3F10-6C4E-4B18-9A72-1E3D5F7A9B02")]
[PlugIn]
[Display(Name = nameof(PlugInResources.EscrowContractsPlugIn_Name), Description = nameof(PlugInResources.EscrowContractsPlugIn_Description), ResourceType = typeof(PlugInResources))]
public class EscrowContractsPlugIn : IFeaturePlugIn, ISupportCustomConfiguration<EscrowConfiguration>, ISupportDefaultCustomConfiguration
{
    public const string SectionKey = "escrow";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    /// <inheritdoc />
    public EscrowConfiguration? Configuration { get; set; }

    /// <summary>Gets or sets the backing state store.</summary>
    public IHnmoStateStore StateStore { get; set; } = HnmoStateStore.Shared;

    /// <summary>Finds the active <see cref="EscrowContractsPlugIn"/> on <paramref name="context"/>.</summary>
    public static EscrowContractsPlugIn? Find(IGameContext context)
        => new FeaturePlugInContainer(context.PlugInManager).GetPlugIn<EscrowContractsPlugIn>();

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

    public sealed class EscrowState
    {
        public List<EscrowContract> OpenContracts { get; set; } = [];
        public List<EscrowContract> HistoryContracts { get; set; } = [];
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
    }
}
