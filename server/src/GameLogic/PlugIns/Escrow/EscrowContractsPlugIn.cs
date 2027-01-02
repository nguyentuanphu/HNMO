// <copyright file="EscrowContractsPlugIn.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic.PlugIns.Escrow;

using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlayerActions.Items;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.Economy;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.PlugIns.Missions;
using HNMO.GameLogic.PlugIns.PeriodicTasks;
using HNMO.GameLogic.Views;
using HNMO.GameLogic.Views.Inventory;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;

/// <summary>
/// In-game escrow contract plug-in (ROADMAP 16.1 + 16.3, disabled by default):
/// atomically holds seller items/Zen/Jewel Bank jewels, swaps payment and goods inside one lock,
/// verifies second password &amp; account age &amp; post-escrow trade cooldowns, shows item origins
/// from <see cref="ActivityLogPlugIn"/>, and reports fee income to <see cref="EconomyDashboardPlugIn"/>.
/// </summary>
[PlugIn]
[Display(Name = nameof(PlugInResources.EscrowContractsPlugIn_Name), Description = nameof(PlugInResources.EscrowContractsPlugIn_Description), ResourceType = typeof(PlugInResources))]
[Guid("5A9D3F10-6C4E-4B18-9A72-1E3D5F7A9B02")]
public sealed class EscrowContractsPlugIn :
    IPeriodicTaskPlugIn,
    IPlayerStateChangedPlugIn,
    IEconomyExternalAssetProvider,
    ISupportCustomConfiguration<EscrowConfiguration>,
    ISupportDefaultCustomConfiguration,
    IDisabledByDefault
{
    private const string GrantedBy = "HNMO Escrow";
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private (EscrowConfiguration Config, EscrowEngine Engine)? _engine;
    private DateTime _lastExpireUtc = DateTime.MinValue;

    /// <inheritdoc />
    public EscrowConfiguration? Configuration { get; set; }

    /// <summary>
    /// Gets a value indicating whether escrow takes no new contracts, but carries the running ones to their end. See
    /// <see cref="IHubFeatureGate.IsFeatureClosing"/>.
    /// </summary>
    public static bool IsClosing => HubFeatureGate.Default.IsFeatureClosing("payments-vip:escrow");

    /// <summary>Gets a value indicating whether Escrow is closing for this realm (Hub closing OR Classic 0.97d without ClassicOptIn).</summary>
    public bool IsClosingForCurrentRealm => IsClosing || (ClassicRules.Active && !ClassicOptInMigration.IsUncertain(typeof(EscrowContractsPlugIn).GUID) && !(this.Configuration ?? new EscrowConfiguration()).ClassicOptIn);

    /// <summary>Gets the active <see cref="EscrowContractsPlugIn"/> for <paramref name="gameContext"/>, or <c>null</c>.</summary>
    /// <param name="gameContext">Game context.</param>
    /// <returns>Active plug-in instance or <c>null</c>.</returns>
    public static EscrowContractsPlugIn? Get(IGameContext? gameContext) =>
        gameContext?.PlugInManager.GetActivePlugInsOf<IPlayerStateChangedPlugIn>().OfType<EscrowContractsPlugIn>().FirstOrDefault();

    /// <summary>
    /// Whether an account still has something in escrow: a contract which isn't over, goods to collect, trade credit or a
    /// payment for a sale which ran out.
    /// </summary>
    /// <param name="login">The login name.</param>
    /// <returns><c>true</c>, if it has.</returns>
    public bool HasSomethingFor(string login) => HasSomethingFor(this.GetEngine().Store, login, DateTime.UtcNow);

    /// <summary>The same as <see cref="HasSomethingFor(string)"/>, for a store which is read without the plug-in.</summary>
    /// <param name="store">The escrow store.</param>
    /// <param name="login">The login name.</param>
    /// <param name="utcNow">The time.</param>
    /// <returns><c>true</c>, if it has.</returns>
    public static bool HasSomethingFor(EscrowStore store, string login, DateTime utcNow) => store.Read(data =>
        (data.TradeCreditAccounts.TryGetValue(login, out var credit) && (credit.SpendableUnits > 0 || credit.LockedCashOutUnits > 0))
        || data.OwedDeliveries.Any(o => string.Equals(o.RecipientLogin, login, StringComparison.OrdinalIgnoreCase))
        || data.Contracts.Any(c => EscrowDirectVndEngine.FindLapsedReservation(c, login, utcNow) is not null
            || (c.Status is EscrowContractStatus.Open or EscrowContractStatus.Frozen or EscrowContractStatus.ReservedForPayment or EscrowContractStatus.BuyerMarkedPaid or EscrowContractStatus.Disputed
                && (string.Equals(c.SellerLogin, login, StringComparison.OrdinalIgnoreCase) || string.Equals(c.AcceptedByLogin, login, StringComparison.OrdinalIgnoreCase)))));

    /// <summary>Checks whether <paramref name="item"/> is blocked from re-trading or re-escrowing due to post-escrow cooldown.</summary>
    /// <param name="player">Holding player.</param>
    /// <param name="item">Candidate item.</param>
    /// <returns><see langword="true"/> when refused with an EN/VI notice.</returns>
    public static async ValueTask<bool> RefuseCooldownItemAsync(Player player, Item item)
    {
        if (player.Account?.LoginName is not { Length: > 0 } login || item.Definition is null)
        {
            return false;
        }

        if (Get(player.GameContext) is not { } plugin || plugin.Configuration is not { Enabled: true })
        {
            return false;
        }

        var engine = plugin.GetEngine();
        if (engine.GetItemTradeLockUntil(login, item.Definition.Group, item.Definition.Number, item.Level, DateTime.UtcNow, item.Serial) is not { } untilUtc)
        {
            return false;
        }

        var isVi = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase);
        var sydneyStr = EscrowEngine.ToSydneyText(untilUtc);
        var msg = isVi
            ? $"Vật phẩm mới nhận qua hợp đồng ký gửi đang bị khóa giao dịch tới {sydneyStr}."
            : $"This escrow-received item has a trade hold until {sydneyStr}.";
        await player.ShowBlueMessageAsync(msg).ConfigureAwait(false);
        return true;
    }

    /// <summary>Queues an <see cref="ItemMoveKinds.Escrow"/> trace event for a held, released, or seized escrow item.</summary>
    /// <param name="item">The live item entity when available.</param>
    /// <param name="snapshot">The persisted escrow snapshot fallback.</param>
    /// <param name="actorAccount">Acting account login.</param>
    /// <param name="actorCharacter">Acting character name.</param>
    /// <param name="targetAccount">Target account login, if any.</param>
    /// <param name="targetCharacter">Target character name, if any.</param>
    /// <param name="details">Audit details.</param>
    public static void TraceEscrowItemMove(
        Item? item,
        EscrowItemSnapshot? snapshot,
        string? actorAccount,
        string? actorCharacter,
        string? targetAccount,
        string? targetCharacter,
        string details)
    {
        if (item is not null)
        {
            ItemTraceHelper.RecordMove(item, ItemMoveKinds.Escrow, actorAccount, actorCharacter, targetAccount, targetCharacter, details);
            if (!ItemTraceHelper.IsValuable(item) && item.IsBoundToOwner() && item.Serial is { } boundSerial && boundSerial != Guid.Empty)
            {
                ItemTraceRegistry.RecordMove(
                    new ItemTraceEvent(Guid.NewGuid(), boundSerial, ItemMoveKinds.Escrow, actorAccount, actorCharacter, targetAccount, targetCharacter, details, DateTimeOffset.UtcNow),
                    isValuable: true);
            }

            return;
        }

        if (snapshot is not null)
        {
            TraceEscrowSnapshotMove(snapshot, actorAccount, actorCharacter, targetAccount, targetCharacter, details);
        }
    }

    /// <summary>Queues an <see cref="ItemMoveKinds.Escrow"/> trace event from a persisted <see cref="EscrowItemSnapshot"/>.</summary>
    /// <param name="snapshot">The escrow item snapshot.</param>
    /// <param name="actorAccount">Acting account login.</param>
    /// <param name="actorCharacter">Acting character name.</param>
    /// <param name="targetAccount">Target account login, if any.</param>
    /// <param name="targetCharacter">Target character name, if any.</param>
    /// <param name="details">Audit details.</param>
    public static void TraceEscrowSnapshotMove(
        EscrowItemSnapshot snapshot,
        string? actorAccount,
        string? actorCharacter,
        string? targetAccount,
        string? targetCharacter,
        string details)
    {
        try
        {
            if (snapshot.Serial is not { } serial || serial == Guid.Empty)
            {
                return;
            }

            var isTraced = GiftItemRegistry.IsBound(serial)
                || ItemTraceRegistry.IsAdminMade(serial)
                || ItemTraceRegistry.IsValuable(snapshot.Group, snapshot.Number, snapshot.Level, snapshot.ExcellentOptions > 0, false, 0, false);
            if (!isTraced)
            {
                return;
            }

            ItemTraceRegistry.RecordMove(
                new ItemTraceEvent(Guid.NewGuid(), serial, ItemMoveKinds.Escrow, actorAccount, actorCharacter, targetAccount, targetCharacter, details, DateTimeOffset.UtcNow),
                isValuable: true);
        }
        catch
        {
            // Tracing never blocks escrow execution.
        }
    }

    /// <summary>Builds a rich item snapshot plus Activity Log origin lookup.</summary>
    /// <param name="item">Inventory item.</param>
    /// <param name="ownerLogin">Current owner account login.</param>
    /// <param name="activityLogFileName">Activity log state path.</param>
    /// <returns>Populated <see cref="EscrowItemSnapshot"/>.</returns>
    public static EscrowItemSnapshot BuildItemSnapshot(Item item, string ownerLogin, string? activityLogFileName)
    {
        var def = item.Definition!;
        var optionLevel = (byte)(item.ItemOptions.FirstOrDefault(o => o.ItemOption?.OptionType == ItemOptionTypes.Option)?.Level ?? 0);
        var hasLuck = item.ItemOptions.Any(o => o.ItemOption?.OptionType == ItemOptionTypes.Luck);
        var exMask = (byte)item.ItemOptions
            .Where(o => o.ItemOption?.OptionType == ItemOptionTypes.Excellent && o.ItemOption.Number is >= 1 and <= 8)
            .Aggregate(0, (mask, o) => mask | (1 << (o.ItemOption!.Number - 1)));
        var en = def.Name.GetTranslation(CultureInfo.GetCultureInfo("en")) ?? def.Name.ValueInNeutralLanguage;
        var vi = def.Name.GetTranslation(CultureInfo.GetCultureInfo("vi")) ?? en;

        var origin = string.Empty;
        try
        {
            var store = ActivityLogStore.Open(activityLogFileName);
            var serial = item.Serial?.ToString("N");
            var id = HNMO.Persistence.ObjectExtensions.GetId(item).ToString("N");
            var matched = serial is null ? null : store.Query(new ActivityLogQuery
            {
                Account = ownerLogin,
                Item = serial,
                MaxResults = 3,
            }).FirstOrDefault(entry => entry.ItemSerials.Contains(serial, StringComparison.OrdinalIgnoreCase));
            matched ??= store.Query(new ActivityLogQuery { Account = ownerLogin, Item = id, MaxResults = 3 })
                .FirstOrDefault(entry => entry.ItemIds.Contains(id, StringComparison.OrdinalIgnoreCase));
            if (matched is not null)
            {
                origin = $"{matched.Kind} ({EscrowEngine.ToSydneyText(matched.TimestampUtc)}): {matched.Details}";
            }
        }
        catch
        {
            origin = string.Empty;
        }

        return new EscrowItemSnapshot
        {
            Group = def.Group,
            Number = def.Number,
            Level = item.Level,
            Durability = (byte)Math.Clamp((int)item.Durability, 0, 255),
            Skill = item.HasSkill,
            Luck = hasLuck,
            OptionLevel = optionLevel,
            ExcellentOptions = exMask,
            NameEn = ItemCosts.NameWithPieces(item, en),
            NameVi = ItemCosts.NameWithPieces(item, vi),
            OriginSummary = string.IsNullOrWhiteSpace(origin) ? "No prior Activity Log record" : origin,
            Serial = item.EnsureSerial(),
        };
    }

    /// <inheritdoc />
    public object CreateDefaultConfig() => new EscrowConfiguration();

    /// <summary>Gets or sets a test hook run after a delivery was given and before its claim ends (MF-C tests).</summary>
    internal Func<EscrowOwedDelivery, ValueTask>? AfterGiveForTests { get; set; }

    /// <summary>
    /// Gets or sets a test hook which commits the asset operations of a claim (goods, jewels) in place of
    /// <see cref="AssetOperationCommitter.CommitAsync"/> (MF-D, MF-E, SF-4 tests: an answer lost, a refusal).
    /// </summary>
    internal Func<Player, AssetOperationRequest, ValueTask<AssetCommitStatus?>>? CommitForTests { get; set; }

    /// <summary>
    /// Gets or sets how long a payment without a receipt waits before it is forgotten: a commit which lost its connection
    /// could still be written in this moment.
    /// </summary>
    internal static TimeSpan UnsavedPaymentWait { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>Gets or sets a test hook which gives the coins of a claim in place of <see cref="MissionCoinGranter.GrantOnceAsync"/> (SF-3 tests).</summary>
    internal Func<CoinGrant, ValueTask<CoinGrantResult>>? CoinGrantForTests { get; set; }

    /// <summary>Gets or builds the engine for current configuration.</summary>
    /// <returns>Active <see cref="EscrowEngine"/>.</returns>
    public EscrowEngine GetEngine()
    {
        var cfg = this.Configuration ??= new EscrowConfiguration();
        if (this._engine is { } cached && ReferenceEquals(cached.Config, cfg))
        {
            return cached.Engine;
        }

        var engine = new EscrowEngine(cfg, EscrowStore.Open(cfg.FileName));
        this._engine = (cfg, engine);
        return engine;
    }

    /// <summary>Gets the Direct P2P VND rule engine sharing the same atomic store.</summary>
    /// <returns>Active <see cref="EscrowDirectVndEngine"/>.</returns>
    public EscrowDirectVndEngine GetDirectEngine()
    {
        var core = this.GetEngine();
        return new EscrowDirectVndEngine(core.Configuration, core.Store);
    }

    /// <summary>Gets the Host-mediated VND rule engine sharing the same atomic store.</summary>
    /// <returns>Active <see cref="EscrowHostVndEngine"/>.</returns>
    public EscrowHostVndEngine GetHostEngine()
    {
        var core = this.GetEngine();
        return new EscrowHostVndEngine(core.Configuration, core.Store);
    }

    /// <summary>Gets the Trade Credit double-entry engine sharing the same atomic store.</summary>
    /// <returns>Active <see cref="EscrowTradeCreditEngine"/>.</returns>
    public EscrowTradeCreditEngine GetTradeCreditEngine()
    {
        var core = this.GetEngine();
        return new EscrowTradeCreditEngine(core.Configuration, core.Store);
    }

    /// <inheritdoc />
    public void ForceStart() => this._lastExpireUtc = DateTime.MinValue;

    /// <inheritdoc />
    public ValueTask ExecuteTaskAsync(GameContext gameContext)
    {
        var cfg = this.Configuration ?? new EscrowConfiguration();
        if (!cfg.Enabled)
        {
            return ValueTask.CompletedTask;
        }

        var now = DateTime.UtcNow;
        if (now - this._lastExpireUtc < TimeSpan.FromMinutes(1))
        {
            return ValueTask.CompletedTask;
        }

        this._lastExpireUtc = now;

        // A payment which arrived in time comes before the check for contracts which ran out.
        foreach (var (payment, result, contract) in EscrowHostPayments.CarryOut(this.GetHostEngine(), this.GetEngine().Store, BankTopUpOutbox.For(HNMO.Interfaces.HnmoStateOwnership.PaidEscrowSection), now))
        {
            ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
            {
                Id = $"esc-hvp-{Guid.NewGuid():N}",
                TimestampUtc = now,
                Kind = ActivityKind.Trade,
                Account = contract?.AcceptedByLogin ?? "SYSTEM",
                PartnerAccount = contract?.SellerLogin ?? string.Empty,
                Details = result == "Ok"
                    ? $"Host VND payment {payment.Reference} released {contract?.ContractId} ({payment.AmountVnd:N0} VND); seller payout queued."
                    : $"Host VND payment {payment.Reference} for {contract?.ContractId ?? payment.Note} ({payment.AmountVnd:N0} VND): {result}. Nothing was released; check whether the money is owed back.",
            });
        }

        var expired = this.GetEngine().ExpireDueContracts(now);
        var directChanged = this.GetDirectEngine().ProcessTimeouts(now);
        var hostChanged = this.GetHostEngine().ProcessHostTimeouts(now);
        if (EscrowTradeCreditEngine.IsCompliantAndEnabled(cfg))
        {
            this.GetTradeCreditEngine().Reconcile(now);
        }

        if (expired > 0 || directChanged > 0 || hostChanged > 0)
        {
            ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
            {
                Id = $"esc-exp-{Guid.NewGuid():N}",
                TimestampUtc = now,
                Kind = ActivityKind.Trade,
                Account = "SYSTEM",
                ItemSummary = $"Expired/updated {expired + directChanged + hostChanged} escrow contract(s)",
                Details = "Auto-expired contracts returned goods or auto-escalated unpaid confirmations.",
            });
        }

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public async ValueTask PlayerStateChangedAsync(Player player, State previousState, State currentState)
    {
        if (currentState == PlayerState.EnteredWorld && this.Configuration is { Enabled: true } && CanMutateEscrowState(player))
        {
            await this.ClaimOwedAsync(player, silentWhenEmpty: true).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    public ValueTask<IReadOnlyList<EconomyAccountTotals>> GetExternalAssetsAsync(CancellationToken cancellationToken)
    {
        if (this.Configuration is not { Enabled: true })
        {
            return ValueTask.FromResult<IReadOnlyList<EconomyAccountTotals>>([]);
        }

        var list = this.GetEngine().Store.Read(data =>
        {
            var byAcc = new Dictionary<string, EconomyAccountTotals>(StringComparer.OrdinalIgnoreCase);
            foreach (var c in data.Contracts.Where(c => c.Status is EscrowContractStatus.Open or EscrowContractStatus.Frozen))
            {
                if (!byAcc.TryGetValue(c.SellerLogin, out var entry))
                {
                    entry = new EconomyAccountTotals { AccountLogin = c.SellerLogin };
                    byAcc[c.SellerLogin] = entry;
                }

                entry.Zen += c.EscrowedZen;
                entry.Jewels += c.EscrowedJewels.Sum(j => Math.Max(0, j.Quantity));
                entry.ValuableItems += c.Items.Count;
            }

            foreach (var o in data.OwedDeliveries)
            {
                if (!byAcc.TryGetValue(o.RecipientLogin, out var entry))
                {
                    entry = new EconomyAccountTotals { AccountLogin = o.RecipientLogin };
                    byAcc[o.RecipientLogin] = entry;
                }

                entry.Zen += o.Zen;
                entry.Jewels += o.Jewels.Sum(j => Math.Max(0, j.Quantity));
                entry.ValuableItems += o.Items.Count;
            }

            return (IReadOnlyList<EconomyAccountTotals>)byAcc.Values.ToList();
        });

        return ValueTask.FromResult(list);
    }

    /// <summary>Handles <c>HnmoEscrowCommand</c> packet from web client (<c>F5 4C</c>).</summary>
    /// <param name="player">Sender player.</param>
    /// <param name="action">Command action byte.</param>
    /// <param name="payloadJson">JSON parameters.</param>
    /// <param name="targetPrefill">Optional target character pre-fill for open request.</param>
    /// <param name="openWindow">True when an explicit chat command should open the window on arrival.</param>
    /// <returns>A task representing command handling.</returns>
    public async ValueTask HandlePacketAsync(Player player, byte action, string? payloadJson, string? targetPrefill = null, bool openWindow = false)
    {
        if (this.Configuration is not { Enabled: true })
        {
            await this.SendStateAsync(player, requested: true, noticeEn: "Escrow contracts are disabled on this server.", noticeVi: "Hợp đồng ký gửi đang tắt trên server.", isError: true).ConfigureAwait(false);
            return;
        }

        JsonDocument? doc = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(payloadJson))
            {
                doc = JsonDocument.Parse(payloadJson);
                if (doc.RootElement.ValueKind != JsonValueKind.Object)
                {
                    doc.Dispose();
                    doc = null;
                }
            }
        }
        catch
        {
            doc = null;
        }

        using (doc)
        {
            if (action != 0 && !CanMutateEscrowState(player))
            {
                await this.SendStateAsync(
                    player,
                    requested: true,
                    noticeEn: "Finish trading, NPC dialog, chaos mix, or duel before using Escrow.",
                    noticeVi: "Vui lòng đóng giao dịch, NPC, xoay đồ hoặc đấu trường trước khi dùng Ký gửi.",
                    isError: true).ConfigureAwait(false);
                return;
            }

            // 1 create, 2 accept, 5 and 6 direct payment, 11 and 12 payment to the host: these begin something new. Everything
            // else ends, extends or pays out what is there.
            if (action is 1 or 2 or 5 or 6 or 11 or 12 && this.IsClosingForCurrentRealm)
            {
                await this.SendStateAsync(
                    player,
                    requested: true,
                    noticeEn: "Escrow is closed for new contracts. Contracts which are already running go on to their end.",
                    noticeVi: "Ký gửi đã ngừng nhận hợp đồng mới. Các hợp đồng đang chạy vẫn tiếp tục tới khi xong.",
                    isError: true).ConfigureAwait(false);
                return;
            }

            var root = doc?.RootElement;
            switch (action)
            {
                case 0: // RequestState
                    this.GetEngine().ExpireDueContracts(DateTime.UtcNow);
                    this.GetDirectEngine().ProcessTimeouts(DateTime.UtcNow);
                    this.GetHostEngine().ProcessHostTimeouts(DateTime.UtcNow);
                    await this.SendStateAsync(player, requested: true, prefillTarget: targetPrefill, openWindow: openWindow).ConfigureAwait(false);
                    break;
                case 1: // CreateContract
                    await this.CreateContractFromPlayerAsync(player, root).ConfigureAwait(false);
                    break;
                case 2: // AcceptContract
                    await this.AcceptContractFromPlayerAsync(player, root).ConfigureAwait(false);
                    break;
                case 3: // CancelContract
                    await this.CancelContractFromPlayerAsync(player, root).ConfigureAwait(false);
                    break;
                case 4: // ClaimOwed
                    await this.ClaimOwedAsync(player, silentWhenEmpty: false).ConfigureAwait(false);
                    break;
                case 5: // CreateDirectVnd
                    await this.CreateDirectVndFromPlayerAsync(player, root).ConfigureAwait(false);
                    break;
                case 6: // ReserveDirectVnd
                    await this.ReserveDirectVndFromPlayerAsync(player, root).ConfigureAwait(false);
                    break;
                case 7: // ExtendDirectVnd
                    await this.ExtendDirectVndFromPlayerAsync(player, root).ConfigureAwait(false);
                    break;
                case 8: // BuyerMarkPaid
                    await this.BuyerMarkPaidFromPlayerAsync(player, root).ConfigureAwait(false);
                    break;
                case 9: // SellerConfirmPaid
                    await this.SellerConfirmPaidFromPlayerAsync(player, root).ConfigureAwait(false);
                    break;
                case 10: // OpenDispute
                    await this.OpenDisputeFromPlayerAsync(player, root).ConfigureAwait(false);
                    break;
                case 11: // CreateHostVnd
                    await this.CreateHostVndFromPlayerAsync(player, root).ConfigureAwait(false);
                    break;
                case 12: // ReserveHostVnd
                    await this.ReserveHostVndFromPlayerAsync(player, root).ConfigureAwait(false);
                    break;
                case 13: // RegisterTradeCreditBank
                    await this.RegisterTradeCreditBankFromPlayerAsync(player, root).ConfigureAwait(false);
                    break;
                case 14: // ConvertTradeCreditToCoins
                    await this.ConvertTradeCreditFromPlayerAsync(player, root).ConfigureAwait(false);
                    break;
                case 15: // RequestTradeCreditCashOut
                    await this.RequestCashOutFromPlayerAsync(player, root).ConfigureAwait(false);
                    break;
                default:
                    await this.SendStateAsync(player, requested: true).ConfigureAwait(false);
                    break;
            }
        }
    }

    /// <summary>Sends serialized <see cref="EscrowStoreData"/> projection to <paramref name="player"/> (<c>F5 4D</c>).</summary>
    /// <param name="player">Recipient player.</param>
    /// <param name="requested">Whether triggered by explicit request.</param>
    /// <param name="noticeEn">Optional EN status message.</param>
    /// <param name="noticeVi">Optional VI status message.</param>
    /// <param name="isError">Whether status is an error.</param>
    /// <param name="prefillTarget">Optional counterparty character name.</param>
    /// <returns>A task representing the send operation.</returns>
    public async ValueTask SendStateAsync(
        Player player,
        bool requested,
        string? noticeEn = null,
        string? noticeVi = null,
        bool isError = false,
        string? prefillTarget = null,
        bool openWindow = false)
    {
        var login = player.Account?.LoginName ?? string.Empty;
        var charName = player.SelectedCharacter?.Name ?? string.Empty;
        var engine = this.GetEngine();
        var cfg = engine.Configuration;
        var enabled = cfg.Enabled;

        var bagItems = (player.Inventory?.Items ?? [])
            .Where(i => i.Definition is not null
                && i.ItemSlot >= InventoryConstants.EquippableSlotsCount
                && i.ItemSlot < InventoryConstants.FirstStoreItemSlotIndex)
            .OrderBy(i => i.ItemSlot)
            .Select(i => new
            {
                slot = i.ItemSlot,
                nameEn = ItemCosts.NameWithPieces(i, i.Definition!.Name.GetTranslation(CultureInfo.GetCultureInfo("en")) ?? i.Definition.Name.ValueInNeutralLanguage),
                nameVi = ItemCosts.NameWithPieces(i, i.Definition.Name.GetTranslation(CultureInfo.GetCultureInfo("vi")) ?? i.Definition.Name.ValueInNeutralLanguage),
                level = i.Level,
                durability = (int)Math.Ceiling(i.Durability),
            })
            .ToList();

        var accountId = player.Account?.GetId() ?? Guid.Empty;

        // The escrow window names the jewels by currency (JewelBless…); each shows the free Jewel Bank balance it is
        // paid from (bless…). Bound balances aren't shown: escrow can't use them (K3).
        var bankBalances = accountId == Guid.Empty
            ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, int>(
                await player.PersistenceContext.GetJewelBankBalancesAsync(accountId).ConfigureAwait(false),
                StringComparer.OrdinalIgnoreCase);
        var jewelBalances = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var currency in new[] { EscrowCurrency.JewelBless, EscrowCurrency.JewelSoul, EscrowCurrency.JewelChaos, EscrowCurrency.JewelCreation, EscrowCurrency.JewelLife })
        {
            jewelBalances[currency.ToString()] = bankBalances.GetValueOrDefault(EscrowJewelKeys.ToBankKey(currency, BankConfiguration(player)) ?? string.Empty);
        }

        var tcEnabled = EscrowTradeCreditEngine.IsCompliantAndEnabled(cfg);
        var tcAcct = this.GetTradeCreditEngine().GetAccount(login);
        var nowUtc = DateTime.UtcNow;
        var isClosing = this.IsClosingForCurrentRealm;

        var snapshot = engine.Store.Read(data => new
        {
            enabled,
            accountLogin = login,
            characterName = charName,
            prefillTarget = prefillTarget ?? string.Empty,
            requiresPin = cfg.RequireSecondPassword && !string.IsNullOrWhiteSpace(player.Account?.VaultPassword),
            feePercent = cfg.FeePercent,
            minFee = cfg.MinFee,
            maxFee = cfg.MaxFee,
            feePayer = cfg.FeePayer.ToString(),
            allowedCurrencies = cfg.AllowedCurrencies
                .Where(c => c != EscrowCurrency.TradeCredit || tcEnabled)
                .Select(c => c.ToString())
                .ToList(),
            highValueCoins = cfg.HighValueThresholdCoins,
            highValueZen = cfg.HighValueThresholdZen,
            highValueJewels = cfg.HighValueThresholdJewels,
            cooldownHours = cfg.PostEscrowTradeCooldownHours,
            directVndEnabled = EscrowDirectVndEngine.IsCompliantAndEnabled(cfg),
            directVndPaymentWindowMinutes = cfg.DirectVndPaymentWindowMinutes,
            directVndExtendMinutes = cfg.DirectVndExtendMinutes,
            directVndServiceFeeCurrency = cfg.DirectVndServiceFeeCurrency.ToString(),
            directVndServiceFeeCoins = cfg.DirectVndServiceFeeCoins,
            directVndServiceFeePercent = cfg.DirectVndServiceFeePercent,
            directVndFeePayer = cfg.DirectVndFeePayer.ToString(),
            directVndMaxSellerBondCoins = cfg.DirectVndMaxSellerBondCoins,
            directVndMaxReceiptBytes = cfg.DirectVndMaxReceiptBytes,
            hostVndEnabled = EscrowHostVndEngine.IsCompliantAndEnabled(cfg),
            hostVndFeePercent = cfg.HostVndFeePercent,
            hostVndMinFeeVnd = cfg.HostVndMinFeeVnd,
            hostVndMaxFeeVnd = cfg.HostVndMaxFeeVnd,
            hostVndPaymentWindowMinutes = cfg.HostVndPaymentWindowMinutes,
            hostVndPayoutDays = cfg.HostVndPayoutDays,
            hostVndDisputeWindowHours = cfg.HostVndDisputeWindowHours,
            tradeCreditEnabled = tcEnabled,
            tradeCreditVndPerUnit = cfg.TradeCreditVndPerUnit,
            tradeCreditToCoinRate = cfg.TradeCreditToCoinRate,
            tradeCreditHoldHours = cfg.TradeCreditCashOutHoldHours,
            tradeCreditFeePercent = cfg.TradeCreditCashOutFeePercent,
            tradeCreditMinFeeUnits = cfg.TradeCreditCashOutMinFeeUnits,
            tradeCreditAccount = new
            {
                spendableUnits = tcAcct.SpendableUnits,
                generalUnits = tcAcct.GeneralUnits,
                eligibleCashOutUnits = tcAcct.EligibleCashOutUnits(nowUtc),
                lockedCashOutUnits = tcAcct.LockedCashOutUnits,
                bankLocked = tcAcct.BankLocked,
                verifiedBankName = tcAcct.VerifiedBankName,
                verifiedBankAccountNumber = tcAcct.VerifiedBankAccountNumber,
                verifiedBankAccountName = tcAcct.VerifiedBankAccountName,
            },
            reputation = data.Reputations.TryGetValue(login, out var rep) ? rep : new EscrowReputationEntry { LoginName = login },
            bagItems,
            jewelBalances,
            openContracts = data.Contracts
                .Where(c => c.Status is EscrowContractStatus.Open or EscrowContractStatus.Frozen or EscrowContractStatus.ReservedForPayment or EscrowContractStatus.BuyerMarkedPaid or EscrowContractStatus.Disputed)
                .Where(c => string.IsNullOrWhiteSpace(c.TargetBuyer)
                    || string.Equals(c.SellerLogin, login, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(c.AcceptedByLogin, login, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(c.TargetBuyer, login, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(c.TargetBuyer, charName, StringComparison.OrdinalIgnoreCase))
                .Where(c => (!isClosing && c.Status is EscrowContractStatus.Open or EscrowContractStatus.Frozen)
                    || string.Equals(c.SellerLogin, login, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(c.AcceptedByLogin, login, StringComparison.OrdinalIgnoreCase))
                .Take(100)
                .Select(c => EscrowHostVndEngine.ProjectForViewer(EscrowDirectVndEngine.ProjectForViewer(c, login, redactForList: true), login).WithoutOtherLogins(login))
                .ToList(),
            lapsedReservations = data.Contracts
                .Select(c => (Contract: c, Reservation: EscrowDirectVndEngine.FindLapsedReservation(c, login, nowUtc)))
                .Where(x => x.Reservation is not null)
                .Select(x => new
                {
                    contractId = x.Contract.ContractId,
                    sellerCharacter = x.Contract.SellerCharacter,
                    priceAmount = x.Contract.PriceAmount,
                    paymentReference = x.Reservation!.PaymentReference,
                    disputeUntilSydney = EscrowEngine.ToSydneyText(x.Reservation.LapsedAtUtc + EscrowLapsedReservation.DisputeTime),
                    isNoted = x.Reservation.ClaimedAtUtc is not null,
                })
                .ToList(),
            historyContracts = data.Contracts
                .Where(c => c.Status is not EscrowContractStatus.Open and not EscrowContractStatus.Frozen and not EscrowContractStatus.ReservedForPayment and not EscrowContractStatus.BuyerMarkedPaid and not EscrowContractStatus.Disputed)
                .Where(c => string.Equals(c.SellerLogin, login, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(c.AcceptedByLogin, login, StringComparison.OrdinalIgnoreCase))
                .Take(50)
                .Select(c => EscrowHostVndEngine.ProjectForViewer(EscrowDirectVndEngine.ProjectForViewer(c, login, redactForList: true), login).WithoutOtherLogins(login))
                .ToList(),
            owedDeliveries = data.OwedDeliveries
                .Where(o => string.Equals(o.RecipientLogin, login, StringComparison.OrdinalIgnoreCase))
                .ToList(),
            tradeCreditLedger = data.TradeCreditLedger
                .Where(e => string.Equals(e.AccountLogin, login, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(e => e.TimestampUtc)
                .Take(50)
                .ToList(),
            tradeCreditCashOuts = data.TradeCreditCashOuts
                .Where(r => string.Equals(r.AccountLogin, login, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(r => r.CreatedAtUtc)
                .Take(25)
                .ToList(),
            openWindow,
            noticeEn,
            noticeVi,
            isError,
        });

        var json = JsonSerializer.Serialize(snapshot, JsonOptions);
        await player.InvokeViewPlugInAsync<IHnmoEscrowViewPlugIn>(p => p.ShowEscrowAsync(json, requested)).ConfigureAwait(false);
    }

    internal static bool TryDebitAccountCoins(
        Player player,
        CashShopCoinType coinType,
        int amount,
        out CashShopCoinGrant? receipt,
        string? otherCharacter = null)
    {
        receipt = null;
        if (player.Account is not { } account || amount <= 0)
        {
            return amount == 0;
        }

        if (!account.TrySubtractCashShopCoins(coinType, amount))
        {
            return false;
        }

        if (player.PersistenceContext is not null)
        {
            receipt = CashShopBalanceReceipt.Record(
                player.PersistenceContext,
                account,
                coinType,
                -amount,
                CashShopBalanceReason.Escrow,
                otherCharacter);
        }

        return true;
    }

    internal static async ValueTask RefundAccountCoinsAsync(
        Player player,
        CashShopCoinType coinType,
        int amount,
        CashShopCoinGrant? receipt,
        string? otherCharacter = null)
    {
        if (amount < 0)
        {
            player.Logger.LogWarning("Escrow: refused negative coin refund {Amount} {CoinType} for {Player}.", amount, coinType, player);
            return;
        }

        if (player.Account is { } account && amount > 0)
        {
            if (!CashShopCoinExtensions.TryRestoreOrQueueCashShopCoins(
                    player.PersistenceContext,
                    account,
                    coinType,
                    amount,
                    CashShopBalanceReason.Escrow,
                    GrantedBy,
                    "escrow-refund",
                    otherCharacter,
                    player.Logger))
            {
                player.Logger.LogError(
                    "Escrow: could not restore {Amount} {CoinType} directly to {Player} without exceeding int.MaxValue; queued as a pending coin grant.",
                    amount,
                    coinType,
                    player);
            }
        }

        if (receipt is not null && player.PersistenceContext is not null)
        {
            await CashShopBalanceReceipt.RemoveAsync(player.PersistenceContext, receipt).ConfigureAwait(false);
        }
    }

    private static CashShopCoinType MapCoinType(EscrowCurrency currency) => currency switch
    {
        EscrowCurrency.WCoinP => CashShopCoinType.WCoinP,
        EscrowCurrency.GoblinPoints => CashShopCoinType.GoblinPoints,
        _ => CashShopCoinType.WCoinC,
    };

    private static async ValueTask EnsureJewelBankImportedAsync(Player player, string jewelBankFileName)
    {
        if (player.Account is not { } account)
        {
            return;
        }

        await JewelBankDatabaseImport.RunAsync(
            player.GameContext.PersistenceContextProvider,
            player.GameContext.Configuration,
            JewelBankStore.Open(jewelBankFileName),
            dryRun: false,
            account.LoginName,
            account.GetId()).ConfigureAwait(false);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, SemaphoreSlim> AcceptGates = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The scope of one accept attempt's operation ids: the request's own id when the client sends one (a retry of
    /// the same request), otherwise a new one per attempt, so a rolled-back attempt never makes a later one look paid.</summary>
    /// <param name="contractId">The contract.</param>
    /// <param name="login">The buyer's login name.</param>
    /// <param name="clientRequestId">The request id the client sent, if any.</param>
    /// <returns>The scope.</returns>
    internal static string AcceptAttemptScope(string contractId, string login, string? clientRequestId)
    {
        var trimmed = clientRequestId?.Trim();
        return string.IsNullOrEmpty(trimmed)
            ? $"{contractId}:{login}:{Guid.NewGuid():N}"
            : $"{contractId}:{login}:{trimmed}";
    }

    internal static bool IsValidClientRequestId(string? rawId)
    {
        if (string.IsNullOrEmpty(rawId))
        {
            return true;
        }

        var trimmed = rawId.Trim();
        return trimmed.Length <= 128 && !rawId.Any(char.IsControl);
    }

    internal static Guid DeterministicOperationId(string scope)
    {
        var hash = System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(scope));
        return new Guid(hash.AsSpan(0, 16));
    }

    private static async ValueTask<AssetCommitStatus?> TryAdjustJewelBankAsync(
        Player player,
        Guid operationId,
        string kind,
        string payload,
        IReadOnlyList<JewelBankDelta> deltas,
        Func<Player, AssetOperationRequest, ValueTask<AssetCommitStatus?>>? commit = null)
    {
        var accountId = player.Account?.GetId() ?? Guid.Empty;
        if (accountId == Guid.Empty || deltas.Count == 0)
        {
            return AssetCommitStatus.Refused;
        }

        var request = new AssetOperationRequest(
            operationId,
            accountId,
            kind,
            AssetOperationCommitter.PayloadHash(payload),
            "escrow",
            payload,
            deltas);
        var status = commit is not null
            ? await commit(player, request).ConfigureAwait(false)
            : await AssetOperationCommitter.CommitAsync(player, request).ConfigureAwait(false);
        if (status is null && commit is not null)
        {
            // SF-4: a replaced commit (tests) whose outcome is lost; CommitAsync marks it itself.
            AssetOperationCommitter.MarkOutcomeLost(player, request);
        }

        return status;
    }

    private static JewelBank.JewelBankConfiguration? BankConfiguration(Player player) => JewelBank.JewelBankPlugIn.Get(player.GameContext)?.Configuration;

    /// <summary>
    /// Reads whether the legacy items of a delivery (recorded before the held storage, no storage id) are still "held": they
    /// are made from their record at the give, so they are until the delivery's goods receipt is written (round 9 nit).
    /// An unreadable receipt counts as held.
    /// </summary>
    private static async ValueTask<bool> LegacyItemsStillHeldAsync(Player player, EscrowOwedDelivery delivery)
        => await HasAllReceiptsAsync(player, $"escrow:claim-goods:{delivery.DeliveryId}").ConfigureAwait(false) != true;

    private static async ValueTask<bool> AnyStillHeldBoundAsync(Player player, IEnumerable<EscrowItemSnapshot> items, bool legacyHeld)
    {
        foreach (var item in items)
        {
            // An item recorded before the held storage (no storage id) is made from its record at the give: it is "held"
            // until then (its goods receipt isn't written), and bound by its serial.
            var bound = item.StorageId == Guid.Empty
                ? legacyHeld && item.Serial is { } serial && serial != Guid.Empty && HNMO.Interfaces.GiftItemRegistry.IsBound(serial)
                : (await HeldItems.ReadHeldAsync(player.PersistenceContext, item.StorageId).ConfigureAwait(false)) is (true, true);
            if (bound)
            {
                return true;
            }
        }

        return false;
    }

    private static async ValueTask<bool> AnyHeldItemBoundAsync(Player player, IEnumerable<EscrowItemSnapshot> items)
    {
        foreach (var item in items)
        {
            if (await HeldItems.IsBoundNowAsync(player.PersistenceContext, item.StorageId, item.Serial).ConfigureAwait(false))
            {
                return true;
            }
        }

        return false;
    }

    private static async ValueTask<AssetCommitStatus?> RefundJewelsToBankAsync(Player player, string scopeKey, IReadOnlyList<EscrowJewelLine> jewels, Func<Player, AssetOperationRequest, ValueTask<AssetCommitStatus?>>? commit = null)
    {
        if (jewels.Count == 0)
        {
            return AssetCommitStatus.Committed;
        }

        // Records name the jewels by escrow currency or bank key; both go to the bank key. A key escrow doesn't deal in
        // (an older record) is paid back to the very key it was taken from, so nothing is lost.
        var deltas = jewels
            .GroupBy(j => EscrowJewelKeys.ToBankKey(j.JewelKey, BankConfiguration(player)) ?? j.JewelKey, StringComparer.OrdinalIgnoreCase)
            .Select(g => new JewelBankDelta(g.Key, g.Sum(x => x.Quantity), int.MaxValue))
            .Where(d => d.Delta > 0)
            .ToList();
        if (deltas.Count == 0)
        {
            return AssetCommitStatus.Committed;
        }

        var payload = "refund|" + string.Join(",", deltas.Select(d => $"{d.JewelKey}:{d.Delta}"));
        var status = await TryAdjustJewelBankAsync(player, DeterministicOperationId($"escrow:refund:{scopeKey}"), "escrow-refund", payload, deltas, commit).ConfigureAwait(false);
        if (status is not (AssetCommitStatus.Committed or AssetCommitStatus.AlreadyCommitted))
        {
            player.Logger.LogError("Escrow: Jewel Bank refund failed for {Scope} with status {Status}.", scopeKey, status);
        }

        return status;
    }

    private static (string En, string Vi) TranslateError(string err, EscrowConfiguration cfg) => err switch
    {
        "BannedItem" => ("That item is banned from escrow.", "Vật phẩm nằm trong danh sách cấm ký gửi."),
        "NeedsHighValueConfirmation" => ("High-value transaction — tick the confirmation checkbox to proceed.", "Giao dịch giá trị lớn — vui lòng đánh dấu xác nhận thêm."),
        "TooManyOpenContracts" => ($"Maximum {cfg.MaxOpenContractsPerAccount} open contracts per account.", $"Đạt tối đa {cfg.MaxOpenContractsPerAccount} hợp đồng mở mỗi tài khoản."),
        "SelfTargetNotAllowed" => ("Cannot target your own account.", "Không thể tạo hợp đồng cho chính tài khoản mình."),
        "Frozen" => ("This contract is frozen by an administrator.", "Hợp đồng đang bị quản trị viên tạm khóa."),
        "ItemBound" => ("An item of this contract is bound now and can't go to the buyer; the contract is frozen and an administrator will settle it.", "Vật phẩm trong hợp đồng này đã bị khóa nên không giao cho người mua được; hợp đồng bị tạm khóa và quản trị viên sẽ xử lý."),
        "Expired" => ("Contract expired; goods returned to seller.", "Hợp đồng đã hết hạn; hàng đã trả lại người bán."),
        "AlreadyClosed" => ("Contract has already been accepted or closed.", "Hợp đồng đã có người nhận hoặc đã đóng."),
        "WrongBuyer" => ("This private contract is reserved for a different buyer.", "Hợp đồng riêng này chỉ dành cho người mua được chỉ định."),
        "OwnContract" => ("You cannot accept your own contract.", "Bạn không thể tự nhận hợp đồng của chính mình."),
        "DirectVndDisabledOrUnacknowledged" => ("Direct P2P VND contracts are disabled or missing admin legal acknowledgement.", "Hợp đồng VND trực tiếp đang tắt hoặc chưa được xác nhận pháp lý."),
        "InvalidVndPrice" => ("Direct VND price must be at least 1,000 VND.", "Giá VND trực tiếp phải tối thiểu 1.000 VNĐ."),
        "MissingBankDetails" => ("Seller bank BIN, account number, and holder name are required.", "Cần nhập đủ mã BIN ngân hàng, số tài khoản và tên chủ TK."),
        "InvalidSellerBond" => ($"Seller security bond must be between 0 and {Math.Max(0, cfg.DirectVndMaxSellerBondCoins)}.", $"Tiền cọc người bán phải từ 0 đến {Math.Max(0, cfg.DirectVndMaxSellerBondCoins)}."),
        "InvalidJewelQuantity" => ("Jewel quantity must be between 1 and 2,147,483,647.", "Số lượng ngọc phải từ 1 đến 2.147.483.647."),
        "CoinOverflow" => ("Coin bond + fee exceeds maximum supported integer amount.", "Tổng tiền cọc và phí vượt quá giới hạn tối đa."),
        "DuplicateReference" => ("This payment reference has already been credited.", "Mã giao dịch thanh toán này đã được ghi nhận trước đó."),
        "NotReserved" => ("Contract is not currently reserved for payment.", "Hợp đồng hiện không ở trạng thái chờ chuyển khoản."),
        "AlreadyExtended" => ("Payment window can only be extended once.", "Thời gian thanh toán chỉ được gia hạn 1 lần."),
        "PaymentWindowExpired" => ("Payment window has already expired.", "Thời gian chuyển khoản đã hết hạn."),
        "InvalidReceiptImage" => ("Receipt must be a valid PNG, JPG, or WEBP image within size limit.", "Ảnh biên lai phải là PNG/JPG/WEBP hợp lệ trong giới hạn dung lượng."),
        "NotSeller" => ("Only the seller can confirm receipt of funds.", "Chỉ người bán mới có quyền xác nhận đã nhận tiền."),
        "InvalidState" => ("Operation is not valid in the contract's current status.", "Thao tác không hợp lệ với trạng thái hợp đồng hiện tại."),
        "NotParticipant" => ("Only the seller or accepted buyer may dispute this contract.", "Chỉ người bán hoặc người mua mới có thể mở tranh chấp."),
        "HostVndDisabledOrUnacknowledged" => ("Host-mediated VND contracts are disabled or missing legal acknowledgement.", "Hợp đồng VND qua chủ server đang tắt hoặc chưa xác nhận pháp lý."),
        "HostBankNotConfigured" => ("Host bank account is not configured yet in /escrow-contracts.", "Tài khoản ngân hàng nhận tiền của chủ server chưa được cấu hình."),
        "DisputeWindowClosed" => ("Dispute window has expired for this contract.", "Đã hết thời gian mở tranh chấp cho hợp đồng này."),
        "TradeCreditDisabledOrUnacknowledged" => ("Trade Credit currency is disabled or missing compliance acknowledgement.", "Tiền Tín dụng GD đang tắt hoặc chưa xác nhận pháp lý."),
        "BankAlreadyLocked" => ("Verified payout bank is already locked; ask an admin to change it.", "Tài khoản ngân hàng rút tiền đã khóa sau lần nhập đầu; liên hệ QTV nếu cần đổi."),
        "ConversionDisabled" => ("Trade Credit to coin conversion is disabled.", "Chức năng đổi Tín dụng sang Xu đang tắt."),
        "InsufficientTradeCredit" => ("Insufficient Trade Credit balance.", "Không đủ số dư Tín dụng giao dịch."),
        "VerifiedBankRequired" => ("Register your verified payout bank account first.", "Vui lòng lưu tài khoản ngân hàng rút tiền trước."),
        "NoMaturedProceeds" => ("Only matured cash-sale proceeds (after hold period) can be cashed out.", "Chỉ tiền thu từ hợp đồng bán đã qua thời gian giữ mới được rút."),
        "DailyCashOutLimitExceeded" => ("Daily Trade Credit cash-out limit reached.", "Đã vượt hạn mức rút tiền Tín dụng trong ngày."),
        "MonthlyCashOutLimitExceeded" => ("Monthly Trade Credit cash-out limit reached.", "Đã vượt hạn mức rút tiền Tín dụng trong tháng."),
        "AmountBelowMinFee" => ("Cash-out amount must exceed the minimum withdrawal fee.", "Số lượng rút phải lớn hơn phí rút tối thiểu."),
        _ => ($"Escrow action failed ({err}).", $"Thao tác ký gửi thất bại ({err})."),
    };

    private static string ReadString(JsonElement el, string name) =>
        el.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String ? prop.GetString() ?? string.Empty : string.Empty;

    private static long ReadLong(JsonElement el, string name) =>
        el.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var val) ? val : 0;

    private static bool ReadBool(JsonElement el, string name) =>
        el.TryGetProperty(name, out var prop) && (prop.ValueKind == JsonValueKind.True || (prop.ValueKind == JsonValueKind.String && bool.TryParse(prop.GetString(), out var b) && b));

    private ValueTask CreateContractFromPlayerAsync(Player player, JsonElement? root) =>
        this.CreateContractCoreAsync(player, root, EscrowDirectVndEngine.ModeName + ":none");

    private ValueTask CreateDirectVndFromPlayerAsync(Player player, JsonElement? root) =>
        this.CreateContractCoreAsync(player, root, EscrowDirectVndEngine.ModeName);

    private ValueTask CreateHostVndFromPlayerAsync(Player player, JsonElement? root) =>
        this.CreateContractCoreAsync(player, root, EscrowHostVndEngine.ModeName);

    private ValueTask CreateContractCoreAsync(Player player, JsonElement? root, string mode) =>
        player.RunPersistenceExclusiveAsync(() => this.CreateContractLockedAsync(player, root, mode));

    private async ValueTask CreateContractLockedAsync(Player player, JsonElement? root, string mode)
    {
        var directVnd = string.Equals(mode, EscrowDirectVndEngine.ModeName, StringComparison.Ordinal);
        var hostVnd = string.Equals(mode, EscrowHostVndEngine.ModeName, StringComparison.Ordinal);
        if (root is not { } json
            || player.IsTemplatePlayer
            || player.Account?.IsBot == true
            || player.Account?.LoginName is not { Length: > 0 } login
            || player.SelectedCharacter?.Name is not { Length: > 0 } charName)
        {
            return;
        }

        var engine = this.GetEngine();
        var cfg = engine.Configuration;
        var now = DateTime.UtcNow;

        if (TestModeSpeedController.Default.HasUsedSpeedUp(login))
        {
            await this.SendStateAsync(player, true, "A test account can't use escrow after the speed-up was used on this server.", "Tài khoản thử không thể dùng ký gửi sau khi server này đã dùng tăng tốc.", true).ConfigureAwait(false);
            return;
        }

        if (directVnd && !EscrowDirectVndEngine.IsCompliantAndEnabled(cfg))
        {
            await this.SendStateAsync(player, true, "Direct P2P VND mode is disabled.", "Hợp đồng VND trực tiếp hiện đang tắt.", true).ConfigureAwait(false);
            return;
        }

        if (hostVnd && !EscrowHostVndEngine.IsCompliantAndEnabled(cfg))
        {
            await this.SendStateAsync(player, true, "Host-mediated VND mode is disabled.", "Hợp đồng VND qua chủ server hiện đang tắt.", true).ConfigureAwait(false);
            return;
        }

        if (!EscrowEngine.MeetsAccountAgeRequirement(cfg, player.Account.RegistrationDate, now))
        {
            await this.SendStateAsync(player, true, $"Accounts must be at least {cfg.MinAccountAgeDays} day(s) old to use escrow.", $"Tài khoản phải đủ {cfg.MinAccountAgeDays} ngày tuổi mới được ký gửi.", true).ConfigureAwait(false);
            return;
        }

        var pin = ReadString(json, "pin");
        if (!await this.VerifySecondPasswordAsync(player, cfg, pin).ConfigureAwait(false))
        {
            return;
        }

        var slotList = new List<byte>();
        if (json.TryGetProperty("slots", out var slotsEl) && slotsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in slotsEl.EnumerateArray())
            {
                if (s.ValueKind == JsonValueKind.Number && s.TryGetInt32(out var slotNum) && slotNum is >= 0 and <= 255)
                {
                    slotList.Add((byte)slotNum);
                }
            }
        }
        else if (json.TryGetProperty("slot", out var singleSlot) && singleSlot.ValueKind == JsonValueKind.Number && singleSlot.TryGetInt32(out var singleNum) && singleNum is > 0 and <= 255)
        {
            slotList.Add((byte)singleNum);
        }

        var rawZen = ReadLong(json, "escrowedZen");
        var rawPrice = ReadLong(json, "priceAmount");
        if (rawZen < 0 || rawPrice <= 0)
        {
            await this.SendStateAsync(player, true, "Escrowed Zen and asking price must be valid non-negative/positive amounts.", "Zen ký gửi và giá bán phải là số hợp lệ.", true).ConfigureAwait(false);
            return;
        }

        var escrowedZen = rawZen;
        var targetBuyer = ReadString(json, "targetBuyer");
        var priceCurrency = Enum.TryParse<EscrowCurrency>(ReadString(json, "priceCurrency"), true, out var pc) ? pc : EscrowCurrency.WCoinC;
        var priceAmount = rawPrice;
        var deadlineHours = (int)Math.Clamp(ReadLong(json, "deadlineHours"), 0, int.MaxValue);
        var confirmHighValue = ReadBool(json, "confirmHighValue");

        var jewelsList = new List<EscrowJewelLine>();
        var jKey = ReadString(json, "escrowedJewelKey");
        var rawJewelQty = ReadLong(json, "escrowedJewelQty");
        if (!string.IsNullOrWhiteSpace(jKey) && rawJewelQty != 0)
        {
            if (rawJewelQty < 0 || rawJewelQty > int.MaxValue)
            {
                var (en, vi) = TranslateError("InvalidJewelQuantity", cfg);
                await this.SendStateAsync(player, true, en, vi, true).ConfigureAwait(false);
                return;
            }

            var jQty = checked((int)rawJewelQty);
            // K3: only the escrow jewels' free balances can go in; a key from the client is never used as it is (a bound
            // balance, "bound:…", must not leave the account).
            if (EscrowJewelKeys.ToBankKey(jKey, BankConfiguration(player)) is not { } bankKey)
            {
                player.Logger.LogWarning("Escrow: {Login} tried to escrow the jewel key {Key}, which escrow doesn't deal in.", login, jKey);
                await this.SendStateAsync(player, true, "That jewel can't be put in escrow.", "Không thể ký gửi loại ngọc này.", true).ConfigureAwait(false);
                return;
            }

            jewelsList.Add(new EscrowJewelLine { JewelKey = bankKey, Quantity = jQty });
        }

        // Validate & snapshot bag items cleanly BEFORE removing them from inventory.
        var pickedItems = new List<(Item Entity, EscrowItemSnapshot Snapshot)>();
        var safety = AccountSafetyPlugIn.Get(player.GameContext);
        foreach (var slot in slotList.Distinct().Take(5))
        {
            var item = player.Inventory?.GetItem(slot);
            if (item?.Definition is null || slot < InventoryConstants.EquippableSlotsCount || slot >= InventoryConstants.FirstStoreItemSlotIndex)
            {
                await this.SendStateAsync(player, true, $"Invalid bag slot {slot}.", $"Ô túi đồ {slot} không hợp lệ.", true).ConfigureAwait(false);
                return;
            }

            if (safety is not null && await safety.RefuseLockedItemAsync(player, item).ConfigureAwait(false))
            {
                return;
            }

            if (item.IsBoundToOwner())
            {
                await this.SendStateAsync(player, true, "Bound gift items cannot be placed in escrow.", "Vật phẩm quà tặng đã khóa không thể ký gửi.", true).ConfigureAwait(false);
                return;
            }

            if (await RefuseCooldownItemAsync(player, item).ConfigureAwait(false))
            {
                return;
            }

            pickedItems.Add((item, BuildItemSnapshot(item, login, cfg.ActivityLogFileName)));
        }

        if (escrowedZen > 0 && player.Money < escrowedZen)
        {
            await this.SendStateAsync(player, true, "Insufficient Zen in inventory.", "Không đủ Zen trong túi đồ.", true).ConfigureAwait(false);
            return;
        }

        if (pickedItems.Count == 0 && escrowedZen <= 0 && jewelsList.Count == 0)
        {
            await this.SendStateAsync(player, true, "Select at least one item, Zen, or Jewel Bank balance to place in escrow.", "Hãy chọn ít nhất 1 vật phẩm, Zen hoặc Ngọc để ký gửi.", true).ConfigureAwait(false);
            return;
        }

        var rawClientRequestId = ReadString(json, "clientRequestId");
        if (!IsValidClientRequestId(rawClientRequestId))
        {
            await this.SendStateAsync(player, true, "Invalid request id.", "Mã yêu cầu không hợp lệ.", true).ConfigureAwait(false);
            return;
        }

        var trimmedReqId = rawClientRequestId.Trim();
        var opScope = trimmedReqId.Length > 0
            ? $"{login}:{trimmedReqId}"
            : Guid.NewGuid().ToString("N");

        if (trimmedReqId.Length > 0)
        {
            var alreadyCreated = engine.Store.Read(d =>
                d.Contracts.Any(c => string.Equals(c.CompletedCreateScope, opScope, StringComparison.Ordinal)));
            if (alreadyCreated)
            {
                await this.SendStateAsync(player, true, "Escrow contract already created.", "Hợp đồng ký gửi đã được tạo trước đó.", false).ConfigureAwait(false);
                return;
            }
        }

        var sellerCoinDebit = 0;
        var sellerBond = 0L;
        CashShopCoinGrant? sellerCoinReceipt = null;
        var coinType = MapCoinType(cfg.DirectVndServiceFeeCurrency);
        if (directVnd)
        {
            var rawBond = ReadLong(json, "sellerBondCoins");
            var maxBond = Math.Max(0, cfg.DirectVndMaxSellerBondCoins);
            if (rawBond < 0 || rawBond > maxBond)
            {
                var (en, vi) = TranslateError("InvalidSellerBond", cfg);
                await this.SendStateAsync(player, true, en, vi, true).ConfigureAwait(false);
                return;
            }

            sellerBond = rawBond;
            var fee = EscrowDirectVndEngine.ComputeServiceFeeCoins(cfg, priceAmount);
            try
            {
                var totalCoinsLong = checked(sellerBond + fee.SellerFeePaid);
                if (totalCoinsLong < 0 || totalCoinsLong > int.MaxValue)
                {
                    var (en, vi) = TranslateError("CoinOverflow", cfg);
                    await this.SendStateAsync(player, true, en, vi, true).ConfigureAwait(false);
                    return;
                }

                sellerCoinDebit = checked((int)totalCoinsLong);
            }
            catch (OverflowException)
            {
                var (en, vi) = TranslateError("CoinOverflow", cfg);
                await this.SendStateAsync(player, true, en, vi, true).ConfigureAwait(false);
                return;
            }

            if (!TryDebitAccountCoins(player, coinType, sellerCoinDebit, out sellerCoinReceipt, string.IsNullOrWhiteSpace(targetBuyer) ? charName : targetBuyer))
            {
                await this.SendStateAsync(player, true, $"Insufficient {cfg.DirectVndServiceFeeCurrency} for bond/service fee ({sellerCoinDebit} needed).", $"Không đủ {cfg.DirectVndServiceFeeCurrency} cho tiền cọc/phí dịch vụ (cần {sellerCoinDebit}).", true).ConfigureAwait(false);
                return;
            }
        }

        var heldItems = new List<HeldItems.Held>();
        foreach (var (entity, snapshot) in pickedItems)
        {
            if (await HeldItems.HoldAsync(player, entity).ConfigureAwait(false) is not { Id: var heldId } held || heldId == Guid.Empty)
            {
                foreach (var back in heldItems)
                {
                    await HeldItems.ReleaseAsync(player, back).ConfigureAwait(false);
                }

                await RefundAccountCoinsAsync(player, coinType, sellerCoinDebit, sellerCoinReceipt, string.IsNullOrWhiteSpace(targetBuyer) ? charName : targetBuyer).ConfigureAwait(false);
                sellerCoinReceipt = null;
                await this.SendStateAsync(player, true, "The items couldn't be placed in escrow; they stay in your bag.", "Không thể ký gửi vật phẩm; chúng vẫn ở trong túi đồ.", true).ConfigureAwait(false);
                return;
            }

            snapshot.StorageId = heldId;
            snapshot.HeldByAccountId = player.Account is { } holder ? HNMO.Persistence.ObjectExtensions.GetId(holder) : Guid.Empty;
            snapshot.HeldByLogin = login;
            heldItems.Add(held);
        }

        var zenRemoved = false;
        if (escrowedZen > 0)
        {
            if (!player.TryRemoveMoney((int)Math.Min(int.MaxValue, escrowedZen)))
            {
                foreach (var back in heldItems)
                {
                    await HeldItems.ReleaseAsync(player, back).ConfigureAwait(false);
                }

                await RefundAccountCoinsAsync(player, coinType, sellerCoinDebit, sellerCoinReceipt, string.IsNullOrWhiteSpace(targetBuyer) ? charName : targetBuyer).ConfigureAwait(false);
                sellerCoinReceipt = null;
                await this.SendStateAsync(player, true, "Insufficient Zen in inventory.", "Không đủ Zen trong túi đồ.", true).ConfigureAwait(false);
                return;
            }

            zenRemoved = true;
            await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
        }

        if (jewelsList.Count > 0)
        {
            var deltas = jewelsList
                .GroupBy(j => j.JewelKey, StringComparer.OrdinalIgnoreCase)
                .Select(g => new JewelBankDelta(g.Key, -g.Sum(x => x.Quantity), int.MaxValue))
                .ToList();
            var payload = "create|" + string.Join(",", deltas.Select(d => $"{d.JewelKey}:{-d.Delta}"));
            var jewelStatus = await TryAdjustJewelBankAsync(player, DeterministicOperationId($"escrow:create:{opScope}"), "escrow-create", payload, deltas).ConfigureAwait(false);
            var createRolledBack = jewelStatus == AssetCommitStatus.AlreadyCommitted
                && await player.PersistenceContext.GetAssetOperationAsync(DeterministicOperationId($"escrow:refund:create-rollback:{opScope}")).ConfigureAwait(false) is not null;
            if (createRolledBack || jewelStatus is not (AssetCommitStatus.Committed or AssetCommitStatus.AlreadyCommitted))
            {
                foreach (var back in heldItems)
                {
                    await HeldItems.ReleaseAsync(player, back).ConfigureAwait(false);
                }

                if (zenRemoved)
                {
                    player.TryAddMoney((int)Math.Min(int.MaxValue, escrowedZen));
                    await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
                }

                await RefundAccountCoinsAsync(player, coinType, sellerCoinDebit, sellerCoinReceipt, string.IsNullOrWhiteSpace(targetBuyer) ? charName : targetBuyer).ConfigureAwait(false);
                sellerCoinReceipt = null;
                if (jewelStatus == AssetCommitStatus.Refused)
                {
                    await this.SendStateAsync(player, true, "Not enough jewels in your Jewel Bank.", "Không đủ ngọc trong Ngân Hàng Ngọc.", true).ConfigureAwait(false);
                }
                else
                {
                    player.Logger.LogError("Escrow create Jewel Bank debit returned {Status} for {Login} ({Scope}).", jewelStatus, login, opScope);
                    await this.SendStateAsync(player, true, "Unable to verify Jewel Bank transaction; please retry or contact an administrator.", "Không thể xác minh giao dịch Ngân Hàng Ngọc; vui lòng thử lại hoặc liên hệ quản trị viên.", true).ConfigureAwait(false);
                }

                return;
            }
        }

        var rawBankBin = ReadString(json, "bankBin");
        var rawBankName = ReadString(json, "bankName");
        var resolvedBankName = string.IsNullOrWhiteSpace(rawBankName) ? VietnameseBanks.NameOf(rawBankBin) : rawBankName;
        var snapshots = pickedItems.Select(p => p.Snapshot).ToList();
        var (err, created) = directVnd
            ? this.GetDirectEngine().CreateDirectVndContract(
                login,
                charName,
                targetBuyer,
                snapshots,
                escrowedZen,
                jewelsList,
                priceAmount,
                rawBankBin,
                resolvedBankName,
                ReadString(json, "bankAccountNumber"),
                ReadString(json, "bankAccountName"),
                sellerBond,
                ReadString(json, "webhookSecret"),
                deadlineHours,
                confirmHighValue,
                now)
            : hostVnd
            ? this.GetHostEngine().CreateHostVndContract(
                login,
                charName,
                targetBuyer,
                snapshots,
                escrowedZen,
                jewelsList,
                priceAmount,
                rawBankBin,
                resolvedBankName,
                ReadString(json, "bankAccountNumber"),
                ReadString(json, "bankAccountName"),
                deadlineHours,
                confirmHighValue,
                now)
            : engine.CreateContract(
                login,
                charName,
                targetBuyer,
                snapshots,
                escrowedZen,
                jewelsList,
                priceCurrency,
                priceAmount,
                deadlineHours,
                confirmHighValue,
                now);

        if (err != "Ok" || created is null)
        {
            foreach (var back in heldItems)
            {
                await HeldItems.ReleaseAsync(player, back).ConfigureAwait(false);
            }

            if (zenRemoved)
            {
                player.TryAddMoney((int)Math.Min(int.MaxValue, escrowedZen));
                await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
            }

            await RefundAccountCoinsAsync(player, coinType, sellerCoinDebit, sellerCoinReceipt, string.IsNullOrWhiteSpace(targetBuyer) ? charName : targetBuyer).ConfigureAwait(false);
            sellerCoinReceipt = null;
            await RefundJewelsToBankAsync(player, $"create-rollback:{opScope}", jewelsList).ConfigureAwait(false);

            var (en, vi) = TranslateError(err, cfg);
            await this.SendStateAsync(player, true, en, vi, true).ConfigureAwait(false);
            return;
        }

        // The contract holds the items and Zen now: save the player at once, so a restart can't bring them back
        // into the bag while the contract still has them.
        bool saved;
        try
        {
            saved = await player.SaveProgressAsync().ConfigureAwait(false);
        }
        catch (PersistenceConflictException ex)
        {
            player.Logger.LogWarning(ex, "Escrow: persistence conflict saving seller {Login} after creating {ContractId}.", login, created.ContractId);
            saved = false;
        }

        if (!saved)
        {
            if (player.SavesDisabled)
            {
                // H2 fail-safe: uncertain coordinated coin commit; never withdraw the contract, release held items,
                // or refund Zen/coins/Jewel Bank after the save outcome was lost.
                player.Logger.LogError("Escrow: save outcome lost for {ContractId} of {Login} (SavesDisabled); keeping contract and held goods pending without rollback.", created.ContractId, login);
                await this.SendStateAsync(player, true, "The escrow save could not be confirmed; please relog to check its status.", "Chưa xác nhận được lưu hợp đồng ký gửi; vui lòng đăng nhập lại để kiểm tra.", true).ConfigureAwait(false);
                return;
            }

            // The bag and the Zen in the database still have the goods: the contract mustn't have them too. It is
            // withdrawn (nobody can have taken it yet in this moment) and everything goes back to the seller.
            if (engine.WithdrawUnsavedContract(created.ContractId))
            {
                foreach (var back in heldItems)
                {
                    await HeldItems.ReleaseAsync(player, back).ConfigureAwait(false);
                }

                if (zenRemoved)
                {
                    player.TryAddMoney((int)Math.Min(int.MaxValue, escrowedZen));
                    await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
                }

                await RefundAccountCoinsAsync(player, coinType, sellerCoinDebit, sellerCoinReceipt, string.IsNullOrWhiteSpace(targetBuyer) ? charName : targetBuyer).ConfigureAwait(false);
                sellerCoinReceipt = null;
                await RefundJewelsToBankAsync(player, $"create-rollback:{opScope}", jewelsList).ConfigureAwait(false);
                await this.SendStateAsync(player, true, "The escrow couldn't be saved; nothing was placed in escrow. Please try again.", "Không lưu được hợp đồng ký gửi; chưa có gì được ký gửi. Vui lòng thử lại.", true).ConfigureAwait(false);
                return;
            }

            player.Logger.LogCritical("Escrow: {ContractId} of {Login} couldn't be withdrawn after the seller's save failed; an administrator must check it.", created.ContractId, login);
        }

        if (trimmedReqId.Length > 0)
        {
            engine.Store.Mutate(d =>
            {
                var target = d.Contracts.FirstOrDefault(c => string.Equals(c.ContractId, created.ContractId, StringComparison.Ordinal));
                if (target is null)
                {
                    return (false, false);
                }

                target.CompletedCreateScope = opScope;
                return (true, true);
            });
        }

        ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
        {
            Id = $"esc-new-{Guid.NewGuid():N}",
            TimestampUtc = now,
            Kind = ActivityKind.Trade,
            Account = login,
            Character = charName,
            PartnerAccount = targetBuyer,
            ItemSummary = string.Join(", ", pickedItems.Select(x => x.Snapshot.NameEn)),
            ZenDelta = -escrowedZen,
            Details = directVnd
                ? $"Created Direct VND escrow {created.ContractId}: price {priceAmount:N0} VND (ref {created.DirectVnd?.PaymentReference})"
                : $"Created escrow {created.ContractId}: price {priceAmount} {priceCurrency}",
        });

        var traceTarget = string.IsNullOrWhiteSpace(targetBuyer) ? null : targetBuyer;
        foreach (var (entity, snap) in pickedItems)
        {
            TraceEscrowItemMove(entity, snap, login, charName, traceTarget, null, $"Held in escrow contract {created.ContractId}");
        }

        await this.SendStateAsync(player, true, $"Created escrow contract {created.ContractId}.", $"Đã tạo hợp đồng ký gửi {created.ContractId}.").ConfigureAwait(false);
    }

    private async ValueTask ReserveDirectVndFromPlayerAsync(Player player, JsonElement? root)
    {
        if (root is not { } json
            || player.IsTemplatePlayer
            || player.Account?.IsBot == true
            || player.Account?.LoginName is not { Length: > 0 } login
            || player.SelectedCharacter?.Name is not { Length: > 0 } charName)
        {
            return;
        }

        var direct = this.GetDirectEngine();
        var cfg = this.GetEngine().Configuration;
        var now = DateTime.UtcNow;

        if (!EscrowEngine.MeetsAccountAgeRequirement(cfg, player.Account.RegistrationDate, now))
        {
            await this.SendStateAsync(player, true, $"Accounts must be at least {cfg.MinAccountAgeDays} day(s) old to use escrow.", $"Tài khoản phải đủ {cfg.MinAccountAgeDays} ngày tuổi mới được ký gửi.", true).ConfigureAwait(false);
            return;
        }

        if (!await this.VerifySecondPasswordAsync(player, cfg, ReadString(json, "pin")).ConfigureAwait(false))
        {
            return;
        }

        var contractId = ReadString(json, "contractId");
        var coinType = MapCoinType(cfg.DirectVndServiceFeeCurrency);
        CashShopCoinGrant? buyerFeeReceipt = null;
        var (err, reserved) = direct.ReserveForPayment(
            login,
            charName,
            contractId,
            now,
            fee => fee <= int.MaxValue && TryDebitAccountCoins(player, coinType, checked((int)fee), out buyerFeeReceipt, contractId));

        if (err != "Ok" || reserved is null)
        {
            var (en, vi) = err == "PaymentFailed"
                ? ($"Insufficient {cfg.DirectVndServiceFeeCurrency} for service fee.", $"Không đủ {cfg.DirectVndServiceFeeCurrency} trả phí dịch vụ.")
                : TranslateError(err, cfg);
            await this.SendStateAsync(player, true, en, vi, true).ConfigureAwait(false);
            return;
        }

        if (reserved.BuyerTotalDebit > 0)
        {
            bool saved;
            try
            {
                saved = await player.SaveProgressAsync().ConfigureAwait(false);
            }
            catch (PersistenceConflictException ex)
            {
                player.Logger.LogWarning(ex, "Escrow: persistence conflict saving buyer coin debit for Direct VND reservation {ContractId}.", reserved.ContractId);
                saved = false;
            }

            if (!saved)
            {
                if (player.SavesDisabled)
                {
                    // H2 fail-safe: uncertain coordinated coin commit; keep reservation and debit intact for relog/reconciliation.
                    player.Logger.LogError("Escrow: save outcome lost for Direct VND reservation {ContractId} of {Login} (SavesDisabled); keeping reservation without refund.", reserved.ContractId, login);
                    await this.SendStateAsync(player, true, "Could not confirm your coin balance save; reservation is kept pending. Please relog to check.", "Chưa xác nhận được lưu số dư xu; hợp đồng vẫn đang tạm giữ. Vui lòng đăng nhập lại để kiểm tra.", true).ConfigureAwait(false);
                    return;
                }

                if (direct.ReleaseReservationOnSaveFailure(reserved.ContractId, login)
                    && reserved.BuyerTotalDebit <= int.MaxValue)
                {
                    await RefundAccountCoinsAsync(player, coinType, (int)reserved.BuyerTotalDebit, buyerFeeReceipt, contractId).ConfigureAwait(false);
                }

                await this.SendStateAsync(player, true, "Could not save your coin balance; reservation cancelled.", "Không lưu được số dư xu; đã hủy giữ hợp đồng.", true).ConfigureAwait(false);
                return;
            }
        }

        ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
        {
            Id = $"esc-dvres-{Guid.NewGuid():N}",
            TimestampUtc = now,
            Kind = ActivityKind.Trade,
            Account = login,
            Character = charName,
            PartnerAccount = reserved.SellerLogin,
            Details = $"Reserved Direct VND {reserved.ContractId} ({reserved.DirectVnd?.PaymentReference}) until {reserved.DirectVnd?.PaymentDeadlineSydney}",
        });

        await this.SendStateAsync(player, true, $"Reserved {reserved.ContractId}. Transfer {reserved.PriceAmount:N0} VND with ref {reserved.DirectVnd?.PaymentReference}.", $"Đã giữ hợp đồng {reserved.ContractId}. Chuyển {reserved.PriceAmount:N0} VNĐ kèm nội dung {reserved.DirectVnd?.PaymentReference}.").ConfigureAwait(false);
    }

    private async ValueTask ExtendDirectVndFromPlayerAsync(Player player, JsonElement? root)
    {
        if (root is not { } json || player.Account?.LoginName is not { Length: > 0 } login)
        {
            return;
        }

        var (err, updated) = this.GetDirectEngine().ExtendPaymentWindowOnce(login, ReadString(json, "contractId"), DateTime.UtcNow);
        if (err != "Ok" || updated is null)
        {
            var (en, vi) = TranslateError(err, this.GetEngine().Configuration);
            await this.SendStateAsync(player, true, en, vi, true).ConfigureAwait(false);
            return;
        }

        ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
        {
            Id = $"esc-dvext-{Guid.NewGuid():N}",
            TimestampUtc = DateTime.UtcNow,
            Kind = ActivityKind.Trade,
            Account = login,
            Character = player.SelectedCharacter?.Name ?? string.Empty,
            PartnerAccount = updated.SellerLogin,
            Details = $"Extended Direct VND deadline on {updated.ContractId} to {updated.DirectVnd?.PaymentDeadlineSydney}",
        });

        await this.SendStateAsync(player, true, $"Extended deadline to {updated.DirectVnd?.PaymentDeadlineSydney}.", $"Đã gia hạn thanh toán tới {updated.DirectVnd?.PaymentDeadlineSydney}.").ConfigureAwait(false);
    }

    private async ValueTask BuyerMarkPaidFromPlayerAsync(Player player, JsonElement? root)
    {
        if (root is not { } json || player.Account?.LoginName is not { Length: > 0 } login)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var (err, updated) = this.GetDirectEngine().MarkBuyerPaid(
            login,
            ReadString(json, "contractId"),
            ReadString(json, "receiptMime"),
            ReadString(json, "receiptBase64"),
            ReadString(json, "note"),
            now);
        if (err != "Ok" || updated is null)
        {
            var (en, vi) = TranslateError(err, this.GetEngine().Configuration);
            await this.SendStateAsync(player, true, en, vi, true).ConfigureAwait(false);
            return;
        }

        ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
        {
            Id = $"esc-dvpaid-{Guid.NewGuid():N}",
            TimestampUtc = now,
            Kind = ActivityKind.Trade,
            Account = login,
            Character = player.SelectedCharacter?.Name ?? string.Empty,
            PartnerAccount = updated.SellerLogin,
            Details = $"Buyer marked Direct VND paid on {updated.ContractId} ({updated.PriceAmount:N0} VND)",
        });

        await this.SendStateAsync(player, true, $"Marked {updated.ContractId} paid. Waiting for seller confirmation.", $"Đã báo chuyển khoản cho {updated.ContractId}. Đang chờ người bán xác nhận.").ConfigureAwait(false);
    }

    private async ValueTask SellerConfirmPaidFromPlayerAsync(Player player, JsonElement? root)
    {
        if (root is not { } json || player.Account?.LoginName is not { Length: > 0 } login)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var (err, completed) = this.GetDirectEngine().SellerConfirmMoneyReceived(login, ReadString(json, "contractId"), now);
        if (err == "ItemBound")
        {
            var cid = ReadString(json, "contractId");
            var boundItems = this.GetEngine().Store.Read(d => d.Contracts.FirstOrDefault(c => string.Equals(c.ContractId, cid, StringComparison.OrdinalIgnoreCase))?.Items.ToList() ?? []);
            foreach (var snap in boundItems)
            {
                TraceEscrowSnapshotMove(snap, login, player.SelectedCharacter?.Name, null, null, $"Direct VND confirmation refused for {cid}: held item is bound and frozen for admin");
            }

            player.Logger.LogError("Escrow: the seller's confirmation of Direct VND contract {ContractId} was refused: an item is bound; the contract is frozen for an admin.", cid);
        }

        if (err != "Ok" || completed is null)
        {
            var (en, vi) = TranslateError(err, this.GetEngine().Configuration);
            await this.SendStateAsync(player, true, en, vi, true).ConfigureAwait(false);
            return;
        }

        ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
        {
            Id = $"esc-dvok-{Guid.NewGuid():N}",
            TimestampUtc = now,
            Kind = ActivityKind.Trade,
            Account = completed.SellerLogin,
            Character = completed.SellerCharacter,
            PartnerAccount = completed.AcceptedByLogin,
            Details = $"Seller confirmed VND payment on {completed.ContractId} ({completed.PriceAmount:N0} VND).",
        });

        await this.ClaimOwedAsync(player, silentWhenEmpty: true).ConfigureAwait(false);
        await this.SendStateAsync(player, true, $"Confirmed payment on {completed.ContractId}; goods delivered to buyer.", $"Đã xác nhận nhận tiền {completed.ContractId}; đã giao hàng cho người mua.").ConfigureAwait(false);
    }

    private async ValueTask OpenDisputeFromPlayerAsync(Player player, JsonElement? root)
    {
        if (root is not { } json || player.Account?.LoginName is not { Length: > 0 } login)
        {
            return;
        }

        var now = DateTime.UtcNow;
        var cid = ReadString(json, "contractId");
        var reason = ReadString(json, "reason");
        var existing = this.GetEngine().Store.Read(d => d.Contracts.FirstOrDefault(x => string.Equals(x.ContractId, cid, StringComparison.OrdinalIgnoreCase)));
        var (err, disputed) = existing?.HostVnd is not null
            ? this.GetHostEngine().OpenHostDispute(login, cid, reason, now)
            : this.GetDirectEngine().OpenDispute(login, cid, reason, now);
        if (err is not ("Ok" or "ClaimNoted") || disputed is null)
        {
            var (en, vi) = TranslateError(err, this.GetEngine().Configuration);
            await this.SendStateAsync(player, true, en, vi, true).ConfigureAwait(false);
            return;
        }

        if (err == "ClaimNoted")
        {
            await this.SendStateAsync(player, true, $"Your dispute about {disputed.ContractId} is noted. Admin will review.", $"Đã ghi nhận tranh chấp của bạn về {disputed.ContractId}. QTV sẽ xem xét.").ConfigureAwait(false);
            return;
        }

        ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
        {
            Id = $"esc-disp-{Guid.NewGuid():N}",
            TimestampUtc = now,
            Kind = ActivityKind.Trade,
            Account = login,
            PartnerAccount = string.Equals(login, disputed.SellerLogin, StringComparison.OrdinalIgnoreCase) ? disputed.AcceptedByLogin : disputed.SellerLogin,
            Details = $"Opened dispute on {disputed.ContractId}: {disputed.DirectVnd?.DisputeReason ?? disputed.HostVnd?.DisputeReason}",
        });

        await this.SendStateAsync(player, true, $"Dispute opened on {disputed.ContractId}. Admin will review.", $"Đã mở tranh chấp cho {disputed.ContractId}. QTV sẽ xem xét.").ConfigureAwait(false);
    }

    private async ValueTask ReserveHostVndFromPlayerAsync(Player player, JsonElement? root)
    {
        if (root is not { } json
            || player.IsTemplatePlayer
            || player.Account?.IsBot == true
            || player.Account?.LoginName is not { Length: > 0 } login
            || player.SelectedCharacter?.Name is not { Length: > 0 } charName)
        {
            return;
        }

        var cfg = this.GetEngine().Configuration;
        var now = DateTime.UtcNow;
        if (!EscrowEngine.MeetsAccountAgeRequirement(cfg, player.Account.RegistrationDate, now))
        {
            await this.SendStateAsync(player, true, $"Accounts must be at least {cfg.MinAccountAgeDays} day(s) old to use escrow.", $"Tài khoản phải đủ {cfg.MinAccountAgeDays} ngày tuổi mới được ký gửi.", true).ConfigureAwait(false);
            return;
        }

        if (!await this.VerifySecondPasswordAsync(player, cfg, ReadString(json, "pin")).ConfigureAwait(false))
        {
            return;
        }

        var (err, reserved) = this.GetHostEngine().ReserveForHostPayment(login, charName, ReadString(json, "contractId"), now);
        if (err != "Ok" || reserved is null)
        {
            var (en, vi) = TranslateError(err, cfg);
            await this.SendStateAsync(player, true, en, vi, true).ConfigureAwait(false);
            return;
        }

        ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
        {
            Id = $"esc-hvres-{Guid.NewGuid():N}",
            TimestampUtc = now,
            Kind = ActivityKind.Trade,
            Account = login,
            Character = charName,
            PartnerAccount = reserved.SellerLogin,
            Details = $"Reserved Host VND {reserved.ContractId} ({reserved.HostVnd?.PaymentReference}) until {reserved.HostVnd?.PaymentDeadlineSydney}",
        });

        await this.SendStateAsync(player, true, $"Reserved {reserved.ContractId}. Pay Host VietQR {reserved.PriceAmount:N0} VND with ref {reserved.HostVnd?.PaymentReference}.", $"Đã giữ {reserved.ContractId}. Chuyển qua VietQR chủ server {reserved.PriceAmount:N0} VNĐ kèm nội dung {reserved.HostVnd?.PaymentReference}.").ConfigureAwait(false);
    }

    private async ValueTask RegisterTradeCreditBankFromPlayerAsync(Player player, JsonElement? root)
    {
        if (root is not { } json || player.Account?.LoginName is not { Length: > 0 } login)
        {
            return;
        }

        var cfg = this.GetEngine().Configuration;
        var bankBin = ReadString(json, "bankBin");
        var rawBankName = ReadString(json, "bankName");
        var bankName = string.IsNullOrWhiteSpace(rawBankName) ? VietnameseBanks.NameOf(bankBin) : rawBankName;
        var err = this.GetTradeCreditEngine().RegisterVerifiedBankOnce(
            login,
            bankBin,
            bankName,
            ReadString(json, "bankAccountNumber"),
            ReadString(json, "bankAccountName"),
            DateTime.UtcNow);
        if (err != "Ok")
        {
            var (en, vi) = TranslateError(err, cfg);
            await this.SendStateAsync(player, true, en, vi, true).ConfigureAwait(false);
            return;
        }

        ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
        {
            Id = $"esc-tcbank-{Guid.NewGuid():N}",
            TimestampUtc = DateTime.UtcNow,
            Kind = ActivityKind.Administration,
            Account = login,
            Character = player.SelectedCharacter?.Name ?? string.Empty,
            Details = $"Registered verified Trade Credit payout bank ({bankName}).",
        });

        await this.SendStateAsync(player, true, "Verified payout bank saved and locked.", "Đã lưu và khóa tài khoản ngân hàng rút tiền.").ConfigureAwait(false);
    }

    private async ValueTask ConvertTradeCreditFromPlayerAsync(Player player, JsonElement? root)
    {
        if (root is not { } json || player.Account?.LoginName is not { Length: > 0 } login)
        {
            return;
        }

        var cfg = this.GetEngine().Configuration;
        if (!await this.VerifySecondPasswordAsync(player, cfg, ReadString(json, "pin")).ConfigureAwait(false))
        {
            return;
        }

        var units = Math.Max(0, ReadLong(json, "units"));
        var (err, coins) = this.GetTradeCreditEngine().ConvertToCoins(login, units, DateTime.UtcNow);
        if (err != "Ok")
        {
            var (en, vi) = TranslateError(err, cfg);
            await this.SendStateAsync(player, true, en, vi, true).ConfigureAwait(false);
            return;
        }

        ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
        {
            Id = $"esc-tccnv-{Guid.NewGuid():N}",
            TimestampUtc = DateTime.UtcNow,
            Kind = ActivityKind.Trade,
            Account = login,
            Character = player.SelectedCharacter?.Name ?? string.Empty,
            Details = $"Converted {units} Trade Credit unit(s) to {coins} WCoinC.",
        });

        await this.ClaimOwedAsync(player, silentWhenEmpty: true).ConfigureAwait(false);
        await this.SendStateAsync(player, true, $"Converted Trade Credit to {coins} WCoinC.", $"Đã đổi Tín dụng sang {coins} WCoinC.").ConfigureAwait(false);
    }

    private async ValueTask RequestCashOutFromPlayerAsync(Player player, JsonElement? root)
    {
        if (root is not { } json || player.Account?.LoginName is not { Length: > 0 } login)
        {
            return;
        }

        var cfg = this.GetEngine().Configuration;
        if (!await this.VerifySecondPasswordAsync(player, cfg, ReadString(json, "pin")).ConfigureAwait(false))
        {
            return;
        }

        var (err, req) = this.GetTradeCreditEngine().RequestCashOut(login, Math.Max(0, ReadLong(json, "units")), DateTime.UtcNow);
        if (err != "Ok" || req is null)
        {
            var (en, vi) = TranslateError(err, cfg);
            await this.SendStateAsync(player, true, en, vi, true).ConfigureAwait(false);
            return;
        }

        ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
        {
            Id = $"esc-tcreq-{Guid.NewGuid():N}",
            TimestampUtc = DateTime.UtcNow,
            Kind = ActivityKind.Trade,
            Account = login,
            Character = player.SelectedCharacter?.Name ?? string.Empty,
            Details = $"Requested Trade Credit cash-out {req.RequestId} ({req.GrossUnits} units -> {req.NetVnd:N0} VND net).",
        });

        await this.SendStateAsync(player, true, $"Cash-out {req.RequestId} queued for {req.NetVnd:N0} VND.", $"Đã gửi yêu cầu rút tiền {req.RequestId}: {req.NetVnd:N0} VNĐ.").ConfigureAwait(false);
    }

    internal async ValueTask AcceptContractFromPlayerAsync(Player player, JsonElement? root)
    {
        if (root is not { } json
            || player.IsTemplatePlayer
            || player.Account?.IsBot == true
            || player.Account?.LoginName is not { Length: > 0 } login
            || player.SelectedCharacter?.Name is not { Length: > 0 } charName)
        {
            return;
        }

        var contractId = ReadString(json, "contractId");
        var pin = ReadString(json, "pin");
        var confirmHighValue = ReadBool(json, "confirmHighValue");
        var engine = this.GetEngine();
        var cfg = engine.Configuration;
        var now = DateTime.UtcNow;

        if (TestModeSpeedController.Default.HasUsedSpeedUp(login))
        {
            await this.SendStateAsync(player, true, "A test account can't use escrow after the speed-up was used on this server.", "Tài khoản thử không thể dùng ký gửi sau khi server này đã dùng tăng tốc.", true).ConfigureAwait(false);
            return;
        }

        if (!EscrowEngine.MeetsAccountAgeRequirement(cfg, player.Account.RegistrationDate, now))
        {
            await this.SendStateAsync(player, true, $"Accounts must be at least {cfg.MinAccountAgeDays} day(s) old to use escrow.", $"Tài khoản phải đủ {cfg.MinAccountAgeDays} ngày tuổi mới được ký gửi.", true).ConfigureAwait(false);
            return;
        }

        if (!await this.VerifySecondPasswordAsync(player, cfg, pin).ConfigureAwait(false))
        {
            return;
        }

        EscrowContract? completed = null;
        string err = "InvalidRequest";

        var rawClientRequestId = ReadString(json, "clientRequestId");
        if (!IsValidClientRequestId(rawClientRequestId))
        {
            await this.SendStateAsync(player, true, "Invalid request id.", "Mã yêu cầu không hợp lệ.", true).ConfigureAwait(false);
            return;
        }

        var trimmedRequestId = rawClientRequestId.Trim();

        // One operation id per accept attempt (a retry of the same request keeps it through clientRequestId). An id made from
        // the contract and the buyer alone came back as "already committed" on the next attempt after a rolled-back one, so
        // that attempt accepted the contract without taking the payment.
        var attemptScope = AcceptAttemptScope(contractId, login, trimmedRequestId);

        // A payment whose outcome wasn't known when it was taken decides first, so nothing is paid twice.
        await this.SettlePaymentsAsync(player).ConfigureAwait(false);

        var payments = new EscrowPayments(engine.Store);
        var isRefunded = false;
        var attemptId = PayoutClaims.Begin();
        var gate = AcceptGates.GetOrAdd(contractId, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var targetContract = engine.Store.Read(d => d.Contracts.FirstOrDefault(c => string.Equals(c.ContractId, contractId, StringComparison.OrdinalIgnoreCase)));
            if (targetContract is null)
            {
                await this.SendStateAsync(player, true, "Contract not found.", "Không tìm thấy hợp đồng.", true).ConfigureAwait(false);
                return;
            }

            if (targetContract.Status == EscrowContractStatus.Completed
                && trimmedRequestId.Length > 0
                && string.Equals(targetContract.CompletedAttemptScope, attemptScope, StringComparison.Ordinal)
                && string.Equals(targetContract.AcceptedByLogin, login, StringComparison.OrdinalIgnoreCase))
            {
                err = "ReplayCompleted";
                completed = targetContract;
            }
            else if (targetContract.BuyerTotalDebit > int.MaxValue)
            {
                err = "PaymentFailed";
                completed = null;
            }
            else if (targetContract.FrozenByAdmin
                || targetContract.Status != EscrowContractStatus.Open
                || now >= targetContract.ExpiresAtUtc
                || string.Equals(targetContract.SellerLogin, login, StringComparison.OrdinalIgnoreCase)
                || (!string.IsNullOrWhiteSpace(targetContract.TargetBuyer)
                    && !string.Equals(targetContract.TargetBuyer, login, StringComparison.OrdinalIgnoreCase)
                    && !string.Equals(targetContract.TargetBuyer, charName, StringComparison.OrdinalIgnoreCase)))
            {
                // Fail fast before debiting PostgreSQL Jewel Bank on closed/wrong-party pre-checks.
                (err, completed) = engine.AcceptContractAtomic(
                    login,
                    charName,
                    contractId,
                    confirmHighValue,
                    now,
                    _ => false,
                    attemptScope);
            }
            else if (await AnyHeldItemBoundAsync(player, targetContract.Items).ConfigureAwait(false))
            {
                // K3: an item bound since it was put in escrow is not sold: checked after the party, frozen and target
                // buyer checks and before any payment. The contract is cancelled and the goods go back to the seller.
                engine.CancelContract(targetContract.SellerLogin, contractId, isAdmin: true, "An item is bound", now);
                foreach (var snap in targetContract.Items)
                {
                    TraceEscrowSnapshotMove(snap, login, charName, targetContract.SellerLogin, targetContract.SellerCharacter, $"Cancelled escrow {contractId}: held item became bound");
                }

                player.Logger.LogWarning("Escrow: contract {ContractId} holds an item bound since it was created; it is cancelled and returned to {Seller}.", contractId, targetContract.SellerLogin);
                await this.SendStateAsync(player, true, "An item of this contract is bound now and can't be sold; the contract was cancelled.", "Vật phẩm trong hợp đồng này đã bị khóa nên không bán được; hợp đồng đã bị hủy.", true).ConfigureAwait(false);
                return;
            }
            else if (targetContract.PriceCurrency is EscrowCurrency.Zen or EscrowCurrency.WCoinC or EscrowCurrency.WCoinP or EscrowCurrency.GoblinPoints)
            {
                // The rules are checked first, so that usually nothing is taken for a contract which can't be completed.
                (err, completed) = engine.AcceptContractAtomic(login, charName, contractId, confirmHighValue, now, _ => false, attemptScope);
                if (err == "PaymentFailed" && payments.TryBegin(CreatePendingPayment(targetContract, login, charName, attemptScope, attemptId, now)))
                {
                    // The contract is completed after the payment is saved in the database, and not before.
                    switch (await this.TakePaymentAsync(player, targetContract, attemptScope).ConfigureAwait(false))
                    {
                        case EscrowPaymentResult.Paid:
                            (err, completed) = engine.AcceptContractAtomic(login, charName, contractId, confirmHighValue, now, _ => true, attemptScope);
                            isRefunded = err != "Ok" && payments.Refund(attemptScope, now);
                            break;
                        case EscrowPaymentResult.NotPaid:
                            payments.Drop(attemptScope);
                            break;
                        default:
                            err = "PaymentUnknown";
                            break;
                    }
                }
            }
            else if (targetContract.PriceCurrency is >= EscrowCurrency.JewelBless and <= EscrowCurrency.JewelLife)
            {
                // The payload keeps the currency name; the bank is debited under its jewel key.
                var jk = targetContract.PriceCurrency.ToString();
                var bankKey = EscrowJewelKeys.ToBankKey(targetContract.PriceCurrency, BankConfiguration(player)) ?? targetContract.PriceCurrency.ToString();
                var debitAmount = (int)Math.Min(int.MaxValue, targetContract.BuyerTotalDebit);
                var acceptStatus = payments.TryBegin(CreatePendingPayment(targetContract, login, charName, attemptScope, attemptId, now))
                    ? await TryAdjustJewelBankAsync(
                        player,
                        PaymentOperationId(attemptScope),
                        "escrow-accept",
                        $"accept:{contractId}:{jk}:{debitAmount}",
                        [new JewelBankDelta(bankKey, -debitAmount, int.MaxValue)]).ConfigureAwait(false)
                    : AssetCommitStatus.Refused;
                var rollbackId = DeterministicOperationId($"escrow:accept-rollback:{attemptScope}");
                if (acceptStatus is not (AssetCommitStatus.Committed or AssetCommitStatus.AlreadyCommitted))
                {
                    if (acceptStatus == AssetCommitStatus.Refused)
                    {
                        payments.Drop(attemptScope);
                    }
                    else
                    {
                        player.Logger.LogError("Escrow accept Jewel Bank debit returned {Status} for {ContractId} ({Login}).", acceptStatus, contractId, login);
                    }

                    err = acceptStatus == AssetCommitStatus.Refused ? "PaymentFailed" : "TransactionUnknown";
                    completed = null;
                }
                else if (acceptStatus == AssetCommitStatus.AlreadyCommitted
                    && await player.PersistenceContext.GetAssetOperationAsync(rollbackId).ConfigureAwait(false) is not null)
                {
                    payments.Drop(attemptScope);
                    err = "PaymentFailed";
                    completed = null;
                }
                else
                {
                    (err, completed) = engine.AcceptContractAtomic(
                        login,
                        charName,
                        contractId,
                        confirmHighValue,
                        now,
                        _ => true,
                        attemptScope);
                    if (err == "ReplayCompleted" && completed is not null)
                    {
                        // Replay of an already-completed request: keep both the payment and the contract intact.
                    }
                    else if (err != "Ok" || completed is null)
                    {
                        var rollbackStatus = await TryAdjustJewelBankAsync(
                            player,
                            rollbackId,
                            "escrow-accept-rollback",
                            $"rollback:{contractId}:{jk}:{debitAmount}",
                            [new JewelBankDelta(bankKey, debitAmount, int.MaxValue)]).ConfigureAwait(false);
                        if (rollbackStatus is AssetCommitStatus.Committed or AssetCommitStatus.AlreadyCommitted)
                        {
                            payments.Drop(attemptScope);
                        }
                        else
                        {
                            player.Logger.LogError("Escrow accept rollback failed ({Status}) for {ContractId} ({Login}).", rollbackStatus, contractId, login);
                        }
                    }
                }
            }
            else if (targetContract.PriceCurrency == EscrowCurrency.TradeCredit)
            {
                (err, completed) = this.GetTradeCreditEngine().AcceptTradeCreditEscrow(
                    login,
                    charName,
                    contractId,
                    confirmHighValue,
                    now,
                    attemptScope);
            }
        }
        finally
        {
            PayoutClaims.End(attemptId);
            gate.Release();
        }

        if (isRefunded)
        {
            await this.ClaimOwedAsync(player, silentWhenEmpty: true).ConfigureAwait(false);
        }

        if (err == "ReplayCompleted" && completed is not null)
        {
            await this.ClaimOwedAsync(player, silentWhenEmpty: true).ConfigureAwait(false);
            await this.SendStateAsync(player, true, $"Contract {completed.ContractId} completed!", $"Đã hoàn tất hợp đồng {completed.ContractId}!").ConfigureAwait(false);
            return;
        }

        if (err == "ItemBound")
        {
            // K3: bound between the check and the accept: nothing was debited (or the jewel debit was rolled back).
            var boundContract = engine.Store.Read(d => d.Contracts.FirstOrDefault(c => string.Equals(c.ContractId, contractId, StringComparison.OrdinalIgnoreCase)));
            engine.CancelContract(boundContract?.SellerLogin ?? string.Empty, contractId, isAdmin: true, "An item is bound", now);
            if (boundContract is not null)
            {
                foreach (var snap in boundContract.Items)
                {
                    TraceEscrowSnapshotMove(snap, login, charName, boundContract.SellerLogin, boundContract.SellerCharacter, $"Cancelled escrow {contractId}: held item became bound");
                }
            }

            player.Logger.LogWarning("Escrow: contract {ContractId} holds an item bound since it was created; it is cancelled.", contractId);
            await this.SendStateAsync(player, true, "An item of this contract is bound now and can't be sold; the contract was cancelled.", "Vật phẩm trong hợp đồng này đã bị khóa nên không bán được; hợp đồng đã bị hủy.", true).ConfigureAwait(false);
            return;
        }

        if (err != "Ok" || completed is null)
        {
            var (en, vi) = err switch
            {
                "PaymentFailed" => ("Insufficient balance to accept this contract.", "Không đủ số dư để nhận hợp đồng này."),
                "PaymentUnknown" => ("Unable to verify the payment; it is settled at your next login.", "Không thể xác minh thanh toán; hệ thống sẽ tự xử lý khi bạn đăng nhập lại."),
                "TransactionUnknown" => ("Unable to verify Jewel Bank transaction; please retry or contact an administrator.", "Không thể xác minh giao dịch Ngân Hàng Ngọc; vui lòng thử lại hoặc liên hệ quản trị viên."),
                _ => TranslateError(err, cfg),
            };
            await this.SendStateAsync(player, true, en, vi, true).ConfigureAwait(false);
            return;
        }

        await this.PaySellerCoinsAsync(player.GameContext, player.Logger, completed).ConfigureAwait(false);
        RecordCompleted(completed, login, charName, now);

        await this.ClaimOwedAsync(player, silentWhenEmpty: true).ConfigureAwait(false);
        await this.SendStateAsync(player, true, $"Contract {completed.ContractId} completed!", $"Đã hoàn tất hợp đồng {completed.ContractId}!").ConfigureAwait(false);
    }

    private static EscrowPendingPayment CreatePendingPayment(EscrowContract contract, string login, string charName, string scope, string attemptId, DateTime now) => new()
    {
        Scope = scope,
        ContractId = contract.ContractId,
        BuyerLogin = login,
        BuyerCharacter = charName,
        Currency = contract.PriceCurrency,
        Amount = contract.BuyerTotalDebit,
        CreatedAtUtc = now,
        AttemptId = attemptId,
    };

    private static void RecordCompleted(EscrowContract completed, string login, string charName, DateTime now)
    {
        ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
        {
            Id = $"esc-ok-{Guid.NewGuid():N}",
            TimestampUtc = now,
            Kind = ActivityKind.Trade,
            Account = login,
            Character = charName,
            PartnerAccount = completed.SellerLogin,
            PartnerCharacter = completed.SellerCharacter,
            ItemSummary = string.Join(", ", completed.Items.Select(x => x.NameEn)),
            Details = $"Completed escrow {completed.ContractId}: paid {completed.BuyerTotalDebit} {completed.PriceCurrency} (fee {completed.FeeAmount})",
        });
    }

    private static Guid PaymentOperationId(string scope) => DeterministicOperationId($"escrow:accept:{scope}");

    private static string CoinPaymentReference(string scope) => $"escrow-pay:{PaymentOperationId(scope):N}";

    /// <summary>Reads with a context of its own whether a payment is saved in the database.</summary>
    /// <param name="player">The buyer.</param>
    /// <param name="currency">The currency.</param>
    /// <param name="scope">The scope of the attempt.</param>
    /// <returns>Whether it is; <c>null</c>, if the database couldn't tell.</returns>
    private static async ValueTask<bool?> IsPaymentSavedAsync(Player player, EscrowCurrency currency, string scope)
    {
        if (currency is EscrowCurrency.WCoinC or EscrowCurrency.WCoinP or EscrowCurrency.GoblinPoints)
        {
            try
            {
                using var check = player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration);
                return await check.GetCashShopCoinGrantByReferenceAsync(CoinPaymentReference(scope)).ConfigureAwait(false) is not null;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                player.Logger.LogWarning(ex, "Escrow: the receipt of a payment of {Player} couldn't be read.", player.Name);
                return null;
            }
        }

        var (isRead, receipt) = await AssetOperationCommitter.TryReadReceiptAsync(player, PaymentOperationId(scope)).ConfigureAwait(false);
        if (!isRead || receipt is null)
        {
            return isRead ? false : null;
        }

        // Jewels which went back at once have a receipt for that, too.
        (isRead, receipt) = await AssetOperationCommitter.TryReadReceiptAsync(player, DeterministicOperationId($"escrow:accept-rollback:{scope}")).ConfigureAwait(false);
        return isRead ? receipt is null : null;
    }

    /// <summary>
    /// Takes the Zen or coins for a contract and saves them with a receipt in the same transaction. The receipt follows
    /// from the attempt, so a repeated request doesn't pay again.
    /// </summary>
    /// <param name="player">The buyer.</param>
    /// <param name="contract">The contract.</param>
    /// <param name="scope">The scope of the attempt.</param>
    /// <returns>What became of the payment.</returns>
    private ValueTask<EscrowPaymentResult> TakePaymentAsync(Player player, EscrowContract contract, string scope)
        => player.RunPersistenceExclusiveAsync(async () =>
        {
            if (contract.BuyerTotalDebit is < 0 or > int.MaxValue || player.Account is not { } account)
            {
                return EscrowPaymentResult.NotPaid;
            }

            if (contract.BuyerTotalDebit == 0)
            {
                return EscrowPaymentResult.Paid;
            }

            switch (await IsPaymentSavedAsync(player, contract.PriceCurrency, scope).ConfigureAwait(false))
            {
                case null:
                    return EscrowPaymentResult.Unknown;
                case true:
                    return EscrowPaymentResult.Paid;
                default:
                    break;
            }

            var amount = (int)contract.BuyerTotalDebit;
            var accountId = account.GetId();
            if (player.SavesDisabled || AssetOperationCommitter.IsUncertain(accountId, player.Logger))
            {
                return EscrowPaymentResult.NotPaid;
            }

            var isZen = contract.PriceCurrency == EscrowCurrency.Zen;
            var payload = $"accept:{contract.ContractId}:{contract.PriceCurrency}:{amount}";
            var request = new AssetOperationRequest(
                PaymentOperationId(scope),
                accountId,
                isZen ? "escrow-accept-zen" : "escrow-accept-coins",
                AssetOperationCommitter.PayloadHash(payload),
                "escrow",
                payload,
                []);
            return isZen
                ? await this.TakeZenAsync(player, amount, request).ConfigureAwait(false)
                : await TakeCoinsAsync(player, contract, amount, scope, request).ConfigureAwait(false);
        });

    private async ValueTask<EscrowPaymentResult> TakeZenAsync(Player player, int amount, AssetOperationRequest request)
    {
        if (!player.TryRemoveMoney(amount))
        {
            return EscrowPaymentResult.NotPaid;
        }

        var status = this.CommitForTests is { } commit
            ? await commit(player, request).ConfigureAwait(false)
            : await AssetOperationCommitter.CommitAsync(player, request).ConfigureAwait(false);
        if (status is null && this.CommitForTests is not null)
        {
            AssetOperationCommitter.MarkOutcomeLost(player, request);
        }

        if (status is not (null or AssetCommitStatus.Committed))
        {
            // Not saved now: refused, or saved before by the same attempt.
            player.TryAddMoney(amount);
        }

        await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
        return status switch
        {
            AssetCommitStatus.Committed or AssetCommitStatus.AlreadyCommitted => EscrowPaymentResult.Paid,
            null => EscrowPaymentResult.Unknown,
            _ => EscrowPaymentResult.NotPaid,
        };
    }

    private static async ValueTask<EscrowPaymentResult> TakeCoinsAsync(Player player, EscrowContract contract, int amount, string scope, AssetOperationRequest request)
    {
        var coinType = MapCoinType(contract.PriceCurrency);
        if (!TryDebitAccountCoins(player, coinType, amount, out var receipt, contract.SellerCharacter))
        {
            return EscrowPaymentResult.NotPaid;
        }

        if (receipt is not null)
        {
            receipt.Reference = CoinPaymentReference(scope);
        }

        var isSaved = false;
        try
        {
            isSaved = await player.SaveProgressAsync().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            player.Logger.LogWarning(ex, "Escrow: the save of the payment for {ContractId} of {Player} failed; reading its receipt.", contract.ContractId, player.Name);
        }

        if (isSaved)
        {
            return EscrowPaymentResult.Paid;
        }

        if (player.SavesDisabled)
        {
            return EscrowPaymentResult.Unknown;
        }

        switch (await IsPaymentSavedAsync(player, contract.PriceCurrency, scope).ConfigureAwait(false))
        {
            case true:
                // Only the answer was lost. The next login loads what was saved.
                player.DisconnectWithoutSave(request.AccountId, request.OperationId);
                return EscrowPaymentResult.Paid;
            case null:
                AssetOperationCommitter.MarkOutcomeLost(player, request);
                return EscrowPaymentResult.Unknown;
            default:
                await RefundAccountCoinsAsync(player, coinType, amount, receipt, contract.SellerCharacter).ConfigureAwait(false);
                return EscrowPaymentResult.NotPaid;
        }
    }

    /// <summary>
    /// Settles the payments of a buyer whose attempt stopped before the contract was completed: a saved one completes the
    /// contract, or goes back to the buyer when that isn't possible anymore; one which isn't saved is forgotten.
    /// </summary>
    /// <param name="player">The buyer.</param>
    private async ValueTask SettlePaymentsAsync(Player player)
    {
        if (player.Account?.LoginName is not { Length: > 0 } login || player.SavesDisabled)
        {
            return;
        }

        var engine = this.GetEngine();
        var payments = new EscrowPayments(engine.Store);
        foreach (var payment in payments.PeekUnsettled(login))
        {
            EscrowContract? completed = null;
            var now = DateTime.UtcNow;
            var gate = AcceptGates.GetOrAdd(payment.ContractId, static _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (payments.PeekUnsettled(login).All(p => p.Scope != payment.Scope))
                {
                    continue;
                }

                var isSaved = await IsPaymentSavedAsync(player, payment.Currency, payment.Scope).ConfigureAwait(false);
                if (isSaved is null || (isSaved == false && now - payment.CreatedAtUtc < UnsavedPaymentWait))
                {
                    // Unreadable, or the database could still be writing it.
                    continue;
                }

                if (isSaved == false)
                {
                    payments.Drop(payment.Scope);
                    continue;
                }

                (var error, completed) = engine.AcceptContractAtomic(login, payment.BuyerCharacter, payment.ContractId, true, now, _ => true, payment.Scope);
                if (error == "ReplayCompleted")
                {
                    payments.Drop(payment.Scope);
                    completed = null;
                }
                else if (error != "Ok")
                {
                    payments.Refund(payment.Scope, now);
                    player.Logger.LogWarning("Escrow: the payment of {Amount} {Currency} of {Login} for {ContractId} goes back, because the contract can't be completed ({Error}).", payment.Amount, payment.Currency, login, payment.ContractId, error);
                }
            }
            finally
            {
                gate.Release();
            }

            if (completed is not null)
            {
                player.Logger.LogWarning("Escrow: contract {ContractId} is completed with the payment which {Login} made before.", completed.ContractId, login);
                await this.PaySellerCoinsAsync(player.GameContext, player.Logger, completed).ConfigureAwait(false);
                RecordCompleted(completed, login, payment.BuyerCharacter, now);
            }
        }
    }

    /// <summary>Gives the seller the coins of a completed contract. When that fails, they keep waiting for the seller.</summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="logger">The logger.</param>
    /// <param name="contract">The completed contract.</param>
    private async ValueTask PaySellerCoinsAsync(IGameContext gameContext, ILogger logger, EscrowContract contract)
    {
        var engine = this.GetEngine();
        var reference = EscrowEngine.SellerCoinReference(contract.ContractId);
        if (engine.PeekOwedDeliveries(contract.SellerLogin).FirstOrDefault(d => d.CoinReference == reference) is not { } delivery)
        {
            return;
        }

        var claimId = PayoutClaims.Begin();
        try
        {
            if (!engine.BeginClaim(delivery.DeliveryId, claimId))
            {
                return;
            }

            var grant = DeliveryCoinGrant(contract.SellerLogin, delivery);
            MissionCoinGranter.Owe(grant, GrantedBy, logger);

            var outcome = GiveOutcome.NotGiven;
            try
            {
                var result = await this.GrantCoinsOfDeliveryAsync(gameContext, grant).ConfigureAwait(false);
                if (result is CoinGrantResult.Granted or CoinGrantResult.AlreadyGranted)
                {
                    UnpaidCoinGrantStore.Current.Remove(grant.Reference);
                    outcome = GiveOutcome.Given;
                }
                else
                {
                    if (result == CoinGrantResult.NoAccount)
                    {
                        UnpaidCoinGrantStore.Current.KeepWithoutAccount(grant.Reference, DateTime.UtcNow);
                    }

                    logger.LogError("Escrow: the payout of {ContractId} to {Seller} wasn't written ({Result}); it keeps waiting.", contract.ContractId, contract.SellerLogin, result);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Escrow: the payout of {ContractId} to {Seller} failed; it keeps waiting.", contract.ContractId, contract.SellerLogin);
            }
            finally
            {
                // Its reference makes the coins count once, so another try is always safe.
                engine.EndClaim(delivery.DeliveryId, claimId, outcome);
            }
        }
        finally
        {
            PayoutClaims.End(claimId);
        }
    }

    private static CoinGrant DeliveryCoinGrant(string login, EscrowOwedDelivery delivery)
    {
        var reference = delivery.CoinReference.Length > 0 ? delivery.CoinReference : $"escrow-owed:{delivery.DeliveryId}";
        return new CoinGrant(login, MapCoinType(delivery.CoinCurrency), (int)Math.Min(int.MaxValue, delivery.Coins), delivery.ReasonEn, reference);
    }

    private ValueTask<CoinGrantResult> GrantCoinsOfDeliveryAsync(IGameContext gameContext, string login, EscrowOwedDelivery delivery)
        => this.GrantCoinsOfDeliveryAsync(gameContext, DeliveryCoinGrant(login, delivery));

    private ValueTask<CoinGrantResult> GrantCoinsOfDeliveryAsync(IGameContext gameContext, CoinGrant grant)
        => this.CoinGrantForTests is { } grantHook
            ? grantHook(grant)
            : MissionCoinGranter.GrantOnceAsync(gameContext, grant, GrantedBy);

    private async ValueTask CancelContractFromPlayerAsync(Player player, JsonElement? root)
    {
        if (root is not { } json || player.Account?.LoginName is not { Length: > 0 } login)
        {
            return;
        }

        var contractId = ReadString(json, "contractId");
        var engine = this.GetEngine();
        var (err, cancelled) = engine.CancelContract(login, contractId, isAdmin: false, "Seller cancelled", DateTime.UtcNow);
        if (err != "Ok" || cancelled is null)
        {
            var (en, vi) = TranslateError(err, engine.Configuration);
            await this.SendStateAsync(player, true, en, vi, true).ConfigureAwait(false);
            return;
        }

        ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
        {
            Id = $"esc-can-{Guid.NewGuid():N}",
            TimestampUtc = DateTime.UtcNow,
            Kind = ActivityKind.Trade,
            Account = login,
            Character = player.SelectedCharacter?.Name ?? string.Empty,
            Details = $"Cancelled escrow {cancelled.ContractId}; returned goods to owed rewards.",
        });

        await this.ClaimOwedAsync(player, silentWhenEmpty: true).ConfigureAwait(false);
        await this.SendStateAsync(player, true, $"Cancelled {cancelled.ContractId}; escrowed goods returned.", $"Đã hủy hợp đồng {cancelled.ContractId}; vật phẩm đã hoàn về.").ConfigureAwait(false);
    }

    private static bool CanMutateEscrowState(Player player) =>
        player.PlayerState.CurrentState == PlayerState.EnteredWorld
        && player.BackupInventory is null
        && !player.IsTemplatePlayer
        && player.Account?.IsBot != true
        && player.IsAlive
        && player.DuelRoom is null;

    internal async ValueTask ClaimOwedAsync(Player player, bool silentWhenEmpty)
    {
        if (player.Account?.LoginName is not { Length: > 0 } login)
        {
            return;
        }

        if (!CanMutateEscrowState(player))
        {
            if (!silentWhenEmpty)
            {
                await this.SendStateAsync(
                    player,
                    requested: true,
                    noticeEn: "Finish trading, NPC dialog, chaos mix, or duel before claiming Escrow items.",
                    noticeVi: "Vui lòng đóng giao dịch, NPC, xoay đồ hoặc đấu trường trước khi nhận vật phẩm Ký gửi.",
                    isError: true).ConfigureAwait(false);
            }

            return;
        }

        await this.SettlePaymentsAsync(player).ConfigureAwait(false);
        var engine = this.GetEngine();
        var deliveries = engine.PeekOwedDeliveries(login);
        if (deliveries.Count == 0)
        {
            if (!silentWhenEmpty)
            {
                await this.SendStateAsync(player, true, "No pending escrow deliveries.", "Không có vật phẩm ký gửi nào chờ nhận.").ConfigureAwait(false);
            }

            return;
        }

        var cfg = engine.Configuration;
        var deliveredCount = 0;
        var frozenSales = 0;
        var claimId = PayoutClaims.Begin();
        try
        {
            var stopClaims = false;
            foreach (var delivery in deliveries)
            {
                // SF-4 (round 9): after an unknown outcome no more is given in this claim (a lost answer disconnects the
                // player without a save; the next claim, after a fresh login, settles it by the receipts).
                if (stopClaims || player.SavesDisabled)
                {
                    break;
                }

                // SF-A: a seller payout (only Zen or jewels) left marked by a claim which stopped is settled by its receipts:
                // written means it was given. Any other delivery (items or coins) runs its claim again; each part is given
                // once (items by their storage, Zen and legacy items and jewels by their receipts, coins by their reference).
                if (delivery.ClaimId.Length > 0 && !PayoutClaims.IsRunning(delivery.ClaimId)
                    && delivery.Items.Count == 0 && delivery.Coins == 0 && (delivery.Zen > 0 || delivery.Jewels.Count > 0))
                {
                    var keys = new List<string>();
                    if (delivery.Zen > 0)
                    {
                        keys.Add($"escrow:claim-goods:{delivery.DeliveryId}");
                    }

                    if (delivery.Jewels.Count > 0)
                    {
                        keys.Add($"escrow:refund:claim:{delivery.DeliveryId}");
                    }

                    var receipt = await HasAllReceiptsAsync(player, [.. keys]).ConfigureAwait(false);
                    if (receipt is null)
                    {
                        continue;
                    }

                    if (receipt == true)
                    {
                        engine.RecordStaleClaimGiven(delivery.DeliveryId, delivery.ClaimId);
                        player.Logger.LogWarning("Escrow: delivery {DeliveryId} was given by a claim which stopped before it ended (its receipt is written); it is closed.", delivery.DeliveryId);
                        continue;
                    }
                }

                // MF-C: marked before anything is given, so a buyer's claim meanwhile sees a seller payout as claimed; the mark
                // ends with the delivery taken out (given), put back unmarked (certainly not given; or frozen, when its sale
                // was frozen meanwhile), or kept (MF-D: the outcome isn't known, part of it was given, or an error came; a
                // later claim settles it).
                if (!engine.BeginClaim(delivery.DeliveryId, claimId))
                {
                    continue;
                }

                var outcome = GiveOutcome.Unknown;
                var anyGiven = false;
                try
                {
                    // K3 (round 8): the goods of a paid sale with an item bound now and still held in escrow are not given at
                    // all; the sale is frozen for an admin and nothing is refunded or undone automatically. Items already
                    // given (they left their storage) don't count, whatever happened to them since.
                    var paidSale = delivery.Items.Count > 0 && engine.IsPaidSaleDelivery(delivery);
                    var legacyHeld = paidSale && delivery.Items.Any(i => i.StorageId == Guid.Empty) && await LegacyItemsStillHeldAsync(player, delivery).ConfigureAwait(false);
                    if (paidSale && await AnyStillHeldBoundAsync(player, delivery.Items, legacyHeld).ConfigureAwait(false))
                    {
                        var allHeld = true;
                        foreach (var item in engine.GetContractItems(delivery.ContractId))
                        {
                            // An item with no storage id (recorded before the held storage) is made at the give, so it is
                            // still "held" while its delivery waits.
                            allHeld &= item.StorageId == Guid.Empty ? legacyHeld : (await HeldItems.ReadHeldAsync(player.PersistenceContext, item.StorageId).ConfigureAwait(false)).Held;
                        }

                        var stillHeld = new List<EscrowItemSnapshot>();
                        foreach (var item in delivery.Items)
                        {
                            if (item.StorageId == Guid.Empty ? legacyHeld : (await HeldItems.ReadHeldAsync(player.PersistenceContext, item.StorageId).ConfigureAwait(false)).Held)
                            {
                                stillHeld.Add(item);
                            }
                        }

                        if (engine.ResolveBoundSale(delivery.DeliveryId, stillHeld, allHeld, DateTime.UtcNow) is { } frozen)
                        {
                            foreach (var snap in stillHeld)
                            {
                                TraceEscrowSnapshotMove(snap, login, player.SelectedCharacter?.Name, frozen.SellerLogin, null, $"Seized/frozen paid escrow {delivery.ContractId}: bound item held for admin ({frozen.ReasonCode})");
                            }

                            player.Logger.LogError(
                                "Escrow: contract {ContractId} was paid ({Amount} {Currency}) by {Buyer} to {Seller} but an item is bound ({Reason}); nothing is refunded, the goods and the seller's unclaimed payout are frozen for an admin.",
                                frozen.ContractId,
                                frozen.Amount,
                                frozen.Currency,
                                frozen.BuyerLogin,
                                frozen.SellerLogin,
                                frozen.ReasonCode);
                            frozenSales++;
                        }

                        outcome = GiveOutcome.NotGiven;
                        continue;
                    }

                    // Credit goods FIRST; only remove the owed delivery after all credits succeed.
                    var heldLeft = new List<EscrowItemSnapshot>();
                    var boundBack = new List<EscrowItemSnapshot>();
                    var givenTraceItems = new List<(Item? Item, EscrowItemSnapshot Snap)>();
                    foreach (var snap in delivery.Items.Where(i => i.StorageId != Guid.Empty))
                    {
                        var (given, resolvedItem) = await HeldItems.GiveWithItemAsync(player, snap.StorageId, snap.HeldByAccountId).ConfigureAwait(false);
                        if (given == HeldItems.GiveResult.Given)
                        {
                            anyGiven = true;
                            givenTraceItems.Add((resolvedItem, snap));
                        }
                        else if (given == HeldItems.GiveResult.Gone)
                        {
                            player.Logger.LogWarning("Escrow: the held item {Name} of delivery {DeliveryId} (storage {StorageId}) was given before.", snap.NameEn, delivery.DeliveryId, snap.StorageId);
                        }
                        else if (given == HeldItems.GiveResult.Bound)
                        {
                            boundBack.Add(snap);
                            TraceEscrowItemMove(resolvedItem, snap, player.Account?.LoginName, player.SelectedCharacter?.Name, string.IsNullOrEmpty(snap.HeldByLogin) ? null : snap.HeldByLogin, null, $"Seized/blocked bound item from escrow {delivery.ContractId}");
                        }
                        else
                        {
                            heldLeft.Add(snap);
                        }
                    }

                    foreach (var (givenItem, givenSnap) in givenTraceItems)
                    {
                        var fromLogin = string.IsNullOrEmpty(givenSnap.HeldByLogin) ? null : givenSnap.HeldByLogin;
                        TraceEscrowItemMove(givenItem, givenSnap, fromLogin, null, player.Account?.LoginName, player.SelectedCharacter?.Name, $"Delivered from escrow contract {delivery.ContractId} ({delivery.ReasonEn})");
                    }

                    // K3: an item of a paid sale bound between the check above and its give: the sale is frozen for an admin with
                    // what is left of the goods (the items given stay given); nothing is refunded.
                    if (boundBack.Count > 0 && paidSale)
                    {
                        var given = delivery.Items.Where(i => i.StorageId != Guid.Empty && !heldLeft.Contains(i) && !boundBack.Contains(i)).Select(i => i.StorageId).ToHashSet();
                        if (engine.FreezeBoundSale(delivery.DeliveryId, delivery.Items.Where(i => !given.Contains(i.StorageId)).ToList(), "BoundDuringClaim", DateTime.UtcNow))
                        {
                            foreach (var snap in boundBack)
                            {
                                TraceEscrowSnapshotMove(snap, player.Account?.LoginName, player.SelectedCharacter?.Name, string.IsNullOrEmpty(snap.HeldByLogin) ? null : snap.HeldByLogin, null, $"Frozen paid escrow {delivery.ContractId}: bound item encountered during claim");
                            }

                            player.Logger.LogError("Escrow: an item of paid contract {ContractId} was bound while its goods were given; the rest of the goods and the seller's unclaimed payout are frozen for an admin, nothing is refunded.", delivery.ContractId);
                            frozenSales++;
                        }

                        outcome = GiveOutcome.NotGiven;
                        continue;
                    }

                    // K3: an item bound while held goes back to the account which held it (or, with none recorded, is set aside
                    // for an admin); the rest of this delivery (Zen, jewels, coins, other items) goes on and isn't held up by it.
                    if (boundBack.Count > 0)
                    {
                        engine.SetAsideBoundItems(delivery.DeliveryId, boundBack, DateTime.UtcNow);
                        foreach (var snap in boundBack)
                        {
                            TraceEscrowSnapshotMove(snap, player.Account?.LoginName, player.SelectedCharacter?.Name, string.IsNullOrEmpty(snap.HeldByLogin) ? null : snap.HeldByLogin, null, $"Set aside bound item from escrow {delivery.ContractId} for original holder/admin");
                        }

                        player.Logger.LogError("Escrow: {Count} bound item(s) of delivery {DeliveryId} (contract {ContractId}) were set aside, back to the account which held them or to the admin page.", boundBack.Count, delivery.DeliveryId, delivery.ContractId);
                    }

                    // MF-E: from here on, what is left is written back at once when a part isn't given, so the parts given
                    // leave the delivery and the next claim doesn't give them again.
                    var legacyItems = delivery.Items.Where(i => i.StorageId == Guid.Empty).ToList();
                    if (heldLeft.Count > 0)
                    {
                        engine.TrimClaimedDelivery(delivery.DeliveryId, claimId, [.. heldLeft, .. legacyItems], delivery.Zen, delivery.Jewels, delivery.Coins);
                        outcome = anyGiven ? GiveOutcome.Unknown : GiveOutcome.NotGiven;
                        continue;
                    }

                    var giftReward = new GiftCodes.GiftCodeOwedReward
                    {
                        Reference = delivery.DeliveryId,
                        CodeId = delivery.ContractId,
                        Code = delivery.ReasonEn,
                        Zen = (int)Math.Min(int.MaxValue, Math.Max(0L, delivery.Zen)),
                        Items = legacyItems.Select(snap => new GiftCodes.GiftCodeItem
                        {
                            Group = snap.Group,
                            Number = snap.Number,
                            Level = snap.Level,
                            Durability = snap.Durability,
                            Skill = snap.Skill,
                            Luck = snap.Luck,
                            OptionLevel = snap.OptionLevel,
                            ExcellentOptions = snap.ExcellentOptions,
                            Count = 1,
                        }).ToList(),
                    };

                    if (giftReward.Items.Count > 0 || giftReward.Zen > 0)
                    {
                        var goods = await GiveGoodsOnceAsync(player, $"escrow:claim-goods:{delivery.DeliveryId}", "escrow-claim", delivery.DeliveryId, giftReward, this.CommitForTests).ConfigureAwait(false);
                        if (goods != GiveOutcome.Given)
                        {
                            // The Zen and legacy items stay (their receipt decides at the next claim); the held items given leave.
                            engine.TrimClaimedDelivery(delivery.DeliveryId, claimId, legacyItems, delivery.Zen, delivery.Jewels, delivery.Coins);
                            outcome = anyGiven ? GiveOutcome.Unknown : goods;
                            continue;
                        }

                        anyGiven = true;
                    }

                    if (delivery.Jewels.Count > 0)
                    {
                        var jewelStatus = await RefundJewelsToBankAsync(player, $"claim:{delivery.DeliveryId}", delivery.Jewels, this.CommitForTests).ConfigureAwait(false);
                        if (jewelStatus is AssetCommitStatus.Conflict)
                        {
                            // Like the goods: a receipt of this delivery's jewels is written (by another claim), so they were given.
                            player.Logger.LogWarning("Escrow: the jewels of delivery {DeliveryId} have a receipt of another claim; they aren't given again.", delivery.DeliveryId);
                        }
                        else if (jewelStatus is not (AssetCommitStatus.Committed or AssetCommitStatus.AlreadyCommitted))
                        {
                            engine.TrimClaimedDelivery(delivery.DeliveryId, claimId, [], 0, delivery.Jewels, delivery.Coins);

                            // Certain only when nothing of this delivery was given and the jewel outcome is known.
                            outcome = jewelStatus is null || anyGiven ? GiveOutcome.Unknown : GiveOutcome.NotGiven;
                            continue;
                        }

                        anyGiven = true;
                    }

                    if (delivery.Coins > 0)
                    {
                        // SF-3: given now or before (by the reference) goes on; anything else keeps the coins waiting.
                        var coins = await this.GrantCoinsOfDeliveryAsync(player.GameContext, login, delivery).ConfigureAwait(false);
                        if (coins is not (CoinGrantResult.Granted or CoinGrantResult.AlreadyGranted))
                        {
                            player.Logger.LogError("Escrow: the {Coins} coins of delivery {DeliveryId} weren't given ({Result}); the delivery keeps waiting.", delivery.Coins, delivery.DeliveryId, coins);
                            engine.TrimClaimedDelivery(delivery.DeliveryId, claimId, [], 0, [], delivery.Coins);
                            outcome = anyGiven || coins == CoinGrantResult.Failed ? GiveOutcome.Unknown : GiveOutcome.NotGiven;
                            continue;
                        }
                    }

                    if (this.AfterGiveForTests is { } afterGive)
                    {
                        await afterGive(delivery).ConfigureAwait(false);
                    }

                    outcome = GiveOutcome.Given;
                    deliveredCount++;
                }
                finally
                {
                    engine.EndClaim(delivery.DeliveryId, claimId, outcome);
                    stopClaims = outcome == GiveOutcome.Unknown;
                }
            }
        }
        finally
        {
            PayoutClaims.End(claimId);
        }

        if (frozenSales > 0)
        {
            await this.SendStateAsync(player, true, "An item of an escrow sale is bound now and can't be given; the sale is held for an administrator, who will settle it.", "Vật phẩm trong một giao dịch ký gửi đã bị khóa nên không giao được; giao dịch được giữ lại để quản trị viên xử lý.").ConfigureAwait(false);
        }

        if (!silentWhenEmpty || deliveredCount > 0)
        {
            await this.SendStateAsync(
                player,
                !silentWhenEmpty,
                deliveredCount > 0 ? $"Delivered {deliveredCount} owed escrow package(s)." : "Bag or Zen full — free space and click Claim again.",
                deliveredCount > 0 ? $"Đã nhận {deliveredCount} gói hợp đồng ký gửi." : "Túi đồ hoặc Zen đầy — dọn chỗ trống và nhấn Nhận lại.").ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Gives the Zen and the items of an owed delivery once: the bag, the money and a receipt of the delivery (its id
    /// follows from the delivery) are saved in one transaction. A delivery whose receipt exists was given before (e.g.
    /// the claim was repeated, or a stop came before the delivery left the escrow store) and gives nothing again; a
    /// receipt which isn't written, or a receipt of another claim of the delivery written meanwhile, takes the goods back.
    /// Accounts without an id (tests) are given as before.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="deliveryId">The owed delivery.</param>
    /// <param name="goods">Its Zen and items.</param>
    /// <returns><c>true</c>, if the goods are given now or were given before; <c>false</c> if the delivery keeps waiting.</returns>
    internal static async ValueTask<bool> GiveClaimGoodsOnceAsync(Player player, string deliveryId, GiftCodes.GiftCodeOwedReward goods)
        => await GiveGoodsOnceAsync(player, $"escrow:claim-goods:{deliveryId}", "escrow-claim", deliveryId, goods).ConfigureAwait(false) == GiveOutcome.Given;

    /// <summary>
    /// Gives goods once per <paramref name="operationKey"/>: the bag, the money and a receipt are saved in one transaction,
    /// and a receipt written before means they were given (see <see cref="GiveClaimGoodsOnceAsync"/>). Used for escrow
    /// deliveries and (K3, MF-C) market Zen payouts.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="operationKey">The key of the receipt.</param>
    /// <param name="kind">The receipt's kind.</param>
    /// <param name="deliveryId">The delivery or payout, for the log.</param>
    /// <param name="goods">The Zen and items.</param>
    /// <returns>
    /// Given now or before; <see cref="GiveOutcome.NotGiven"/> only when it is certain nothing was saved;
    /// <see cref="GiveOutcome.Unknown"/> when the commit's outcome couldn't be read or the account's operations wait (MF-D).
    /// </returns>
    internal static async ValueTask<GiveOutcome> GiveGoodsOnceAsync(
        Player player,
        string operationKey,
        string kind,
        string deliveryId,
        GiftCodes.GiftCodeOwedReward goods,
        Func<Player, AssetOperationRequest, ValueTask<AssetCommitStatus?>>? commit = null)
    {
        var accountId = player.Account?.GetId() ?? Guid.Empty;
        if (accountId == Guid.Empty)
        {
            return await GiftCodes.GiftCodeRewards.GiveGoodsAsync(player, goods).ConfigureAwait(false) ? GiveOutcome.Given : GiveOutcome.NotGiven;
        }

        var operationId = DeterministicOperationId(operationKey);
        return await player.RunPersistenceExclusiveAsync(async () =>
        {
            // SF-4 (round 9): while an outcome of the account is unknown, its player is being disconnected without a save;
            // nothing is given (the commit would refuse it too).
            if (player.SavesDisabled || AssetOperationCommitter.IsUncertain(accountId, player.Logger))
            {
                return GiveOutcome.Unknown;
            }

            if (await player.PersistenceContext.GetAssetOperationAsync(operationId).ConfigureAwait(false) is not null)
            {
                player.Logger.LogWarning("Escrow: the goods of delivery {DeliveryId} were given before; they aren't given again.", deliveryId);
                return GiveOutcome.Given;
            }

            var itemsBefore = player.Inventory!.Items.ToHashSet();
            var moneyBefore = player.Money;
            if (!await GiftCodes.GiftCodeRewards.GiveGoodsAsync(player, goods).ConfigureAwait(false))
            {
                return GiveOutcome.NotGiven;
            }

            // The attempt is part of the payload: when the commit loses its answer, only this attempt's receipt counts as
            // written by this context; the receipt of a claim of another context (a second load of the character) is a
            // conflict, and the goods given here go back.
            var payload = $"{kind}|{deliveryId}|{goods.Zen}|{goods.Items.Sum(i => i.Count)}|{Guid.NewGuid():N}";
            var request = new AssetOperationRequest(operationId, accountId, kind, AssetOperationCommitter.PayloadHash(payload), "game", payload, []);
            var status = commit is not null
                ? await commit(player, request).ConfigureAwait(false)
                : await AssetOperationCommitter.CommitAsync(player, request).ConfigureAwait(false);
            var givenItems = player.Inventory.Items.Where(i => !itemsBefore.Contains(i)).ToList();
            var givenZen = Math.Max(0, player.Money - moneyBefore);
            if (status == AssetCommitStatus.Committed)
            {
                return GiveOutcome.Given;
            }

            if (status is null)
            {
                // SF-4 (round 9): the outcome is unknown. The player is disconnected without a save, so the goods in this
                // context can't be spent, moved or saved; the next login loads the character from the database, with the
                // goods when the commit went through and without them (the delivery still owed, guarded by its receipt)
                // when it didn't. CommitAsync marked it already; a replaced commit (tests) is marked here.
                if (commit is not null)
                {
                    AssetOperationCommitter.MarkOutcomeLost(player, request);
                }

                return GiveOutcome.Unknown;
            }

            // Not written, or given by another claim meanwhile: the goods leave the bag again.
            await TakeGoodsBackAsync(player, givenItems, givenZen).ConfigureAwait(false);

            player.Logger.LogWarning("Escrow: the goods of delivery {DeliveryId} weren't saved ({Status}); the delivery keeps waiting.", deliveryId, status);
            // A receipt of the same delivery (another claim gave it) lets the delivery leave the escrow store.
            return status is AssetCommitStatus.AlreadyCommitted or AssetCommitStatus.Conflict ? GiveOutcome.Given : GiveOutcome.NotGiven;
        }).ConfigureAwait(false);
    }

    /// <summary>Takes the goods of a give which wasn't written out of the bag again (they were never saved).</summary>
    private static async ValueTask TakeGoodsBackAsync(Player player, List<Item> givenItems, int givenZen)
    {
        foreach (var item in givenItems.Where(i => player.Inventory!.Items.Contains(i)))
        {
            await player.Inventory!.RemoveItemAsync(item).ConfigureAwait(false);
            await player.PersistenceContext.DeleteAsync(item).ConfigureAwait(false);

            await player.InvokeViewPlugInAsync<IItemRemovedPlugIn>(p => p.RemoveItemAsync(item.ItemSlot)).ConfigureAwait(false);
        }

        if (givenZen > 0)
        {
            var back = Math.Min(givenZen, player.Money);
            if (back < givenZen)
            {
                player.Logger.LogError("Escrow: only {Back} of {Given} Zen given could be taken back from {Player}.", back, givenZen, player.Name);
            }

            player.TryRemoveMoney(back);
            await player.InvokeViewPlugInAsync<IUpdateMoneyPlugIn>(p => p.UpdateMoneyAsync()).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Reads whether all the receipts of an escrow delivery (its goods, its jewels) or of a market Zen payout are written
    /// (K3, SF-A): a payout left marked by a claim which stopped was given when they are.
    /// </summary>
    /// <param name="player">The player (for the database).</param>
    /// <param name="operationKeys">The receipt keys.</param>
    /// <returns><c>true</c> when every receipt is there, <c>false</c> when one isn't, <c>null</c> when the database couldn't tell.</returns>
    internal static async ValueTask<bool?> HasAllReceiptsAsync(Player player, params string[] operationKeys)
    {
        foreach (var key in operationKeys)
        {
            var (read, receipt) = await AssetOperationCommitter.TryReadReceiptAsync(player, DeterministicOperationId(key)).ConfigureAwait(false);
            if (!read)
            {
                return null;
            }

            if (receipt is null)
            {
                return false;
            }
        }

        return true;
    }

    private async ValueTask<bool> VerifySecondPasswordAsync(Player player, EscrowConfiguration cfg, string pin)
    {
        if (!cfg.RequireSecondPassword || string.IsNullOrWhiteSpace(player.Account?.VaultPassword))
        {
            return true;
        }

        if (AccountSafetyPlugIn.Get(player.GameContext) is { } safety)
        {
            if (safety.IsEntered(player))
            {
                return true;
            }

            var check = await safety.EnterPinAsync(player, AccountSafetyEngine.NormalizePin(pin), tell: true).ConfigureAwait(false);
            if (check.Result is PinCheckResult.Ok or PinCheckResult.NoPin)
            {
                return true;
            }

            await this.SendStateAsync(player, true, "Valid 4-digit second password (PIN) required.", "Cần nhập đúng mật khẩu cấp 2 (4 chữ số).", true).ConfigureAwait(false);
            return false;
        }

        if (AccountSafetyEngine.PinMatches(player.Account.VaultPassword, AccountSafetyEngine.NormalizePin(pin)))
        {
            return true;
        }

        await this.SendStateAsync(player, true, "Invalid second password (PIN).", "Sai mật khẩu cấp 2 (PIN).", true).ConfigureAwait(false);
        return false;
    }
}
