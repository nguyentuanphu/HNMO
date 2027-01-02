// <copyright file="Market.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Pages;

using System.Globalization;
using HNMO.Web.AdminPanel.Services;
using System.Text.Json;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.Persistence;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components.EasyForm;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.Logging;

/// <summary>
/// Admin configuration, active listing moderation, and audit log page for <see cref="MarketPlugIn"/>.
/// </summary>
public partial class Market : ComponentBase
{
    private static readonly TimeZoneInfo SydneyZone = ResolveSydneyZone();
    private bool _initialClassicOptIn;
    private string _classicOptInChoice = string.Empty;
    private MarketConfiguration? _configuration;
    private PlugInSettingsEdit? _edit;
    private bool _isActive;
    private bool _isLoading = true;
    private bool _isSaving;
    private string _bannedText = string.Empty;
    private List<MarketListing> _listings = [];
    private List<MarketAuditEntry> _audit = [];
    private List<MarketPendingDelivery> _stuck = [];
    private List<MarketBoundAlert> _boundAlerts = [];
    private HashSet<string> _payoutBeingClaimed = new(StringComparer.Ordinal);
    private string _confirmReturnId = string.Empty;
    private string _confirmReturnLogin = string.Empty;
    private Dictionary<Guid, string> _holderLogins = new();

    [Inject]
    private IPersistenceContextProvider PersistenceContextProvider { get; set; } = null!;

    [Inject]
    private HNMO.Persistence.IDataSource<HNMO.DataModel.Configuration.GameConfiguration> GameConfigurationSource { get; set; } = null!;

    [Inject]
    private PluginWriteOperations PluginOperations { get; set; } = null!;

    [Inject]
    private AdminOperationExecutor Executor { get; set; } = null!;

    [Inject]
    private IToastService ToastService { get; set; } = null!;

    [Inject]
    private ILogger<Market> Logger { get; set; } = null!;

