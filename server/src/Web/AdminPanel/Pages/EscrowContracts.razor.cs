// <copyright file="EscrowContracts.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin panel management page for HNMO Escrow Contracts (ROADMAP 16.1 + 16.3).
/// </summary>
public partial class EscrowContracts : ComponentBase
{
    private EscrowConfiguration? _configuration;
    private List<EscrowContract> _contracts = [];
    private List<EscrowContract> _hostContracts = [];
    private List<(EscrowContract Contract, EscrowLatePayment Payment)> _latePayments = [];
    private string _bankLogin = string.Empty;
    private string _bankBin = string.Empty;
    private string _bankName = string.Empty;
    private string _bankNumber = string.Empty;
    private string _bankHolder = string.Empty;
    private List<EscrowReputationEntry> _reputations = [];
    private List<EscrowFeeLedgerEntry> _feeLedger = [];
    private Dictionary<string, (long TotalFee, int Count)> _feeTotalsByCurrency = [];
    private List<TradeCreditCashOutRequest> _tcCashOuts = [];
    private List<TradeCreditLedgerEntry> _tcLedger = [];
    private string _tcLedgerSearch = string.Empty;
    private string _tcLedgerKind = string.Empty;
    private List<EscrowOwedDelivery> _stuckBound = [];
    private List<EscrowContract> _boundAlerts = [];
    private List<EscrowOwedDelivery> _frozenBound = [];
    private IReadOnlySet<string> _payoutBeingClaimed = new HashSet<string>();
    private string _confirmReturnId = string.Empty;
    private string _confirmReturnLogin = string.Empty;
    private TradeCreditReconciliationReport? _tcReconciliation;
    private string _bannedItemsText = string.Empty;
    private string _adminReason = string.Empty;
    private string _hostPayoutRef = string.Empty;
    private string _tcTopUpLogin = string.Empty;
    private long _tcTopUpUnits = 10;
    private string _tcTopUpRef = string.Empty;
    private bool _banLosingAccount;
    private bool _isLoading = true;
    private bool _isSaving;

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private IDataSource<GameConfiguration> GameConfigurationSource { get; set; } = null!;

