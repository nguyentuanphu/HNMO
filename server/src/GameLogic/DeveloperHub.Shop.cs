// <copyright file="DeveloperHub.Shop.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.GameLogic;

using System.Globalization;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;

/// <summary>
/// The licence shop (owner, 2026-11-28): the host buys or starts a trial on the License page; the hub signs the licence
/// once paid and the server picks it up by itself. Every hub call is a paid function call (owner, 2026-11-28: as few as
/// possible), so the server asks for the licence on a backoff (about 8 calls per purchase), keeps the package list for
/// 6 hours, and the host's "check now" works once in 30 seconds.
/// </summary>
public static partial class DeveloperHub
{
    /// <summary>The minimum host donation amount in VND.</summary>
    public const long MinimumDonateVnd = 10_000;

    /// <summary>The default minimum host donation amount in VND for Stripe card/wallet payments when the hub omits <c>minCardVnd</c>.</summary>
    public const long DefaultMinimumCardDonateVnd = 20_000;

    /// <summary>The maximum host donation amount in VND.</summary>
    public const long MaximumDonateVnd = 500_000_000;

    /// <summary>The most folders a licence allows at once (the hub's limit).</summary>
    public const int MaximumFolders = 50;

    /// <summary>How long the package list is kept.</summary>
    public static readonly TimeSpan PackageCacheAge = TimeSpan.FromHours(6);

    /// <summary>How often the host may refresh the package list by hand.</summary>
    public static readonly TimeSpan PackageRefreshLimit = TimeSpan.FromMinutes(5);

    /// <summary>How often the hub may be asked for an awaited licence outside the schedule (page opened, button).</summary>
    public static readonly TimeSpan ManualCheckLimit = TimeSpan.FromSeconds(30);

    /// <summary>How long a bank transfer's licence is awaited (the developer confirms the transfer by hand).</summary>
    public static readonly TimeSpan BankTransferWait = TimeSpan.FromDays(3);

    /// <summary>The wait between two asks while a bank transfer is confirmed, when the hub names none.</summary>
    public static readonly TimeSpan BankTransferPoll = TimeSpan.FromHours(1);