    /// <inheritdoc />
    protected override Task OnInitializedAsync() => this.LoadAsync();

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? vi : en;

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
        Id = $"market-bound-{Guid.NewGuid():N}",
        TimestampUtc = DateTime.UtcNow,
        Kind = ActivityKind.Trade,
        Account = admin,
        PartnerAccount = partner,
        Details = $"K3 admin {admin}: {details}",
    });

    private static string BoundAlertText(string code) => code switch
    {
        "CoinPrice" => L("Paid in coins, which the seller got at the buy: nothing was refunded. Settle the coins by hand, then return the item.", "Thanh toán bằng coin, người bán đã nhận khi mua: chưa hoàn gì. Hãy xử lý coin thủ công, rồi trả vật phẩm."),
        "PayoutClaimed" => L("The seller had claimed the Zen already: nothing was refunded. Settle it by hand.", "Người bán đã nhận Zen: chưa hoàn gì. Hãy xử lý thủ công."),
        "NoPaymentFound" => L("The payment of this sale wasn't found: nothing was refunded. Check the audit log and settle it by hand.", "Không tìm thấy khoản thanh toán: chưa hoàn gì. Hãy xem nhật ký và xử lý thủ công."),
        "BoundAfterSale" => L("The item was bound after the sale: the item and the seller's Zen are frozen and nothing was refunded. Refund the buyer with the Gift box / Mail page (Zen or coins; it asks for a reason and is written to the activity log), then return the item to the seller or release the Zen to the seller.", "Vật phẩm bị khóa sau khi bán: vật phẩm và Zen của người bán bị giữ, chưa hoàn gì. Hãy hoàn tiền cho người mua bằng trang Hộp thư quà tặng (Zen hoặc xu; trang yêu cầu lý do và được ghi vào nhật ký hoạt động), rồi trả vật phẩm cho người bán hoặc giải phóng Zen cho người bán."),
        "NoHolder" => L("No account is recorded to give the item back to: nothing was refunded. Settle it by hand.", "Không có tài khoản để trả vật phẩm: chưa hoàn gì. Hãy xử lý thủ công."),
        _ => code,
    };

    private static string StuckReasonText(string code) => code switch
    {
        "BoundNoHolder" => L("Bound, no account recorded to return it to", "Đã khóa, không có tài khoản để trả về"),
        "BoundNoRefundFound" => L("Bound, the payment of the sale wasn't found", "Đã khóa, không tìm thấy khoản thanh toán của giao dịch"),
        "ReturnedBound" => L("Bound, being returned to the account which held it", "Đã khóa, đang trả về tài khoản đã giữ"),
        "ReturnedByAdmin" => L("Returned by an admin", "Quản trị viên đã trả về"),
        "Purchased" => L("Bought", "Đã mua"),
        "Canceled" => L("Listing canceled", "Tin đăng đã hủy"),
        "Expired" => L("Listing expired", "Tin đăng đã hết hạn"),
        _ => code,
    };

    private static string SydneyTime(DateTime utc) =>
        TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(utc, DateTimeKind.Utc), SydneyZone)
            .ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    private static TimeZoneInfo ResolveSydneyZone() => HNMO.Interfaces.HostSettings.CurrentTimeZone();

    private static string CurrencyName(string currency) => currency == nameof(MarketCurrency.GoblinPoints) ? L("Goblin Points", "Điểm Goblin") : currency;

    private static string ItemName(MarketItemSnapshot item) =>
        (string.IsNullOrWhiteSpace(item.NameVi) ? item.NameEn : L(item.NameEn, item.NameVi)) + (item.Level > 0 ? $" +{item.Level}" : string.Empty);

    private static string ActionCaption(string action) => action switch
    {
        "List" => L("Put on sale", "Đăng bán"),
        "Buy" => L("Sold", "Đã bán"),
        "Cancel" => L("Taken off", "Gỡ xuống"),
        "Expire" => L("Time is over", "Hết hạn"),
        "BoundFrozen" => L("Held back, it is bound", "Bị giữ vì đã khóa"),
        _ => action,
    };

    private static string SourceCaption(string source) => source switch
    {
        "game" => L("Game", "Trong game"),
        "web" or "website" => "Website",
        "admin" => L("Admin", "Quản trị"),
        "system" => L("Server", "Server"),
        _ => source,
    };

    private static string Summary(MarketConfiguration c)
    {
        var currencies = new[] { (c.AllowZen, "Zen"), (c.AllowWCoinC, "WCoinC"), (c.AllowWCoinP, "WCoinP"), (c.AllowGoblinPoints, L("Goblin Points", "Điểm Goblin")) }
            .Where(currency => currency.Item1).Select(currency => currency.Item2).ToList();
        if (currencies.Count == 0)
        {
            return L("Nobody can sell anything: allow at least one kind of money.", "Không ai bán được gì: hãy cho phép ít nhất một loại tiền.");
        }

        var access = (c.AccessFee, c.BuyerAccessFee) switch
        {
            ( <= 0, <= 0) => L("Everybody may sell and buy.", "Ai cũng được bán và mua."),
            ( <= 0, _) => string.Format(L("Everybody may sell; buying costs {0} once.", "Ai cũng được bán; mở quyền mua tốn {0} một lần."), EventText.Coins(c.BuyerAccessFee, c.AccessFeeCoinType)),
            (_, <= 0) => string.Format(L("An account pays {0} once before it can sell; buying is free.", "Tài khoản trả {0} một lần để được bán; mua thì miễn phí."), EventText.Coins(c.AccessFee, c.AccessFeeCoinType)),
            _ => string.Format(L("An account pays {0} once before it can sell, or {1} only to buy.", "Tài khoản trả {0} một lần để được bán, hoặc {1} nếu chỉ mua."), EventText.Coins(c.AccessFee, c.AccessFeeCoinType), EventText.Coins(c.BuyerAccessFee, c.AccessFeeCoinType)),
        };
        return string.Format(
            L("Prices are in {0}. {1} Of 1,000 the seller gets {2}. What isn't sold after {3} hour(s) goes back.", "Giá tính bằng {0}. {1} Bán 1.000 thì người bán nhận {2}. Sau {3} giờ không bán được thì trả lại."),
            EventText.Or(currencies),
            access,
            (1000 - (c.FeePercent * 10)).ToString("N0", CultureInfo.CurrentUICulture),
            c.ExpiryHours);
    }

    private static (int Group, int Number)? ParseItem(string text) =>
        text.Split(':') is [var first, var second]
        && int.TryParse(first, NumberStyles.Integer, CultureInfo.InvariantCulture, out var group)
        && int.TryParse(second, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number) ? (group, number) : null;

    private IReadOnlyList<(int Group, int Number)> BannedItems =>
        this._bannedText.Split(['\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(ParseItem).OfType<(int Group, int Number)>().Distinct().ToList();

    // Lines which aren't an item are kept as they are.
    private void ChangeBanned((int Group, int Number) item, bool isAdded)
    {
        var lines = this._bannedText.Split(['\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(line => ParseItem(line) != item).ToList();
        if (isAdded)
        {
            lines.Add(string.Create(CultureInfo.InvariantCulture, $"{item.Group}:{item.Number}"));
        }

        this._bannedText = string.Join(Environment.NewLine, lines);
    }

    private async Task LoadAsync()
    {
        this._isLoading = true;
        try
        {
            var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<MarketConfiguration>(
                this.PersistenceContextProvider,
                typeof(MarketPlugIn),
                default).ConfigureAwait(true);
            this._edit = PlugInSettingsEdit.Of(typeof(MarketPlugIn), saved, isActive);

            this._isActive = isActive;
            var configuration = saved ?? new MarketConfiguration();
            configuration = JsonSerializer.Deserialize<MarketConfiguration>(JsonSerializer.Serialize(configuration)) ?? new MarketConfiguration();
            this._configuration = configuration;
            this._initialClassicOptIn = configuration.ClassicOptIn;
            this._classicOptInChoice = configuration.ClassicOptInMigrated ? (configuration.ClassicOptIn ? "on" : "off") : string.Empty;
            this._bannedText = string.Join(Environment.NewLine, configuration.BannedItems);

            var store = MarketStore.Open(configuration.FileName);
            var snapshot = store.Read(d => (d.Listings.ToList(), d.AuditLog.Take(100).ToList(), d.StuckBoundDeliveries.ToList()));
            this._boundAlerts = store.Read(d => d.BoundAlerts
                .Where(a => a.SettledAtUtc is null || a.Delivery is not null || a.FrozenPayout is not null)
                .OrderBy(a => a.SettledAtUtc is not null)
                .ThenByDescending(a => a.AtUtc)
                .ToList());

            // A seller payout marked by a claim: it may still be being paid.
            this._payoutBeingClaimed = store.Read(d => d.PendingZen
                .Where(z => z.ClaimId.Length > 0 && z.Id.StartsWith("zen:", StringComparison.Ordinal))
                .Select(z => z.Id["zen:".Length..])
                .ToHashSet(StringComparer.Ordinal));
            this._listings = snapshot.Item1;
            this._audit = snapshot.Item2;
            this._stuck = snapshot.Item3;
            this._holderLogins = await this.ResolveHolderLoginsAsync(this._stuck).ConfigureAwait(true);
        }
        catch (Exception ex)
        {
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "Error loading Item Market settings."));
        }
        finally
        {
            this._isLoading = false;
        }
    }

    private string HolderLabel(Guid accountId) =>
        accountId == Guid.Empty
            ? "-"
            : this._holderLogins.TryGetValue(accountId, out var login) ? login : accountId.ToString();

    private async Task<Dictionary<Guid, string>> ResolveHolderLoginsAsync(IEnumerable<MarketPendingDelivery> stuck)
    {
        var map = new Dictionary<Guid, string>();
        foreach (var accountId in stuck.Select(s => s.Item.HeldByAccountId).Where(id => id != Guid.Empty).Distinct())
        {
            try
            {
                if (await BoundItemAdmin.FindHolderLoginAsync(this.PersistenceContextProvider, this.GameConfigurationSource, accountId).ConfigureAwait(true) is { } login)
                {
                    map[accountId] = login;
                }
            }
            catch
            {
                // Fall back to the account GUID if the player context cannot be opened.
            }
        }

        return map;
    }

    private async Task CancelListingAsync(string listingId)
    {
        if (this._configuration is not { } c)
        {
            return;
        }

        var store = MarketStore.Open(c.FileName);
        var listing = store.Read(d => d.Listings.FirstOrDefault(l => string.Equals(l.Id, listingId, StringComparison.OrdinalIgnoreCase)));
        var itemName = listing?.Item.NameEn ?? listingId;
        var engine = new MarketEngine(c, store, enabled: true);
        var (executed, ok) = await BoundItemAdmin.ExecuteAdministratorAsync(
            this.Executor,
            this.ToastService,
            "market.cancel_listing",
            new { listingId, sellerLogin = listing?.SellerLogin, itemName, price = listing?.Price, currency = listing?.Currency.ToString() },
            actor =>
            {
                if (!engine.CancelListing(actor.Name, listingId, isAdmin: true, "admin", DateTime.UtcNow))
                {
                    return ValueTask.FromResult(false);
                }

                ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
                {
                    Id = $"mkt-adm-can-{Guid.NewGuid():N}",
                    TimestampUtc = DateTime.UtcNow,
                    Kind = ActivityKind.Administration,
                    Account = actor.Name,
                    PartnerAccount = listing?.SellerLogin ?? string.Empty,
                    ItemSummary = itemName,
                    Details = $"Admin {actor.Name} cancelled Item Market listing {listingId} ({itemName}).",
                });
                return ValueTask.FromResult(true);
            },
            res => res).ConfigureAwait(true);

        if (executed && ok)
        {
            this.ToastService.ShowSuccess(L("Listing canceled and item queued for seller claim.", "Đã hủy tin đăng và chuyển đồ về Kho chợ của người bán."));
            await this.LoadAsync().ConfigureAwait(true);
        }
    }

    private async Task ReturnStuckAsync(MarketPendingDelivery delivery)
    {
        if (this._configuration is not { } c)
        {
            return;
        }

        var login = await BoundItemAdmin.FindHolderLoginAsync(this.PersistenceContextProvider, this.GameConfigurationSource, delivery.Item.HeldByAccountId).ConfigureAwait(true);
        if (login is null)
        {
            this.ToastService.ShowError(L("The account which held this item isn't known or no longer exists.", "Không tìm thấy tài khoản đã giữ vật phẩm này."));
            return;
        }

        var engine = new MarketEngine(c, MarketStore.Open(c.FileName), enabled: true);
        var (executed, ok) = await BoundItemAdmin.ExecuteAdministratorAsync(
            this.Executor,
            this.ToastService,
            "market.bound_return_stuck",
            new { deliveryId = delivery.Id, recipient = login, itemName = delivery.Item.NameEn },
            actor =>
            {
                if (!engine.ReturnStuckDelivery(delivery.Id, login))
                {
                    return ValueTask.FromResult(false);
                }

                this.Logger.LogWarning("Item Market: admin {Admin} returned the bound held item of {DeliveryId} to {Login}.", actor.Name, delivery.Id, login);
                RecordBoundAction(actor.Name, login, $"Returned the set-aside bound item {delivery.Item.NameEn} ({delivery.Id}) to {login}.");
                return ValueTask.FromResult(true);
            },
            res => res).ConfigureAwait(true);

        if (executed && ok)
        {
            this.ToastService.ShowSuccess(L($"Returned to {login}: it can claim the item in the Market (Shift+T).", $"Đã trả về {login}: tài khoản này nhận vật phẩm ở Chợ (Shift+T)."));
            await this.LoadAsync().ConfigureAwait(true);
        }
    }

    private void CancelReturnConfirmation()
    {
        this._confirmReturnId = string.Empty;
        this._confirmReturnLogin = string.Empty;
    }

    private async Task ReturnAlertItemAsync(MarketBoundAlert alert, bool confirmed)
    {
        if (this._configuration is not { } c || alert.Delivery is not { } delivery)
        {
            return;
        }

        var login = await BoundItemAdmin.FindHolderLoginAsync(this.PersistenceContextProvider, this.GameConfigurationSource, delivery.Item.HeldByAccountId).ConfigureAwait(true);
        if (login is null)
        {
            this.ToastService.ShowError(L("The account which held this item isn't known or no longer exists.", "Không tìm thấy tài khoản đã giữ vật phẩm này."));
            return;
        }

        // Round 8: the account also has the payout (by its own claim; the alert is settled, or the return is refused): the
        // admin confirms first, and the activity log says so.
        var alsoHasPayout = string.Equals(alert.PayoutClaimedBy, login, StringComparison.OrdinalIgnoreCase);
        if (alsoHasPayout && !confirmed)
        {
            this._confirmReturnId = alert.Id;
            this._confirmReturnLogin = login;
            return;
        }

        this.CancelReturnConfirmation();
        var engine = new MarketEngine(c, MarketStore.Open(c.FileName), enabled: true);
        var (executed, result) = await BoundItemAdmin.ExecuteAdministratorAsync(
            this.Executor,
            this.ToastService,
            "market.bound_return_frozen",
            new { alertId = alert.Id, listingId = alert.ListingId, recipient = login, alsoHasPayout, itemName = delivery.Item.NameEn },
            actor =>
            {
                var returned = engine.ReturnBoundAlertItem(alert.Id, login);
                if (returned != HNMO.GameLogic.PlugIns.BoundAdminResult.Done)
                {
                    return ValueTask.FromResult(returned);
                }

                this.Logger.LogWarning("Item Market: admin {Admin} returned the frozen item of {AlertId} (listing {ListingId}) to {Login}{AlsoPayout}.", actor.Name, alert.Id, alert.ListingId, login, alsoHasPayout ? ", who also has the payout (confirmed)" : string.Empty);
                RecordBoundAction(actor.Name, login, alsoHasPayout
                    ? $"Returned the frozen item {delivery.Item.NameEn} of listing {alert.ListingId} to {login}, who ALSO has the payout of this sale by their own claim; confirmed by the admin."
                    : $"Returned the frozen item {delivery.Item.NameEn} of listing {alert.ListingId} to {login}.");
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

        this.ToastService.ShowSuccess(L($"Returned to {login}: it can claim the item in the Market (Shift+T).", $"Đã trả về {login}: tài khoản này nhận vật phẩm ở Chợ (Shift+T)."));
        await this.LoadAsync().ConfigureAwait(true);
    }

    private async Task ReleaseAlertPayoutAsync(MarketBoundAlert alert)
    {
        if (this._configuration is not { } c)
        {
            return;
        }

        var engine = new MarketEngine(c, MarketStore.Open(c.FileName), enabled: true);
        var (executed, result) = await BoundItemAdmin.ExecuteAdministratorAsync(
            this.Executor,
            this.ToastService,
            "market.bound_release_payout",
            new { alertId = alert.Id, listingId = alert.ListingId, seller = alert.SellerLogin, netZen = alert.FrozenPayout?.NetZen ?? 0 },
            actor =>
            {
                var released = engine.ReleaseBoundAlertPayout(alert.Id);
                if (released != HNMO.GameLogic.PlugIns.BoundAdminResult.Done)
                {
                    return ValueTask.FromResult(released);
                }

                this.Logger.LogWarning("Item Market: admin {Admin} released the frozen payout of listing {ListingId} to {Seller}.", actor.Name, alert.ListingId, alert.SellerLogin);
                RecordBoundAction(actor.Name, alert.SellerLogin, $"Released the frozen payout of listing {alert.ListingId} ({alert.FrozenPayout?.NetZen ?? 0:N0} Zen) to {alert.SellerLogin}.");
                return ValueTask.FromResult(released);
            },
            res => res == HNMO.GameLogic.PlugIns.BoundAdminResult.Done).ConfigureAwait(true);

        if (!executed)
        {
            return;
        }

        if (result != HNMO.GameLogic.PlugIns.BoundAdminResult.Done)
        {
            this.ToastService.ShowError(result == HNMO.GameLogic.PlugIns.BoundAdminResult.AlreadyDone && alert.PayoutClaimedBy.Length > 0
                ? L("Nothing to release: the seller's claim already paid this payout.", "Không có gì để giải phóng: lượt nhận của người bán đã trả khoản này.")
                : RefusalText(result));
            return;
        }

        this.ToastService.ShowSuccess(L($"Released to {alert.SellerLogin}.", $"Đã giải phóng cho {alert.SellerLogin}."));
        await this.LoadAsync().ConfigureAwait(true);
    }

    private async Task SettleAlertAsync(MarketBoundAlert alert)
    {
        if (this._configuration is not { } c)
        {
            return;
        }

        var engine = new MarketEngine(c, MarketStore.Open(c.FileName), enabled: true);
        var (executed, result) = await BoundItemAdmin.ExecuteAdministratorAsync(
            this.Executor,
            this.ToastService,
            "market.bound_settle_alert",
            new { alertId = alert.Id, listingId = alert.ListingId, reasonCode = alert.ReasonCode, buyer = alert.BuyerLogin, seller = alert.SellerLogin },
            actor =>
            {
                var settled = engine.SettleBoundAlert(alert.Id, actor.Name, DateTime.UtcNow);
                if (settled == HNMO.GameLogic.PlugIns.BoundAdminResult.Done)
                {
                    this.Logger.LogWarning("Item Market: admin {Admin} marked the bound alert of {AlertId} settled ({Code}).", actor.Name, alert.Id, alert.ReasonCode);
                    RecordBoundAction(actor.Name, alert.BuyerLogin, $"Marked the bound alert of listing {alert.ListingId} settled ({alert.ReasonCode}; buyer {alert.BuyerLogin}, seller {alert.SellerLogin}, {alert.Amount:N0} {alert.Currency}).");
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

    private async Task SaveAsync()
    {
        if (this._configuration is not { } configuration)
        {
            return;
        }

        configuration.BannedItems = this._bannedText
            .Split(['\r', '\n', ',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(s => s.Contains(':'))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        this._isSaving = true;
        try
        {
            if (!configuration.ClassicOptInMigrated && this._classicOptInChoice is "on" or "off")
            {
                configuration.ClassicOptIn = this._classicOptInChoice == "on";
                configuration.ClassicOptInMigrated = true;
            }
            else
            {
                configuration.ClassicOptInMigrated = configuration.ClassicOptInMigrated || configuration.ClassicOptIn != this._initialClassicOptIn;
            }

            await this._edit!.SaveAsync(this.PersistenceContextProvider, this.PluginOperations, configuration, this._isActive).ConfigureAwait(true);
            this._initialClassicOptIn = configuration.ClassicOptIn;
            this._classicOptInChoice = configuration.ClassicOptInMigrated ? (configuration.ClassicOptIn ? "on" : "off") : string.Empty;

            this.ToastService.ShowSuccess(L("Saved Item Market settings.", "Đã lưu cài đặt Chợ vật phẩm."));
            await this.LoadAsync().ConfigureAwait(true);
        }
        catch (AdminOperationException ex)
        {
            this.ToastService.ShowError(ex.Message);
        }
        catch (Exception ex)
        {
            this.ToastService.ShowError(AdminHostError.ForHost(ex, this.Logger, "Error saving Item Market settings."));
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