    [Inject]
    private IServerProvider ServerProvider { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private AdminOperationExecutor Executor { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<EscrowContracts> Logger { get; set; } = null!;

    private IEnumerable<TradeCreditLedgerEntry> FilteredTradeCreditLedger =>
        this._tcLedger.Where(e =>
            (string.IsNullOrEmpty(this._tcLedgerKind) || string.Equals(e.Kind, this._tcLedgerKind, StringComparison.OrdinalIgnoreCase))
            && (string.IsNullOrWhiteSpace(this._tcLedgerSearch)
                || e.AccountLogin.Contains(this._tcLedgerSearch.Trim(), StringComparison.OrdinalIgnoreCase)
                || e.Reference.Contains(this._tcLedgerSearch.Trim(), StringComparison.OrdinalIgnoreCase)
                || e.Note.Contains(this._tcLedgerSearch.Trim(), StringComparison.OrdinalIgnoreCase)
                || e.EntryId.Contains(this._tcLedgerSearch.Trim(), StringComparison.OrdinalIgnoreCase)));

    /// <inheritdoc />
    protected override Task OnInitializedAsync() => this.LoadAsync();

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

    private static string CashOutStatusText(string status) => status switch
    {
        "Queued" => L("Waiting", "Đang chờ"),
        "Paid" => L("Paid", "Đã chi"),
        "Refused" => L("Refused, given back", "Đã từ chối, trả lại"),
        _ => status,
    };

    private static string PayoutStatusText(string status) => status switch
    {
        EscrowHostVndEngine.PaidOnHoldStatus => L("Paid, waiting for the hold to end", "Đã trả tiền, đang chờ gỡ giữ"),
        _ => status,
    };

    private static string MoneyErrorText(string code) => code switch
    {
        "BankReferenceRequired" => L("Enter the bank reference of your transfer first.", "Hãy nhập mã giao dịch ngân hàng trước."),
        "RefundNotOwed" or "AlreadyProcessed" => L("This was done already. The list is reloaded.", "Việc này đã được làm rồi. Danh sách được tải lại."),
        "ReasonRequired" => L("Enter a reason in the box above the contracts first; the player reads it.", "Hãy nhập lý do trong ô phía trên danh sách hợp đồng trước; người chơi sẽ đọc được."),
        "MissingBankDetails" => L("Fill in the account, the bank code, the account number and the account holder.", "Hãy điền tài khoản, mã ngân hàng, số tài khoản và chủ tài khoản."),
        "NoBankYet" => L("This account hasn't entered a bank account yet; the player does it in the game.", "Tài khoản này chưa nhập ngân hàng; người chơi tự nhập trong game."),
        _ => L("Not found any more. The list is reloaded.", "Không còn tìm thấy. Danh sách được tải lại."),
    };

    private static string RefusalText(HNMO.GameLogic.PlugIns.BoundAdminResult result) => result switch
    {
        HNMO.GameLogic.PlugIns.BoundAdminResult.ClaimedByThem => L("Refused: that account has the payout by its own claim (or the coins at the sale). Settle the money by hand and mark the alert settled first.", "Từ chối: tài khoản này đã nhận tiền bằng lượt nhận của mình (hoặc coin khi bán). Hãy xử lý tiền thủ công và đánh dấu đã xử lý trước."),
        HNMO.GameLogic.PlugIns.BoundAdminResult.WouldGetBoth => L("Refused: that account got the other half of this sale already (the payout or the goods), and nobody gets both.", "Từ chối: tài khoản này đã nhận phần kia của giao dịch (tiền hoặc hàng), không ai được nhận cả hai."),
        HNMO.GameLogic.PlugIns.BoundAdminResult.AlreadyDone => L("Nothing to do: this was done already.", "Không cần làm gì: việc này đã được thực hiện."),
        HNMO.GameLogic.PlugIns.BoundAdminResult.NoRecipient => L("Refused: no account to give it to.", "Từ chối: không có tài khoản để nhận."),
        _ => L("Not found: the alert or what it froze is gone. Reload the page.", "Không tìm thấy: cảnh báo hoặc phần bị giữ không còn. Hãy tải lại trang."),
    };

    private static void RecordBoundAction(string admin, string partner, string details) => ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
    {
        Id = $"esc-bound-{Guid.NewGuid():N}",
        TimestampUtc = DateTime.UtcNow,
        Kind = ActivityKind.Trade,
        Account = admin,
        PartnerAccount = partner,
        Details = $"K3 admin {admin}: {details}",
    });

    /// <summary>Gets the admin text of a bound alert code (K3), in the admin's language.</summary>
    /// <param name="code">The code.</param>
    /// <returns>The text.</returns>
    private static string BoundAlertText(string code) => code switch
    {
        "CompletionRefused" => L("A completion paid outside the game (Direct or host VND, or an admin award) was refused: an item is bound now. Refund the buyer by hand, then cancel the contract (the goods go back to the seller).", "Một lần hoàn tất thanh toán ngoài game (VND trực tiếp hoặc qua chủ server, hoặc admin xử lý) đã bị từ chối: vật phẩm đã bị khóa. Hãy hoàn tiền cho người mua thủ công rồi hủy hợp đồng (hàng trả về người bán)."),
        "CoinPrice" => L("Paid in coins, which the seller got at the accept: nothing was refunded. Settle the coins by hand, then return the goods or release the payout.", "Thanh toán bằng coin, người bán đã nhận khi chấp nhận: chưa hoàn gì. Hãy xử lý coin thủ công, rồi trả hàng hoặc giải phóng tiền."),
        "OffPlatformPrice" => L("Paid with Trade Credit or VND, which can't be refunded in game: nothing was refunded. Settle it by hand.", "Thanh toán bằng Trade Credit hoặc VND, không hoàn được trong game: chưa hoàn gì. Hãy xử lý thủ công."),
        "PartlyDelivered" => L("Part of the goods was given already: nothing was refunded. Settle it by hand.", "Một phần hàng đã được giao: chưa hoàn gì. Hãy xử lý thủ công."),
        "BoundAfterSale" => L("An item was bound after the sale: the goods and the seller's payout are frozen and nothing was refunded. Refund the buyer with the Gift box / Mail page (Zen or coins; it asks for a reason and is written to the activity log), then return the goods to the seller or release the payout to the seller.", "Vật phẩm bị khóa sau khi bán: hàng và tiền của người bán bị giữ, chưa hoàn gì. Hãy hoàn tiền cho người mua bằng trang Hộp thư quà tặng (Zen hoặc xu; trang yêu cầu lý do và được ghi vào nhật ký hoạt động), rồi trả hàng cho người bán hoặc giải phóng tiền cho người bán."),
        "PayoutClaimed" => L("The seller had claimed the payout already: nothing was refunded. Settle it by hand.", "Người bán đã nhận tiền: chưa hoàn gì. Hãy xử lý thủ công."),
        "BoundDuringClaim" => L("An item was bound while the goods were being given; the rest is frozen and nothing was refunded. Settle it by hand.", "Vật phẩm bị khóa trong lúc giao hàng; phần còn lại bị giữ và chưa hoàn gì. Hãy xử lý thủ công."),
        _ => code,
    };

    private bool IsCurrencyAllowed(EscrowCurrency cur) =>
        this._configuration?.AllowedCurrencies?.Contains(cur) == true;

    private void ToggleCurrency(EscrowCurrency cur, bool enabled)
    {
        if (this._configuration is not { } cfg)
        {
            return;
        }

        cfg.AllowedCurrencies ??= [];
        if (enabled && !cfg.AllowedCurrencies.Contains(cur))
        {
            cfg.AllowedCurrencies.Add(cur);
        }
        else if (!enabled)
        {
            cfg.AllowedCurrencies.Remove(cur);
        }
    }

    private EscrowEngine ResolveEngine()
    {
        var live = this.ServerProvider.Servers
            .OfType<IGameServerContextProvider>()
            .Select(s => EscrowContractsPlugIn.Get(s.Context))
            .FirstOrDefault(p => p is not null);
        if (live is not null)
        {
            return live.GetEngine();
        }

        var cfg = this._configuration ?? new EscrowConfiguration();
        return new EscrowEngine(cfg, EscrowStore.Open(cfg.FileName));
    }

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (exists, isActive, saved) = await PlugInSettings.ReadStoredAsync<EscrowConfiguration>(
                this.PersistenceContextProvider,
                typeof(EscrowContractsPlugIn),
                default).ConfigureAwait(true);

            var cfg = saved ?? new EscrowConfiguration();
            this._configuration = JsonSerializer.Deserialize<EscrowConfiguration>(JsonSerializer.Serialize(cfg))
                ?? new EscrowConfiguration();
            if (!exists || !isActive)
            {
                this._configuration.Enabled = false;
            }
            this._bannedItemsText = string.Join(", ", this._configuration.BannedItems ?? []);

            var engine = this.ResolveEngine();
            engine.ExpireDueContracts(DateTime.UtcNow);
            this._contracts = engine.Store.Read(d => d.Contracts.OrderByDescending(x => x.CreatedAtUtc).Take(100).ToList());


            // Open money of older contracts has to stay in sight, so it isn't cut like the list above.
            var newest = this._contracts.Select(c => c.ContractId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            this._hostContracts = engine.Store.Read(d => d.Contracts
                .Where(x => x.HostVnd is { } host
                    && (x.Status is EscrowContractStatus.ReservedForPayment or EscrowContractStatus.Disputed
                        || host.PayoutStatus is "Queued" or "RefundOwed" or EscrowHostVndEngine.PaidOnHoldStatus
                        || (host.PayoutStatus != "None" && newest.Contains(x.ContractId))))
                .OrderByDescending(x => x.CreatedAtUtc)
                .ToList());
            this._latePayments = engine.Store.Read(d => d.Contracts
                .SelectMany(c => c.LatePayments.Where(p => p.RefundedAtUtc is null).Select(p => (Contract: c, Payment: p)))
                .OrderBy(x => x.Payment.ReceivedAtUtc)
                .ToList());
            this._reputations = engine.Store.Read(d => d.Reputations.Values.OrderByDescending(r => r.Score).ThenBy(r => r.LoginName).Take(50).ToList());
            this._feeLedger = engine.Store.Read(d => d.FeeLedger.Take(50).ToList());
            var cumulativeFeeTotals = engine.GetCumulativeFeeTotals();
            var recentFeeCounts = engine.Store.Read(d => d.FeeLedger
                .GroupBy(f => string.IsNullOrWhiteSpace(f.Currency) ? "Unknown" : f.Currency, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.OrdinalIgnoreCase));
            var mergedFeeTotals = new Dictionary<string, (long TotalFee, int Count)>(StringComparer.OrdinalIgnoreCase);
            foreach (var (currency, totalFee) in cumulativeFeeTotals)
            {
                mergedFeeTotals[currency] = (totalFee, recentFeeCounts.GetValueOrDefault(currency));
            }

            foreach (var (currency, count) in recentFeeCounts)
            {
                mergedFeeTotals.TryAdd(currency, (0L, count));
            }

            this._feeTotalsByCurrency = mergedFeeTotals;
            this._stuckBound = engine.PeekStuckBoundItems().ToList();
            this._frozenBound = engine.PeekFrozenBoundDeliveries().ToList();
            this._payoutBeingClaimed = engine.ContractsWithPayoutBeingClaimed();
            var frozenContracts = this._frozenBound.Select(f => f.ContractId).ToHashSet(StringComparer.OrdinalIgnoreCase);
            this._boundAlerts = engine.Store.Read(d => d.Contracts
                .Where(x => x.BoundAlertCode.Length > 0 && (x.BoundAlertSettledAtUtc is null || frozenContracts.Contains(x.ContractId)))
                .OrderBy(x => x.BoundAlertSettledAtUtc is not null)
                .ThenByDescending(x => x.BoundAlertAtUtc)
                .ToList());
            var tcEngine = new EscrowTradeCreditEngine(this._configuration, engine.Store);
            this._tcReconciliation = tcEngine.Reconcile(DateTime.UtcNow);
            this._tcCashOuts = engine.Store.Read(d => d.TradeCreditCashOuts.OrderByDescending(x => x.CreatedAtUtc).Take(100).ToList());
            this._tcLedger = engine.Store.Read(d => d.TradeCreditLedger.OrderByDescending(x => x.TimestampUtc).Take(200).ToList());
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error loading Escrow Contracts admin page.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private async Task SaveAsync()
    {
        if (this._configuration is not { } cfg)
        {
            return;
        }

        this._isSaving = true;
        try
        {
            if (cfg.DirectVndEnabled && !cfg.DirectVndComplianceAcknowledged)
            {
                cfg.DirectVndEnabled = false;
                this.ToastService.ShowError(L(
                    "Please tick 'I understand' under the Vietnamese law notice before enabling Direct P2P VND.",
                    "Vui lòng đánh dấu 'Tôi hiểu' tại cảnh báo pháp lý Việt Nam trước khi bật VND P2P trực tiếp."));
                return;
            }

            if (cfg.HostVndEnabled && !cfg.HostVndComplianceAcknowledged)
            {
                cfg.HostVndEnabled = false;
                this.ToastService.ShowError(L(
                    "Please tick 'I understand' under the Vietnamese law notice before enabling Host-mediated VND.",
                    "Vui lòng đánh dấu 'Tôi hiểu' tại cảnh báo pháp lý Việt Nam trước khi bật VND qua chủ server."));
                return;
            }

            if (cfg.TradeCreditEnabled && !cfg.TradeCreditComplianceAcknowledged)
            {
                cfg.TradeCreditEnabled = false;
                this.ToastService.ShowError(L(
                    "Please tick 'I understand' under the Trade Credit high-risk legal warning before enabling.",
                    "Vui lòng đánh dấu 'Tôi hiểu' tại cảnh báo pháp lý mức cao của Tiền Tín dụng trước khi bật."));
                return;
            }

            cfg.BannedItems = this._bannedItemsText
                .Split([',', '\n', '\r', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            var serialized = new PlugInConfiguration();
            serialized.SetConfiguration(cfg, null);
            var json = serialized.CustomConfiguration ?? "{}";
            var id = typeof(EscrowContractsPlugIn).GUID;
            var preview = await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, false, null, default).ConfigureAwait(true);
            if (preview["confirmationToken"]?.GetValue<string>() is { } token)
            {
                await this.PluginOperations.ReplaceFromPanelAsync(id, cfg, json, true, token, default).ConfigureAwait(true);
            }

            var (_, active, _) = await PlugInSettings.ReadStoredAsync<EscrowConfiguration>(
                this.PersistenceContextProvider,
                typeof(EscrowContractsPlugIn),
                default).ConfigureAwait(true);
            if (active != cfg.Enabled)
            {
                var activePreview = await this.PluginOperations.SetActiveAsync(id, cfg.Enabled, false, null, default).ConfigureAwait(true);
                if (activePreview["confirmationToken"]?.GetValue<string>() is { } activeToken)
                {
                    await this.PluginOperations.SetActiveAsync(id, cfg.Enabled, true, activeToken, default).ConfigureAwait(true);
                }
            }

            this.ToastService.ShowSuccess(L("Saved escrow settings.", "Đã lưu cấu hình hợp đồng ký gửi."));
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.Logger.LogError(ex, "Error saving Escrow Contracts settings.");
            this.ToastService.ShowError(ex.Message);
        }
        finally
        {
            this._isSaving = false;
        }
    }

    private async Task FreezeAsync(string contractId, bool freeze)
    {
        var engine = this.ResolveEngine();
        var note = string.IsNullOrWhiteSpace(this._adminReason)
            ? (freeze ? "Frozen by admin" : "Unfrozen by admin")
            : this._adminReason.Trim();
        var (executed, ok) = await BoundItemAdmin.ExecuteAdministratorAsync(
            this.Executor,
            this.ToastService,
            freeze ? "escrow.freeze" : "escrow.unfreeze",
            new { contractId, freeze, note },
            actor =>
            {
                if (!engine.SetFrozen(contractId, freeze, note))
                {
                    return ValueTask.FromResult(false);
                }

                ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
                {
                    Id = $"esc-adm-frz-{Guid.NewGuid():N}",
                    TimestampUtc = DateTime.UtcNow,
                    Kind = ActivityKind.Trade,
                    Account = actor.Name,
                    ItemSummary = $"{(freeze ? "Froze" : "Unfroze")} escrow {contractId}",
                    Details = note,
                });
                return ValueTask.FromResult(true);
            },
            res => res).ConfigureAwait(true);

        if (executed && ok)
        {
            this.ToastService.ShowSuccess(freeze
                ? L("Contract frozen.", "Đã đóng băng hợp đồng.")
                : L("Contract unfrozen.", "Đã mở khóa hợp đồng."));
            await this.LoadAsync().ConfigureAwait(true);
        }
    }

    private async Task AdminCancelAsync(string contractId)
    {
        var engine = this.ResolveEngine();
        var note = string.IsNullOrWhiteSpace(this._adminReason) ? "Admin force cancel" : this._adminReason.Trim();
        var existing = engine.Store.Read(d => d.Contracts.FirstOrDefault(x => string.Equals(x.ContractId, contractId, StringComparison.OrdinalIgnoreCase)));
        var (executed, err) = await BoundItemAdmin.ExecuteAdministratorAsync(
            this.Executor,
            this.ToastService,
            "escrow.cancel",
            new { contractId, seller = existing?.SellerLogin, note },
            actor =>
            {
                if (existing is { FrozenByAdmin: true } && existing.Status != EscrowContractStatus.Frozen)
                {
                    engine.SetFrozen(contractId, true, note);
                }

                var (cancelErr, _) = engine.CancelContract(actor.Name, contractId, isAdmin: true, note, DateTime.UtcNow);
                if (cancelErr == "Ok")
                {
                    ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
                    {
                        Id = $"esc-adm-can-{Guid.NewGuid():N}",
                        TimestampUtc = DateTime.UtcNow,
                        Kind = ActivityKind.Trade,
                        Account = actor.Name,
                        ItemSummary = $"Admin cancelled escrow {contractId}",
                        Details = note,
                    });
                }

                return ValueTask.FromResult(cancelErr);
            },
            res => res == "Ok").ConfigureAwait(true);

        if (!executed)
        {
            return;
        }

        if (err == "Ok")
        {
            this.ToastService.ShowSuccess(L("Contract cancelled and goods returned to owed deliveries.", "Đã hủy hợp đồng và hoàn hàng về hộp quà."));
            await this.LoadAsync().ConfigureAwait(true);
        }
        else
        {
            this.ToastService.ShowError(L($"Cannot cancel ({err}).", $"Không thể hủy ({err})."));
        }
    }

    private async Task ReturnStuckBoundAsync(EscrowOwedDelivery stuck)
    {
        var holderId = stuck.Items.Select(i => i.HeldByAccountId).FirstOrDefault(id => id != Guid.Empty);
        var login = await BoundItemAdmin.FindHolderLoginAsync(this.PersistenceContextProvider, this.GameConfigurationSource, holderId).ConfigureAwait(true);
        if (login is null)
        {
            this.ToastService.ShowError(L("The account which held these items isn't known or no longer exists.", "Không tìm thấy tài khoản đã giữ các vật phẩm này."));
            return;
        }

        var engine = this.ResolveEngine();
        var (executed, ok) = await BoundItemAdmin.ExecuteAdministratorAsync(
            this.Executor,
            this.ToastService,
            "escrow.bound_return_stuck",
            new { deliveryId = stuck.DeliveryId, contractId = stuck.ContractId, recipient = login },
            actor =>
            {
                if (!engine.ReturnStuckBoundItems(stuck.DeliveryId, login))
                {
                    return ValueTask.FromResult(false);
                }

                foreach (var snap in stuck.Items)
                {
                    EscrowContractsPlugIn.TraceEscrowSnapshotMove(snap, actor.Name, null, login, null, $"Admin returned stuck bound escrow item of {stuck.DeliveryId} (contract {stuck.ContractId}) to holder");
                }

                this.Logger.LogWarning("Escrow: admin {Admin} returned the bound held items of {DeliveryId} (contract {ContractId}) to {Login}.", actor.Name, stuck.DeliveryId, stuck.ContractId, login);
                RecordBoundAction(actor.Name, login, $"Returned the set-aside bound items of {stuck.DeliveryId} (contract {stuck.ContractId}) to {login}.");
                return ValueTask.FromResult(true);
            },
            res => res).ConfigureAwait(true);

        if (executed && ok)
        {
            this.ToastService.ShowSuccess(L($"Returned to {login}: it claims them in Contracts (Shift+F6).", $"Đã trả về {login}: tài khoản này nhận ở Hợp đồng (Shift+F6)."));
            await this.LoadAsync().ConfigureAwait(true);
        }
    }

    private void CancelReturnConfirmation()
    {
        this._confirmReturnId = string.Empty;
        this._confirmReturnLogin = string.Empty;
    }

    private async Task ReturnFrozenGoodsAsync(EscrowOwedDelivery frozen, bool confirmed)
    {
        var holderId = frozen.Items.Select(i => i.HeldByAccountId).FirstOrDefault(id => id != Guid.Empty);
        var login = await BoundItemAdmin.FindHolderLoginAsync(this.PersistenceContextProvider, this.GameConfigurationSource, holderId).ConfigureAwait(true);
        if (login is null)
        {
            this.ToastService.ShowError(L("The account which held these items isn't known or no longer exists.", "Không tìm thấy tài khoản đã giữ các vật phẩm này."));
            return;
        }

        // Round 8: the account also has the payout (by its own claim; the alert is settled, or the return is refused): the
        // admin confirms first, and the activity log says so.
        var claimedBy = this._boundAlerts.FirstOrDefault(c => string.Equals(c.ContractId, frozen.ContractId, StringComparison.OrdinalIgnoreCase))?.BoundPayoutClaimedBy ?? string.Empty;
        var alsoHasPayout = string.Equals(claimedBy, login, StringComparison.OrdinalIgnoreCase);
        if (alsoHasPayout && !confirmed)
        {
            this._confirmReturnId = frozen.DeliveryId;
            this._confirmReturnLogin = login;
            return;
        }

        this.CancelReturnConfirmation();
        var engine = this.ResolveEngine();
        var (executed, result) = await BoundItemAdmin.ExecuteAdministratorAsync(
            this.Executor,
            this.ToastService,
            "escrow.bound_return_frozen",
            new { deliveryId = frozen.DeliveryId, contractId = frozen.ContractId, recipient = login, alsoHasPayout },
            actor =>
            {
                var returned = engine.ReturnFrozenGoods(frozen.DeliveryId, login);
                if (returned != HNMO.GameLogic.PlugIns.BoundAdminResult.Done)
                {
                    return ValueTask.FromResult(returned);
                }

                foreach (var snap in frozen.Items)
                {
                    EscrowContractsPlugIn.TraceEscrowSnapshotMove(snap, actor.Name, null, login, null, $"Admin returned frozen bound escrow item of {frozen.DeliveryId} (contract {frozen.ContractId}) to holder");
                }

                this.Logger.LogWarning("Escrow: admin {Admin} returned the frozen goods of {DeliveryId} (contract {ContractId}) to {Login}{AlsoPayout}.", actor.Name, frozen.DeliveryId, frozen.ContractId, login, alsoHasPayout ? ", who also has the payout (confirmed)" : string.Empty);
                RecordBoundAction(actor.Name, login, alsoHasPayout
                    ? $"Returned the frozen goods of contract {frozen.ContractId} ({frozen.DeliveryId}) to {login}, who ALSO has the payout of this sale by their own claim; confirmed by the admin."
                    : $"Returned the frozen goods of contract {frozen.ContractId} ({frozen.DeliveryId}) to {login}.");
                return ValueTask.FromResult(returned);
            },
            res => res == HNMO.GameLogic.PlugIns.BoundAdminResult.Done).ConfigureAwait(true);

        if (!executed)
        {
            return;
        }

        if (result != HNMO.GameLogic.PlugIns.BoundAdminResult.Done)
        {
            this.ToastService.ShowError(RefusalText(result));
            return;
        }

        this.ToastService.ShowSuccess(L($"Returned to {login}: it claims them in Contracts (Shift+F6).", $"Đã trả về {login}: tài khoản này nhận ở Hợp đồng (Shift+F6)."));
        await this.LoadAsync().ConfigureAwait(true);
    }

    private async Task ReleaseFrozenPayoutAsync(EscrowOwedDelivery frozen)
    {
        var engine = this.ResolveEngine();
        var (executed, result) = await BoundItemAdmin.ExecuteAdministratorAsync(
            this.Executor,
            this.ToastService,
            "escrow.bound_release_payout",
            new { deliveryId = frozen.DeliveryId, contractId = frozen.ContractId, recipient = frozen.RecipientLogin, zen = frozen.Zen },
            actor =>
            {
                var released = engine.ReleaseFrozenPayout(frozen.DeliveryId);
                if (released != HNMO.GameLogic.PlugIns.BoundAdminResult.Done)
                {
                    return ValueTask.FromResult(released);
                }

                this.Logger.LogWarning("Escrow: admin {Admin} released the frozen payout {DeliveryId} of contract {ContractId} to {Seller}.", actor.Name, frozen.DeliveryId, frozen.ContractId, frozen.RecipientLogin);
                RecordBoundAction(actor.Name, frozen.RecipientLogin, $"Released the frozen payout of contract {frozen.ContractId} ({frozen.Zen:N0} Zen, {frozen.Jewels.Sum(j => j.Quantity):N0} jewels) to {frozen.RecipientLogin}.");
                return ValueTask.FromResult(released);
            },
            res => res == HNMO.GameLogic.PlugIns.BoundAdminResult.Done).ConfigureAwait(true);

        if (!executed)
        {
            return;
        }

        if (result != HNMO.GameLogic.PlugIns.BoundAdminResult.Done)
        {
            var claimedBy = this._boundAlerts.FirstOrDefault(c => string.Equals(c.ContractId, frozen.ContractId, StringComparison.OrdinalIgnoreCase))?.BoundPayoutClaimedBy ?? string.Empty;
            this.ToastService.ShowError(result == HNMO.GameLogic.PlugIns.BoundAdminResult.AlreadyDone && claimedBy.Length > 0
                ? L("Nothing to release: the seller's claim already paid this payout.", "Không có gì để giải phóng: lượt nhận của người bán đã trả khoản này.")
                : RefusalText(result));
            return;
        }

        this.ToastService.ShowSuccess(L($"Released to {frozen.RecipientLogin}.", $"Đã giải phóng cho {frozen.RecipientLogin}."));
        await this.LoadAsync().ConfigureAwait(true);
    }

    private async Task SettleBoundAlertAsync(EscrowContract contract)
    {
        var engine = this.ResolveEngine();
        var (executed, result) = await BoundItemAdmin.ExecuteAdministratorAsync(
            this.Executor,
            this.ToastService,
            "escrow.bound_settle_alert",
            new { contractId = contract.ContractId, alertCode = contract.BoundAlertCode, buyer = contract.AcceptedByLogin, seller = contract.SellerLogin },
            actor =>
            {
                var settled = engine.SettleBoundAlert(contract.ContractId, actor.Name, DateTime.UtcNow);
                if (settled == HNMO.GameLogic.PlugIns.BoundAdminResult.Done)
                {
                    this.Logger.LogWarning("Escrow: admin {Admin} marked the bound alert of contract {ContractId} settled ({Code}).", actor.Name, contract.ContractId, contract.BoundAlertCode);
                    RecordBoundAction(actor.Name, contract.AcceptedByLogin, $"Marked the bound alert of contract {contract.ContractId} settled ({contract.BoundAlertCode}; buyer {contract.AcceptedByLogin}, seller {contract.SellerLogin}, {contract.BuyerTotalDebit:N0} {contract.PriceCurrency}).");
                }

                return ValueTask.FromResult(settled);
            },
            res => res == HNMO.GameLogic.PlugIns.BoundAdminResult.Done).ConfigureAwait(true);

        if (!executed)
        {
            return;
        }

        if (result != HNMO.GameLogic.PlugIns.BoundAdminResult.Done)
        {
            this.ToastService.ShowError(RefusalText(result));
        }
        else
        {
            this.ToastService.ShowSuccess(L("Marked settled.", "Đã đánh dấu đã xử lý."));
            await this.LoadAsync().ConfigureAwait(true);
        }
    }

    private async Task ResolveDisputeAsync(string contractId, bool awardToBuyer)
    {
        var cfg = this._configuration ?? new EscrowConfiguration();
        var engine = this.ResolveEngine();
        var direct = new EscrowDirectVndEngine(cfg, engine.Store);
        var note = string.IsNullOrWhiteSpace(this._adminReason)
            ? (awardToBuyer ? "Evidence accepted for buyer" : "Returned to seller")
            : this._adminReason.Trim();
        var (executed, outcome) = await BoundItemAdmin.ExecuteAdministratorAsync(
            this.Executor,
            this.ToastService,
            "escrow.resolve_direct_dispute",
            new { contractId, awardToBuyer, banLoser = this._banLosingAccount, note },
            async actor =>
            {
                var (err, _, loser) = direct.ResolveDispute(contractId, awardToBuyer, note, DateTime.UtcNow);
                if (err == "ItemBound")
                {
                    this.Logger.LogError("Escrow: the award of contract {ContractId} to the buyer was refused: an item is bound; the contract is frozen.", contractId);
                    return (Err: err, Loser: loser);
                }

                if (err != "Ok")
                {
                    return (Err: err, Loser: loser);
                }

                if (this._banLosingAccount && !string.IsNullOrWhiteSpace(loser))
                {
                    var gameCfg = await this.GameConfigurationSource.GetOwnerAsync(Guid.Empty, default).ConfigureAwait(true);
                    using var ctx = this.PersistenceContextProvider.CreateNewPlayerContext(gameCfg);
                    if (await ctx.GetAccountByLoginNameAsync(loser, default).ConfigureAwait(true) is { } acc)
                    {
                        acc.State = AccountState.Banned;
                        await ctx.SaveChangesAsync(default).ConfigureAwait(true);
                    }
                }

                ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
                {
                    Id = $"esc-res-{Guid.NewGuid():N}",
                    TimestampUtc = DateTime.UtcNow,
                    Kind = ActivityKind.Trade,
                    Account = actor.Name,
                    PartnerAccount = loser,
                    Details = $"Resolved dispute {contractId} (awardToBuyer={awardToBuyer}, banLoser={this._banLosingAccount}): {note}",
                });
                return (Err: err, Loser: loser);
            },
            res => res.Err is "Ok" or "ItemBound").ConfigureAwait(true);

        if (!executed)
        {
            return;
        }

        if (outcome.Err == "ItemBound")
        {
            this.ToastService.ShowError(L("An item is bound now: it can't go to the buyer. The contract is frozen; refund the buyer with the Gift box / Mail page (Zen or coins; it asks for a reason and is written to the activity log), then cancel it.", "Vật phẩm đã bị khóa nên không giao cho người mua được. Hợp đồng bị tạm khóa; hãy hoàn tiền cho người mua bằng trang Hộp thư quà tặng (Zen hoặc xu; trang yêu cầu lý do và được ghi vào nhật ký hoạt động), rồi hủy hợp đồng."));
            await this.LoadAsync().ConfigureAwait(true);
            return;
        }

        if (outcome.Err != "Ok")
        {
            this.ToastService.ShowError(L($"Cannot resolve dispute ({outcome.Err}).", $"Không thể xử lý tranh chấp ({outcome.Err})."));
            return;
        }

        this.ToastService.ShowSuccess(awardToBuyer
            ? L("Dispute resolved for buyer (seller bond forfeited).", "Đã xử lý giao hàng cho người mua (tịch thu cọc người bán).")
            : L("Dispute resolved for seller (goods & bond returned).", "Đã hoàn hàng & cọc cho người bán."));
        await this.LoadAsync().ConfigureAwait(true);
    }