    /// <summary>The waits between the scheduled asks for an awaited licence; then the server stops asking.</summary>
    public static readonly IReadOnlyList<TimeSpan> PurchaseBackoff =
    [
        TimeSpan.FromSeconds(20), TimeSpan.FromSeconds(40), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2),
        TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(8), TimeSpan.FromMinutes(15),
    ];

    private static readonly Lock PackageLock = new();
    private static HubLicenceCatalogue? _packages;
    private static DateTime _packagesFetchedUtc;
    private static DateTime _packagesForcedUtc;

    /// <summary>Gets the hub's licence packages and its payment ways, from the 6-hour cache when it is fresh.</summary>
    /// <param name="force">Asks the hub even when the cache is fresh (at most once in <see cref="PackageRefreshLimit"/>).</param>
    /// <param name="nowUtc">The time now (tests); now when null.</param>
    /// <param name="client">The HTTP client (tests).</param>
    /// <returns>The catalogue; not <see cref="HubLicenceCatalogue.Ok"/> when the hub is off or didn't answer.</returns>
    public static async Task<HubLicenceCatalogue> GetPackagesAsync(bool force = false, DateTime? nowUtc = null, HttpClient? client = null)
    {
        var hub = Url;
        if (hub.Length == 0)
        {
            return new HubLicenceCatalogue(false, [], false, false, "Sending to the HNMO developer is off on this server.");
        }

        var now = nowUtc ?? DateTime.UtcNow;
        lock (PackageLock)
        {
            if (_packages is null && ReadState() is { PackagesJson: { } saved, PackagesFetchedUtc: { } savedAt } && ParseCatalogue(saved) is { } restored)
            {
                (_packages, _packagesFetchedUtc) = (restored, savedAt);
            }

            var fresh = _packages is not null && now - _packagesFetchedUtc < PackageCacheAge;
            var mayForce = force && now - _packagesForcedUtc >= PackageRefreshLimit;
            if (fresh && !mayForce)
            {
                return _packages!;
            }

            if (mayForce)
            {
                _packagesForcedUtc = now;
            }
        }

        try
        {
            var legacyQuery = LegacyMachineId.Length > 0 && !string.Equals(LegacyMachineId, MachineId, StringComparison.OrdinalIgnoreCase)
                ? $"&legacyMachine={Uri.EscapeDataString(LegacyMachineId)}"
                : string.Empty;
            var address = $"{hub}/api/licence-packages?machine={Uri.EscapeDataString(MachineId)}{legacyQuery}";
            using var response = await (client ?? DefaultClient).GetAsync(address).ConfigureAwait(false);
            var text = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || ParseCatalogue(text) is not { } catalogue)
            {
                return CachedOr(new HubLicenceCatalogue(false, [], false, false, $"The hub answered {(int)response.StatusCode}."));
            }

            lock (PackageLock)
            {
                (_packages, _packagesFetchedUtc) = (catalogue, now);
            }

            ChangeState(s =>
            {
                s.PackagesJson = text.Length <= 200_000 ? text : null;
                s.PackagesFetchedUtc = now;
            });
            return catalogue;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or InvalidOperationException)
        {
            return CachedOr(new HubLicenceCatalogue(false, [], false, false, $"The hub can't be reached: {ex.Message}"));
        }
    }

    /// <summary>Asks the hub for an awaited licence now (page opened, or the host's "I've paid" button), once in 30 seconds.</summary>
    /// <param name="nowUtc">The time now.</param>
    /// <param name="client">The HTTP client (tests).</param>
    /// <returns>The new licence file, if it arrived; null also when it is too soon to ask again.</returns>
    public static Task<string?> CheckPurchaseNowAsync(DateTime nowUtc, HttpClient? client = null)
    {
        if (ReadState().Purchase is not { } purchase || (purchase.LastCheckUtc is { } last && nowUtc - last < ManualCheckLimit))
        {
            return Task.FromResult<string?>(null);
        }

        return AskForPurchaseAsync(nowUtc, scheduled: false, client);
    }

    /// <summary>
    /// Whether the hourly round should ask for the answer of an open licence request: hourly in its first 6 hours, every
    /// 6 hours until day 7, then daily (owner, 2026-11-28: few hub calls).
    /// </summary>
    /// <param name="nowUtc">The time now.</param>
    /// <returns>Whether to ask now.</returns>
    public static bool IsRequestCheckDue(DateTime nowUtc)
    {
        if (ReadState().Request is not { Status: "open" } request)
        {
            return false;
        }

        if (request.NotBeforeUtc is { } notBefore && nowUtc < notBefore)
        {
            return false;
        }

        var age = nowUtc - (request.CheckBaseUtc ?? request.SentUtc);
        var every = age < TimeSpan.FromHours(6) ? TimeSpan.FromHours(1) : age < TimeSpan.FromDays(7) ? TimeSpan.FromHours(6) : TimeSpan.FromDays(1);

        // A little early is fine: the hourly round must not slip a whole period.
        return request.LastCheckUtc is not { } last || nowUtc - last >= every - TimeSpan.FromMinutes(5);
    }

    /// <summary>The longer of a wait and the hub's retryAfterSeconds (at most a day).</summary>
    private static TimeSpan AtLeast(TimeSpan wait, int? retryAfterSeconds) =>
        retryAfterSeconds is > 0 and <= 86_400 && TimeSpan.FromSeconds(retryAfterSeconds.Value) > wait ? TimeSpan.FromSeconds(retryAfterSeconds.Value) : wait;

    private static HubLicenceCatalogue CachedOr(HubLicenceCatalogue failure)
    {
        lock (PackageLock)
        {
            return _packages ?? failure;
        }
    }

    private static HubLicenceCatalogue? ParseCatalogue(string text)
    {
        try
        {
            if (JsonNode.Parse(text) is not JsonObject answer)
            {
                return null;
            }

            var packages = (answer["packages"] as JsonArray ?? []).OfType<JsonObject>().Select(ReadPackage).OfType<HubLicencePackage>()
                .OrderBy(p => p.Order).ThenBy(p => p.Id, StringComparer.Ordinal).ToList();
            var providers = answer["providers"] as JsonObject;
            var donate = ReadDonateSettings(answer["donate"]);
            return new HubLicenceCatalogue(true, packages, Flag(providers?["stripe"]), Flag(providers?["payos"]), string.Empty, Flag(providers?["bank"]), donate);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Starts a purchase: the hub answers with the payment page to open (stripe, payos), or with the bank transfer to make
    /// (bank: drawn as a VietQR on the License page); the licence comes by itself once paid.
    /// </summary>
    /// <param name="packageId">The package.</param>
    /// <param name="currency">vnd, aud or usd.</param>
    /// <param name="provider">stripe, payos or bank.</param>
    /// <param name="hostName">The host's name for the request, when the server has none yet.</param>
    /// <param name="hostContact">The host's contact for the request, when the server has none yet.</param>
    /// <param name="upgradeTo">For the upgrade add-on: the package to move up to.</param>
    /// <param name="toMachine">For the move and second-machine add-ons: the other computer's id (it gets the licence on its next request).</param>
    /// <param name="client">The HTTP client (tests).</param>
    /// <returns>The payment page or bank transfer, or the EN/VI reason it couldn't start.</returns>
    public static async Task<HubCheckout> StartCheckoutAsync(string packageId, string currency, string provider, string hostName, string hostContact, string? upgradeTo = null, string? toMachine = null, HttpClient? client = null)
    {
        var request = await EnsureRequestAsync(hostName, hostContact, client).ConfigureAwait(false);
        if (request is null)
        {
            return new HubCheckout(null, null, "The HNMO developer's hub can't be reached; try again in a minute.", "Không kết nối được hub của nhà phát triển HNMO; thử lại sau một phút.");
        }

        var message = new JsonObject
        {
            ["request"] = request.Id,
            ["token"] = request.Token,
            ["packageId"] = packageId,
            ["currency"] = currency,
            ["provider"] = provider,
        };
        if (!string.IsNullOrWhiteSpace(upgradeTo))
        {
            message["upgradeTo"] = upgradeTo.Trim();
        }

        if (!string.IsNullOrWhiteSpace(toMachine))
        {
            message["toMachine"] = toMachine.Trim().ToLowerInvariant();
        }

        var (ok, answer, en, vi) = await PostAsync("api/licence-checkout", message, client).ConfigureAwait(false);
        var order = answer?["order"] is JsonValue o && o.TryGetValue<string>(out var id) ? id : string.Empty;
        if (ok && provider == "bank" && ReadBankTransfer(answer, order) is { } bank)
        {
            var retry = AtLeast(BankTransferPoll, answer?["retryAfterSeconds"] is JsonValue r && r.TryGetValue<int>(out var seconds) ? seconds : null);
            BeginWaiting(packageId, order, provider, retry, bank);
            return new HubCheckout(null, bank, "Transfer the exact amount with this note. The plan arrives after the HNMO developer confirms the transfer (usually within a few hours).", "Chuyển đúng số tiền với nội dung này. Gói sẽ về sau khi nhà phát triển HNMO xác nhận chuyển khoản (thường trong vài giờ).");
        }

        if (!ok && ReadRefusal(answer) is { } refusal)
        {
            return refusal;
        }

        if (!ok || answer?["url"] is not JsonValue urlValue || !urlValue.TryGetValue<string>(out var url)
            || !Uri.TryCreate(url, UriKind.Absolute, out var page) || page.Scheme != Uri.UriSchemeHttps)
        {
            return new HubCheckout(null, null, ok ? "The hub gave no payment page." : en, ok ? "Hub không trả trang thanh toán." : vi);
        }

        BeginWaiting(packageId, order, provider, null, null);
        return new HubCheckout(page.ToString(), null, "The payment page opens in a new tab. The plan arrives here by itself once paid.", "Trang thanh toán mở trong tab mới. Gói sẽ tự về đây khi thanh toán xong.");
    }

    /// <summary>
    /// Starts a host donation checkout against <c>POST api/donate-checkout</c>; never creates or alters any licence state.
    /// </summary>
    /// <param name="amountVnd">Whole VND amount (&gt;= 10,000, or &gt;= the hub card minimum for Stripe).</param>
    /// <param name="provider">payos, bank, or stripe.</param>
    /// <param name="hostName">Unused; kept for signature compatibility. Donations never create a licence request.</param>
    /// <param name="hostContact">Unused; kept for signature compatibility. Donations never create a licence request.</param>
    /// <param name="client">The HTTP client (tests).</param>
    /// <returns>The payment page/QR or bank transfer details, or an EN/VI refusal.</returns>
    public static async Task<HubCheckout> StartDonationCheckoutAsync(long amountVnd, string provider, string hostName, string hostContact, HttpClient? client = null)
    {
        _ = hostName;
        _ = hostContact;

        if (amountVnd < MinimumDonateVnd || amountVnd > MaximumDonateVnd)
        {
            return AmountTooSmallCheckout(MinimumDonateVnd);
        }

        if (provider is not ("payos" or "bank" or "stripe"))
        {
            return new HubCheckout(null, null, "Unsupported donation method.", "Phương thức ủng hộ không hợp lệ.", "provider");
        }

        var minCardVnd = CurrentMinimumCardDonateVnd();
        if (provider == "stripe" && amountVnd < minCardVnd)
        {
            return AmountTooSmallCheckout(minCardVnd);
        }

        var message = new JsonObject
        {
            ["amount"] = amountVnd,
            ["currency"] = "vnd",
            ["provider"] = provider,
        };
        if (ReadState().Request is { Id.Length: > 0, Token.Length: > 0 } existing)
        {
            message["request"] = existing.Id;
            message["token"] = existing.Token;
        }

        var (ok, answer, en, vi) = await PostAsync("api/donate-checkout", message, client).ConfigureAwait(false);
        var order = answer?["order"] is JsonValue o && o.TryGetValue<string>(out var id) ? id : string.Empty;
        if (ok && provider == "bank" && ReadBankTransfer(answer, order) is { } bank)
        {
            return new HubCheckout(null, bank, "Transfer the amount with this reference.", "Chuyển khoản đúng số tiền kèm nội dung tham chiếu này.");
        }

        if (!ok && ReadDonationRefusal(answer, provider, minCardVnd) is { } refusal)
        {
            return refusal;
        }

        var qrCode = answer?["qrCode"] is JsonValue qrVal && qrVal.TryGetValue<string>(out var qrText) && !string.IsNullOrWhiteSpace(qrText)
            ? qrText.Trim()
            : null;
        var validUrl = answer?["url"] is JsonValue urlValue
            && urlValue.TryGetValue<string>(out var url)
            && Uri.TryCreate(url, UriKind.Absolute, out var page)
            && page.Scheme == Uri.UriSchemeHttps
                ? page.ToString()
                : null;

        if (!ok || (validUrl is null && (provider != "payos" || qrCode is null)))
        {
            return new HubCheckout(null, null, ok ? "The hub gave no payment page." : en, ok ? "Hub không trả trang thanh toán." : vi);
        }

        return new HubCheckout(validUrl, null, "Donation checkout started.", "Đã tạo giao dịch ủng hộ.", QrCode: qrCode);
    }

    private static long CurrentMinimumCardDonateVnd()
    {
        lock (PackageLock)
        {
            return _packages?.Donate?.EffectiveMinCardVnd ?? DefaultMinimumCardDonateVnd;
        }
    }

    private static long? ReadValidDonateAmount(JsonNode? node) =>
        node is JsonValue v && v.TryGetValue<long>(out var amount) && amount >= MinimumDonateVnd && amount <= MaximumDonateVnd
            ? amount
            : null;

    private static HubCheckout AmountTooSmallCheckout(long minVnd, string code = "amount")
    {
        var en = minVnd.ToString("N0", CultureInfo.InvariantCulture);
        var vi = en.Replace(',', '.');
        return new HubCheckout(null, null, $"Enter an amount of at least {en} VND.", $"Hãy nhập số tiền từ {vi} VND trở lên.", code);
    }

    private static HubCheckout? ReadDonationRefusal(JsonNode? answer, string provider, long minCardVnd)
    {
        var code = answer?["error"] is JsonValue e && e.TryGetValue<string>(out var c) ? c : string.Empty;
        return code switch
        {
            "donation-disabled" or "method-disabled" => new HubCheckout(null, null, "This donation method is currently turned off on the HNMO hub.", "Phương thức ủng hộ này hiện đang tắt trên hub HNMO.", code),
            "offline" => new HubCheckout(null, null, "This donation payment provider is not configured on the HNMO hub yet.", "Kênh thanh toán ủng hộ này chưa được cấu hình trên hub HNMO.", code),
            "amount" or "card-minimum" => AmountTooSmallCheckout(ReadValidDonateAmount(answer?["minCardVnd"]) ?? (provider == "stripe" ? minCardVnd : MinimumDonateVnd), code),
            "busy" => new HubCheckout(null, null, "The hub is busy; try again in a moment.", "Hub đang bận; hãy thử lại sau giây lát.", code),
            _ => null,
        };
    }

    private static HubDonateSettings? ReadDonateSettings(JsonNode? node)
    {
        if (node is not JsonObject obj || obj["enabled"] is not JsonValue enVal || !enVal.TryGetValue<bool>(out var enabled))
        {
            return null;
        }

        if (obj["methods"] is not JsonObject methodsObj)
        {
            return null;
        }

        var methods = new HubDonateMethods(Flag(methodsObj["qr"]), Flag(methodsObj["transfer"]), Flag(methodsObj["other"]));
        var amounts = new List<long>();
        if (obj["amounts"] is JsonArray amountArray)
        {
            foreach (var item in amountArray)
            {
                if (item is JsonValue av && av.TryGetValue<long>(out var amount) && amount >= MinimumDonateVnd && amount <= MaximumDonateVnd && !amounts.Contains(amount))
                {
                    amounts.Add(amount);
                }
            }
        }

        static HubLocalizedText? ReadLocalized(JsonNode? field)
        {
            if (field is not JsonObject textObj)
            {
                return null;
            }

            var en = textObj["en"] is JsonValue e && e.TryGetValue<string>(out var es) ? es.Trim() : string.Empty;
            var vi = textObj["vi"] is JsonValue v && v.TryGetValue<string>(out var vs) ? vs.Trim() : string.Empty;
            return en.Length > 0 && vi.Length > 0 ? new HubLocalizedText(en, vi) : null;
        }

        var stripTitle = ReadLocalized(obj["stripTitle"]);
        var stripMessage = ReadLocalized(obj["stripMessage"]);
        var buttonLabel = ReadLocalized(obj["buttonLabel"]);
        var thankYou = ReadLocalized(obj["thankYou"]);
        if (stripTitle is null || stripMessage is null || buttonLabel is null || thankYou is null)
        {
            return null;
        }

        var minCardVnd = ReadValidDonateAmount(obj["minCardVnd"]) ?? DefaultMinimumCardDonateVnd;
        return new HubDonateSettings(enabled, methods, amounts, stripTitle, stripMessage, buttonLabel, thankYou, minCardVnd);
    }

    /// <summary>The hub's own refusal of a checkout (an error code), in English and Vietnamese; null for any other answer.</summary>
    private static HubCheckout? ReadRefusal(JsonNode? answer)
    {
        static int? Int(JsonNode? node) => node is JsonValue v && v.TryGetValue<int>(out var n) ? n : null;
        var code = answer?["error"] is JsonValue e && e.TryGetValue<string>(out var c) ? c : string.Empty;
        switch (code)
        {
            case "folder-capacity":
                var current = Int(answer?["current"]);
                var remaining = Math.Max(0, Int(answer?["remaining"]) ?? 0);
                var max = Int(answer?["max"]) ?? MaximumFolders;
                return new HubCheckout(
                    null,
                    null,
                    remaining == 0
                        ? $"This computer can run at most {max} folders and the plan has reached it (or the rest is already reserved by an unpaid order). Nothing was charged."
                        : $"A plan can run at most {max} folders at once{(current is { } n ? $" (now {n})" : string.Empty)}; you can add {remaining} more, not as many as this package. Nothing was charged.",
                    remaining == 0
                        ? $"Một máy chạy tối đa {max} folder và gói đã đủ (hoặc phần còn lại đang được giữ cho một đơn chưa trả). Chưa bị trừ tiền."
                        : $"Một gói chạy tối đa {max} folder cùng lúc{(current is { } m ? $" (hiện {m})" : string.Empty)}; chỉ thêm được {remaining} folder nữa, ít hơn gói này. Chưa bị trừ tiền.",
                    code,
                    remaining);
            case "addon-provider":
                return new HubCheckout(null, null, "Add-ons are paid by card or bank transfer; PayOS is not offered for them yet.", "Gói thêm chỉ trả bằng thẻ hoặc chuyển khoản ngân hàng; chưa dùng được PayOS cho gói thêm.", code);
            case "busy":
                return new HubCheckout(null, null, "The shop is busy; try again in a moment.", "Cửa hàng đang bận; hãy thử lại sau giây lát.", code);
            case "checkout-closed":
                return new HubCheckout(null, null, "That payment page is closed. Start a new purchase.", "Trang thanh toán đó đã đóng. Hãy mua lại từ đầu.", code);
            case "no licence":
                return new HubCheckout(null, null, "Add-ons are for computers on a paid plan.", "Gói thêm dành cho máy đang dùng gói trả phí.", code);
            case "feature-disabled":
                return new HubCheckout(null, null, "This feature or add-on is currently disabled by developer policy. Nothing was charged.", "Tính năng hoặc gói này hiện đã bị tắt theo chính sách nhà phát triển. Chưa bị trừ tiền.", code);
            default:
                return null;
        }
    }

    private static HubBankTransfer? ReadBankTransfer(JsonNode? answer, string order)
    {
        static string Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : string.Empty;
        if (answer?["bank"] is not JsonObject bank || answer["amount"] is not JsonValue a || !a.TryGetValue<long>(out var amount) || amount <= 0)
        {
            return null;
        }

        var bin = Text(bank["bin"]);
        var account = Text(bank["account"]);
        var note = Text(answer["note"]);
        return bin.Length is >= 6 and <= 8 && bin.All(char.IsAsciiDigit) && account.Length is > 0 and <= 19 && account.All(char.IsAsciiLetterOrDigit) && note.Length is > 0 and <= 50
            ? new HubBankTransfer(bin, Text(bank["name"]), account, Text(bank["accountName"]), amount, note, order)
            : null;
    }

    /// <summary>Starts the free trial (once per computer); the hub issues it at once.</summary>
    /// <param name="hostName">The host's name for the request, when the server has none yet.</param>
    /// <param name="hostContact">The host's contact for the request, when the server has none yet.</param>
    /// <param name="client">The HTTP client (tests).</param>
    /// <returns>The trial licence file when issued, and the EN/VI answer.</returns>
    public static async Task<(string? Licence, string En, string Vi)> StartTrialAsync(string hostName, string hostContact, HttpClient? client = null)
    {
        var request = await EnsureRequestAsync(hostName, hostContact, client).ConfigureAwait(false);
        if (request is null)
        {
            return (null, "The HNMO developer's hub can't be reached; try again in a minute.", "Không kết nối được hub của nhà phát triển HNMO; thử lại sau một phút.");
        }

        var (ok, answer, en, vi) = await PostAsync("api/licence-trial", new JsonObject { ["request"] = request.Id, ["token"] = request.Token }, client).ConfigureAwait(false);
        KeepAutoErrorKey(answer);
        if (ok && answer?["status"]?.GetValue<string>() == "issued" && answer["licence"] is JsonValue file && file.TryGetValue<string>(out var licence))
        {
            ChangeState(s => s.TrialUsed = true);
            return (licence, "The free days of the paid plan have started.", "Đã bắt đầu những ngày miễn phí của gói trả phí.");
        }

        if (answer?["error"]?.GetValue<string>() is "trial used" or "used")
        {
            ChangeState(s => s.TrialUsed = true);
            return (null, "This computer already had its free trial.", "Máy này đã dùng thử miễn phí rồi.");
        }

        return (null, en, vi);
    }

    /// <summary>
    /// The scheduled ask for an awaited licence: only when it is due (<see cref="PurchaseBackoff"/>, or the hub's
    /// <c>retryAfterSeconds</c>); after the last step the server stops asking (the hourly round and the page still do).
    /// </summary>
    /// <param name="nowUtc">The time now.</param>
    /// <param name="client">The HTTP client (tests).</param>
    /// <returns>The new licence file, if it arrived.</returns>
    public static Task<string?> PollPurchaseAsync(DateTime nowUtc, HttpClient? client = null)
    {
        if (ReadState().Purchase is not { } purchase || nowUtc < purchase.NextCheckUtc)
        {
            return Task.FromResult<string?>(null);
        }

        return AskForPurchaseAsync(nowUtc, scheduled: true, client);
    }

    private static async Task<string?> AskForPurchaseAsync(DateTime nowUtc, bool scheduled, HttpClient? client)
    {
        var answer = await FetchAnswerAsync(client).ConfigureAwait(false);
        var purchase = ReadState().Purchase;
        if (purchase is null)
        {
            return null;
        }

        // An answer about another order (an older purchase, another request) is not this purchase's: it is not used.
        var otherOrder = answer.OrderId is { Length: > 0 } named && purchase.Order.Length > 0 && named != purchase.Order;
        if (!otherOrder && answer.Status == "issued" && answer.Licence is { } licence && IsPurchasedLicence(licence, purchase, answer))
        {
            if (!MayReplace(LicenceFile, licence))
            {
                // Another path installed it already.
                ChangeState(s => s.Purchase = null);
                return null;
            }

            // The waiting ends only once the licence is installed (CompletePurchase); until then it is offered again, not asked for every tick.
            ChangeState(s =>
            {
                if (s.Purchase is { } p)
                {
                    p.HubStatus = "issued";
                    p.LastCheckUtc = nowUtc;
                    p.NextCheckUtc = nowUtc + TimeSpan.FromMinutes(5);
                }
            });
            return licence;
        }

        ChangeState(s =>
        {
            if (s.Purchase is not { } p)
            {
                return;
            }

            p.LastCheckUtc = nowUtc;
            if (!otherOrder && (answer.Status == "none" || answer.OrderStatus is "cancelled" or "expired" or "refunded" or "failed"))
            {
                // Definite "no order" or terminal failure: stop polling immediately instead of retrying forever.
                s.Purchase = null;
                return;
            }

            if (!otherOrder && answer.OrderStatus is { Length: > 0 } hubStatus)
            {
                p.HubStatus = hubStatus;
            }

            if (p.HubStatus == "needs-review")
            {
                // Money arrived but the hub could not issue it: the developer decides by hand; ask slowly, and keep the notice.
                p.NextCheckUtc = nowUtc + AtLeast(TimeSpan.FromMinutes(10), answer.RetryAfterSeconds);
                return;
            }

            if (!scheduled)
            {
                return;
            }

            if (p.Provider == "bank")
            {
                // The developer confirms a transfer by hand: ask hourly (or as the hub says) for 3 days.
                if (nowUtc - p.StartedUtc >= BankTransferWait)
                {
                    s.Purchase = null;
                }
                else
                {
                    p.NextCheckUtc = nowUtc + AtLeast(BankTransferPoll, answer.RetryAfterSeconds);
                }

                return;
            }

            p.Attempts++;
            if (p.Attempts >= PurchaseBackoff.Count)
            {
                // The schedule is over; the hourly round asks while the request is open, and the host's button still works.
                s.Purchase = null;
                return;
            }

            // The hub's retryAfterSeconds is a minimum, never a reason to ask sooner than the schedule.
            p.NextCheckUtc = nowUtc + AtLeast(PurchaseBackoff[p.Attempts], answer.RetryAfterSeconds);
        });
        return null;
    }

    /// <summary>
    /// Whether an issued licence is the one this purchase waits for: another licence id than the one in use when it began (a
    /// plan, a move), or, when the hub names this purchase's order, the same id with a newer revision (an add-on, a renewal).
    /// </summary>
    private static bool IsPurchasedLicence(string licence, DeveloperHubPurchase purchase, HubLicenceAnswer answer)
    {
        var id = LicenceIdOf(licence);
        if (id is null)
        {
            return false;
        }

        if (id != purchase.PreviousLicenceId)
        {
            return answer.OrderStatus is null or "issued";
        }

        var named = answer.OrderId is { Length: > 0 } && answer.OrderId == purchase.Order && answer.OrderStatus == "issued";
        return named && (LicenceRevisionOf(licence) ?? 0) > purchase.PreviousRevision;
    }

    /// <summary>The revision a licence file carries (it counts the hub's changes to one licence); null for a licence without one.</summary>
    /// <param name="licenceFile">The licence file's text.</param>
    /// <returns>The revision, or null.</returns>
    public static int? LicenceRevisionOf(string? licenceFile)
    {
        if (string.IsNullOrWhiteSpace(licenceFile))
        {
            return null;
        }

        try
        {
            using var file = JsonDocument.Parse(licenceFile);
            var payload = Convert.FromBase64String(file.RootElement.GetProperty("payload").GetString() ?? string.Empty);
            using var body = JsonDocument.Parse(payload);
            return body.RootElement.TryGetProperty("revision", out var revision) && revision.ValueKind == JsonValueKind.Number && revision.TryGetInt32(out var n) ? n : null;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Whether a licence the hub sent may replace the one in use: another licence id may (a new plan, a move); the same id only with a
    /// higher revision, so an old answer never brings back older folders or players.
    /// </summary>
    /// <param name="current">The licence file in use, if any.</param>
    /// <param name="candidate">The licence file the hub sent.</param>
    /// <returns>Whether to install it.</returns>
    public static bool MayReplace(string? current, string candidate)
    {
        var id = LicenceIdOf(candidate);
        if (id is null || LicenceIdOf(current) != id)
        {
            return true;
        }

        return (LicenceRevisionOf(candidate) ?? 0) > (LicenceRevisionOf(current) ?? 0);
    }

    /// <summary>The licence of the awaited purchase is installed: the waiting ends.</summary>
    public static void CompletePurchase() => ChangeState(s => s.Purchase = null);

    /// <summary>For tests: forgets the package list kept in memory.</summary>
    internal static void ResetShopCache()
    {
        lock (PackageLock)
        {
            (_packages, _packagesFetchedUtc, _packagesForcedUtc) = (null, default, default);
        }
    }

    /// <summary>Stops waiting for a purchase (the host cancelled the payment).</summary>
    public static void StopWaiting() => ChangeState(s => s.Purchase = null);

    private static void BeginWaiting(string packageId, string order, string provider, TimeSpan? firstWait, HubBankTransfer? bank)
    {
        var previous = LicenceIdOf(LicenceFile);
        var previousRevision = LicenceRevisionOf(LicenceFile) ?? 0;
        var now = DateTime.UtcNow;
        ChangeState(s =>
        {
            s.Purchase = new DeveloperHubPurchase
            {
                PackageId = packageId,
                Order = order,
                Provider = provider,
                StartedUtc = now,
                PreviousLicenceId = previous,
                PreviousRevision = previousRevision,
                NextCheckUtc = now + (firstWait ?? PurchaseBackoff[0]),
                Bank = bank,
            };

            // The request's answer is asked for on its schedule again, from now.
            if (s.Request is { } request)
            {
                request.CheckBaseUtc = now;
                request.LastCheckUtc = null;
            }
        });
    }

    /// <summary>The licence request purchases and trials are tied to; one is made silently when there is none.</summary>
    private static async Task<DeveloperHubRequest?> EnsureRequestAsync(string hostName, string hostContact, HttpClient? client)
    {
        if (ReadState().Request is { Id.Length: > 0, Token.Length: > 0 } existing)
        {
            return existing;
        }

        var state = ReadState();
        var name = FirstNonEmpty(state.HostName, hostName, "HNMO host");
        var contact = FirstNonEmpty(state.HostContact, hostContact, string.Empty);
        var (ok, _, _) = await RequestLicenceAsync(name, contact, 0, "Licence shop", client).ConfigureAwait(false);
        return ok ? ReadState().Request : null;
    }

    private static string FirstNonEmpty(params string[] values) => values.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v))?.Trim() ?? string.Empty;

    private static bool Flag(JsonNode? node) => node is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;

    private static HubLicencePackage? ReadPackage(JsonObject p)
    {
        static string Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : string.Empty;
        static int Number(JsonNode? node) => node is JsonValue v && v.TryGetValue<int>(out var n) ? n : 0;

        var id = Text(p["id"]);
        var kind = Text(p["kind"]);
        if (id.Length == 0 || kind is not ("plan" or "trial" or "addon"))
        {
            return null;
        }

        var name = p["name"] as JsonObject;
        var description = p["description"] as JsonObject;
        var prices = new Dictionary<string, long>(StringComparer.Ordinal);
        if (p["prices"] is JsonObject priceList)
        {
            foreach (var (currency, amount) in priceList)
            {
                if (currency is "vnd" or "aud" or "usd" && amount is JsonValue a && a.TryGetValue<long>(out var value) && value > 0)
                {
                    prices[currency] = value;
                }
            }
        }

        var seasons = (p["seasons"] as JsonArray ?? []).Select(Text).Where(s => s is "s6" or "s9" or "arena").Distinct().ToList();
        var durationDays = p["durationDays"] is JsonValue d && d.TryGetValue<int>(out var days) && days > 0 ? days : (int?)null;
        var addon = Text(p["addon"]);
        var features = ReadPackageFeatures(p, addon);
        var package = new HubLicencePackage(
            id,
            kind,
            FirstNonEmpty(Text(name?["en"]), id),
            FirstNonEmpty(Text(name?["vi"]), Text(name?["en"]), id),
            Text(description?["en"]),
            FirstNonEmpty(Text(description?["vi"]), Text(description?["en"])),
            Number(p["maxPlayers"]),
            Number(p["addPlayers"]),
            seasons,
            FirstNonEmpty(Text(p["billing"]), "once"),
            durationDays,
            prices,
            Flag(p["highlight"]),
            Number(p["order"]),
            addon,
            Number(p["addFolders"]) is var folders && folders is > 0 and <= 50 ? folders : 0,
            features);
        return package with { IsFeatureDisabled = package.HasKilledFeature(EvaluateFeaturePolicy()) };
    }

    private static List<string> ReadPackageFeatures(JsonObject p, string addon)
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void AddNormalized(string? raw)
        {
            if (result.Count >= HNMO.Security.Core.SecurityLicenseParser.MaxFeatureCount)
            {
                return;
            }

            var normalized = FeatureGateCatalog.NormalizeFeatureId(raw);
            if (normalized is not null && seen.Add(normalized))
            {
                result.Add(normalized);
            }
        }

        if (p["features"] is JsonArray featureArray)
        {
            foreach (var item in featureArray)
            {
                if (item is JsonValue v && v.TryGetValue<string>(out var raw))
                {
                    AddNormalized(raw);
                }
            }
        }

        if (p["featureKey"] is JsonValue fk && fk.TryGetValue<string>(out var keyText))
        {
            AddNormalized(keyText);
        }

        if (p["featureGate"] is JsonValue fg && fg.TryGetValue<string>(out var gateText))
        {
            AddNormalized(gateText);
        }

        if (addon.StartsWith("feature:", StringComparison.OrdinalIgnoreCase))
        {
            AddNormalized(addon["feature:".Length..]);
        }

        return result;
    }

    internal static void ResetPackagesCache()
    {
        lock (PackageLock)
        {
            _packages = null;
            _packagesFetchedUtc = default;
            _packagesForcedUtc = default;
        }
    }
}