    private async Task ConfirmHostPaymentManualAsync(EscrowContract contract)
    {
        var cfg = this._configuration ?? new EscrowConfiguration();
        var engine = this.ResolveEngine();
        var host = new EscrowHostVndEngine(cfg, engine.Store);
        var txId = string.IsNullOrWhiteSpace(this._hostPayoutRef) ? $"ADM-{DateTime.UtcNow:yyyyMMddHHmmss}" : this._hostPayoutRef.Trim();
        var (executed, err) = await BoundItemAdmin.ExecuteAdministratorAsync(
            this.Executor,
            this.ToastService,
            "escrow.confirm_host_vnd_payment",
            new { contractId = contract.ContractId, buyer = contract.AcceptedByLogin, amountVnd = contract.PriceAmount, txId },
            actor =>
            {
                var (confirmErr, _) = host.ConfirmHostPaymentReceived(contract.HostVnd?.PaymentReference, contract.PriceAmount, txId, DateTime.UtcNow, confirmedByHand: true);
                if (confirmErr == "ItemBound")
                {
                    this.Logger.LogError("Escrow: the host payment of contract {ContractId} was confirmed but an item is bound; nothing was released, the payment is owed back.", contract.ContractId);
                }
                else if (confirmErr == "Ok")
                {
                    ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
                    {
                        Id = $"esc-hvman-{Guid.NewGuid():N}",
                        TimestampUtc = DateTime.UtcNow,
                        Kind = ActivityKind.Trade,
                        Account = actor.Name,
                        PartnerAccount = contract.AcceptedByLogin,
                        Details = $"Admin confirmed host VND payment {contract.ContractId} ({contract.PriceAmount:N0} VND); item released, payout queued.",
                    });
                }

                return ValueTask.FromResult(confirmErr);
            },
            res => res is "Ok" or "ItemBound" or "LatePaymentRefundOwed").ConfigureAwait(true);

        if (!executed)
        {
            return;
        }

        if (err == "Ok")
        {
            this.ToastService.ShowSuccess(L("Confirmed Host VND payment; item released & payout queued.", "Đã xác nhận tiền vào TK chủ server; đã giao đồ & xếp hàng chờ trả người bán."));
            await this.LoadAsync().ConfigureAwait(true);
        }
        else if (err == "LatePaymentRefundOwed")
        {
            this.ToastService.ShowError(L("The reservation had ended already, so nothing was sold. The money is in the list \"Transfers to send back\".", "Lượt giữ chỗ đã hết hạn nên không bán được. Khoản tiền nằm trong danh sách \"Tiền chuyển khoản cần trả lại\"."));
            await this.LoadAsync().ConfigureAwait(true);
        }
        else
        {
            this.ToastService.ShowError(L($"Cannot confirm ({err}).", $"Không thể xác nhận ({err})."));
        }
    }

    private async Task MarkHostPayoutPaidAsync(string contractId)
    {
        var cfg = this._configuration ?? new EscrowConfiguration();
        var engine = this.ResolveEngine();
        var host = new EscrowHostVndEngine(cfg, engine.Store);
        var (executed, outcome) = await BoundItemAdmin.ExecuteAdministratorAsync(
            this.Executor,
            this.ToastService,
            "escrow.mark_host_payout_paid",
            new { contractId, payoutRef = this._hostPayoutRef },
            actor =>
            {
                var (err, updated) = host.MarkPayoutPaid(contractId, this._hostPayoutRef, DateTime.UtcNow);
                if (err == "Ok" && updated is not null)
                {
                    ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
                    {
                        Id = $"esc-hvpout-{Guid.NewGuid():N}",
                        TimestampUtc = DateTime.UtcNow,
                        Kind = ActivityKind.Trade,
                        Account = actor.Name,
                        PartnerAccount = updated.SellerLogin,
                        Details = $"Marked Host VND payout paid for {contractId} ({updated.HostVnd?.NetSellerPayoutVnd:N0} VND, ref={updated.HostVnd?.PayoutReference})",
                    });
                }

                return ValueTask.FromResult((Err: err, Updated: updated));
            },
            res => res.Err == "Ok" && res.Updated is not null).ConfigureAwait(true);

        if (!executed)
        {
            return;
        }

        if (outcome.Err == "Ok" && outcome.Updated is not null)
        {
            this.ToastService.ShowSuccess(L("Marked seller payout paid.", "Đã đánh dấu đã thanh toán cho người bán."));
            await this.LoadAsync().ConfigureAwait(true);
        }
        else
        {
            this.ToastService.ShowError(L($"Cannot mark payout paid ({outcome.Err}).", $"Không thể đánh dấu đã trả ({outcome.Err})."));
        }
    }

    private Task MarkHostRefundedAsync(EscrowContract contract)
    {
        var host = new EscrowHostVndEngine(this._configuration ?? new EscrowConfiguration(), this.ResolveEngine().Store);
        return this.RunMoneyActionAsync(
            "escrow.mark_host_refunded",
            new { contractId = contract.ContractId, amountVnd = contract.PriceAmount, refundRef = this._hostPayoutRef },
            () => host.MarkRefunded(contract.ContractId, this._hostPayoutRef, DateTime.UtcNow).Error,
            contract.AcceptedByLogin,
            $"Marked Host VND refund paid for {contract.ContractId} ({contract.PriceAmount:N0} VND, ref={this._hostPayoutRef.Trim()})",
            L("Marked: the buyer has the money back.", "Đã đánh dấu: người mua đã nhận lại tiền."));
    }

    private Task MarkLatePaymentRefundedAsync(string contractId, EscrowLatePayment payment)
    {
        var host = new EscrowHostVndEngine(this._configuration ?? new EscrowConfiguration(), this.ResolveEngine().Store);
        return this.RunMoneyActionAsync(
            "escrow.mark_late_payment_refunded",
            new { contractId, paymentId = payment.Id, amountVnd = payment.AmountVnd, refundRef = this._hostPayoutRef },
            () => host.MarkLatePaymentRefunded(contractId, payment.Id, this._hostPayoutRef, DateTime.UtcNow).Error,
            payment.BuyerLogin,
            $"Marked transfer {payment.PaymentReference} of {contractId} sent back ({payment.AmountVnd:N0} VND, ref={this._hostPayoutRef.Trim()})",
            L("Marked: the transfer was sent back.", "Đã đánh dấu: khoản chuyển đã được trả lại."));
    }

    private Task RefuseCashOutAsync(TradeCreditCashOutRequest request)
    {
        var credit = new EscrowTradeCreditEngine(this._configuration ?? new EscrowConfiguration(), this.ResolveEngine().Store);
        return this.RunMoneyActionAsync(
            "escrow.trade_credit_cashout_refused",
            new { requestId = request.RequestId, units = request.GrossUnits, reason = this._adminReason },
            () => credit.RefuseCashOut(request.RequestId, this._adminReason, DateTime.UtcNow).Error,
            request.AccountLogin,
            $"Refused Trade Credit cash-out {request.RequestId}; {request.GrossUnits:N0} units given back: {this._adminReason.Trim()}",
            L("Refused; the player has all units back.", "Đã từ chối; người chơi đã nhận lại toàn bộ tín dụng."));
    }

    private void EditBankOf(TradeCreditCashOutRequest request)
    {
        this._bankLogin = request.AccountLogin;
        this._bankBin = request.BankBin;
        this._bankName = request.BankName;
        this._bankNumber = request.BankAccountNumber;
        this._bankHolder = request.BankAccountName;
    }

    private Task ChangeBankAccountAsync()
    {
        var credit = new EscrowTradeCreditEngine(this._configuration ?? new EscrowConfiguration(), this.ResolveEngine().Store);
        var login = this._bankLogin.Trim();
        return this.RunMoneyActionAsync(
            "escrow.trade_credit_bank_changed",
            new { login },
            () => credit.ChangeBankAccount(login, this._bankBin, this._bankName, this._bankNumber, this._bankHolder, DateTime.UtcNow).Error,
            login,
            $"Changed the cash-out bank account of {login}",
            L("The bank account is changed, also for waiting requests.", "Đã đổi tài khoản ngân hàng, kể cả cho các yêu cầu đang chờ."));
    }

    /// <summary>Runs an action on real money as administrator, writes it to the activity log and shows the result.</summary>
    private async Task RunMoneyActionAsync(string operation, object details, Func<string> action, string account, string logText, string successText)
    {
        var (executed, error) = await BoundItemAdmin.ExecuteAdministratorAsync(
            this.Executor,
            this.ToastService,
            operation,
            details,
            actor =>
            {
                var result = action();
                if (result == "Ok")
                {
                    ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
                    {
                        Id = $"esc-money-{Guid.NewGuid():N}",
                        TimestampUtc = DateTime.UtcNow,
                        Kind = ActivityKind.Trade,
                        Account = actor.Name,
                        PartnerAccount = account,
                        Details = logText,
                    });
                }

                return ValueTask.FromResult(result);
            },
            result => result == "Ok").ConfigureAwait(true);
        if (!executed)
        {
            return;
        }

        if (error == "Ok")
        {
            this.ToastService.ShowSuccess(successText);
        }
        else
        {
            this.ToastService.ShowError(MoneyErrorText(error ?? string.Empty));
        }

        if (error is not ("BankReferenceRequired" or "ReasonRequired" or "MissingBankDetails" or "NoBankYet"))
        {
            await this.LoadAsync().ConfigureAwait(true);
        }
    }

    private async Task ResolveHostDisputeAsync(string contractId, bool releasePayoutToSeller)
    {
        var cfg = this._configuration ?? new EscrowConfiguration();
        var engine = this.ResolveEngine();
        var host = new EscrowHostVndEngine(cfg, engine.Store);
        var note = string.IsNullOrWhiteSpace(this._adminReason)
            ? (releasePayoutToSeller ? "Cleared for seller payout" : "Cancelled for buyer refund")
            : this._adminReason.Trim();
        var (executed, outcome) = await BoundItemAdmin.ExecuteAdministratorAsync(
            this.Executor,
            this.ToastService,
            "escrow.resolve_host_dispute",
            new { contractId, releasePayoutToSeller, note },
            actor =>
            {
                var (err, _, loser) = host.ResolveHostDispute(contractId, releasePayoutToSeller, note, DateTime.UtcNow);
                if (err == "Ok")
                {
                    ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
                    {
                        Id = $"esc-hvres-{Guid.NewGuid():N}",
                        TimestampUtc = DateTime.UtcNow,
                        Kind = ActivityKind.Trade,
                        Account = actor.Name,
                        PartnerAccount = loser,
                        Details = $"Resolved Host VND dispute {contractId} (releasePayoutToSeller={releasePayoutToSeller}): {note}",
                    });
                }

                return ValueTask.FromResult((Err: err, Loser: loser));
            },
            res => res.Err == "Ok").ConfigureAwait(true);

        if (!executed)
        {
            return;
        }

        if (outcome.Err != "Ok")
        {
            this.ToastService.ShowError(L($"Cannot resolve dispute ({outcome.Err}).", $"Không thể xử lý ({outcome.Err})."));
            return;
        }

        this.ToastService.ShowSuccess(L("Host VND dispute resolved.", "Đã xử lý tranh chấp VND hệ thống."));
        await this.LoadAsync().ConfigureAwait(true);
    }

    private async Task ReconcileTradeCreditAsync()
    {
        var cfg = this._configuration ?? new EscrowConfiguration();
        var tc = new EscrowTradeCreditEngine(cfg, this.ResolveEngine().Store);
        var (executed, report) = await BoundItemAdmin.ExecuteAdministratorAsync(
            this.Executor,
            this.ToastService,
            "escrow.trade_credit_reconcile",
            new { checkedAtUtc = DateTime.UtcNow },
            _ => ValueTask.FromResult(tc.Reconcile(DateTime.UtcNow))).ConfigureAwait(true);
        if (!executed || report is null)
        {
            return;
        }

        this._tcReconciliation = report;
        if (this._tcReconciliation.IsBalanced)
        {
            this.ToastService.ShowSuccess(L("Trade Credit ledger balanced cleanly (0 variance).", "Đối soát Tín dụng khớp hoàn toàn (chênh lệch = 0)."));
        }
        else
        {
            this.ToastService.ShowError(L($"ALERT: Trade Credit mismatch detected ({this._tcReconciliation.VarianceUnits}).", $"CẢNH BÁO: Lệch sổ cái Tín dụng ({this._tcReconciliation.VarianceUnits})."));
        }

        await this.LoadAsync().ConfigureAwait(true);
    }

    private async Task IssueTradeCreditTopUpAsync()
    {
        var cfg = this._configuration ?? new EscrowConfiguration();
        var tc = new EscrowTradeCreditEngine(cfg, this.ResolveEngine().Store);
        var targetLogin = this._tcTopUpLogin.Trim();
        var topUpRef = string.IsNullOrWhiteSpace(this._tcTopUpRef) ? $"ADM-{DateTime.UtcNow:yyyyMMddHHmmss}" : this._tcTopUpRef.Trim();
        var (executed, err) = await BoundItemAdmin.ExecuteAdministratorAsync(
            this.Executor,
            this.ToastService,
            "escrow.trade_credit_topup",
            new { targetLogin, units = this._tcTopUpUnits, topUpRef },
            _ =>
            {
                var (topUpErr, _) = tc.TopUpCredit(targetLogin, this._tcTopUpUnits, topUpRef, DateTime.UtcNow);
                if (topUpErr == "Ok")
                {
                    ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
                    {
                        Id = $"esc-tctop-{Guid.NewGuid():N}",
                        TimestampUtc = DateTime.UtcNow,
                        Kind = ActivityKind.Trade,
                        Account = targetLogin,
                        Details = $"Admin issued {this._tcTopUpUnits} Trade Credit top-up units",
                    });
                }

                return ValueTask.FromResult(topUpErr);
            },
            res => res == "Ok").ConfigureAwait(true);

        if (!executed)
        {
            return;
        }

        if (err == "Ok")
        {
            this.ToastService.ShowSuccess(L("Issued Trade Credit top-up.", "Đã nạp Tín dụng giao dịch."));
            await this.LoadAsync().ConfigureAwait(true);
        }
        else
        {
            this.ToastService.ShowError(L($"Top-up failed ({err}).", $"Nạp thất bại ({err})."));
        }
    }

    private async Task MarkTradeCreditCashOutPaidAsync(string requestId)
    {
        var cfg = this._configuration ?? new EscrowConfiguration();
        var tc = new EscrowTradeCreditEngine(cfg, this.ResolveEngine().Store);
        var (executed, outcome) = await BoundItemAdmin.ExecuteAdministratorAsync(
            this.Executor,
            this.ToastService,
            "escrow.trade_credit_cashout_paid",
            new { requestId, payoutRef = this._hostPayoutRef },
            _ =>
            {
                var (err, req) = tc.MarkCashOutPaid(requestId, this._hostPayoutRef, DateTime.UtcNow);
                if (err == "Ok" && req is not null)
                {
                    ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
                    {
                        Id = $"esc-tcout-{Guid.NewGuid():N}",
                        TimestampUtc = DateTime.UtcNow,
                        Kind = ActivityKind.Trade,
                        Account = req.AccountLogin,
                        Details = $"Marked Trade Credit cash-out paid {requestId} ({req.NetVnd:N0} VND)",
                    });
                }

                return ValueTask.FromResult((Err: err, Request: req));
            },
            res => res.Err == "Ok" && res.Request is not null).ConfigureAwait(true);

        if (!executed)
        {
            return;
        }

        if (outcome.Err == "Ok" && outcome.Request is not null)
        {
            this.ToastService.ShowSuccess(L("Marked Trade Credit cash-out paid.", "Đã chi trả yêu cầu rút Tín dụng."));
            await this.LoadAsync().ConfigureAwait(true);
        }
        else
        {
            this.ToastService.ShowError(L($"Cannot mark paid ({outcome.Err}).", $"Không thể xác nhận ({outcome.Err})."));
        }
    }
}
