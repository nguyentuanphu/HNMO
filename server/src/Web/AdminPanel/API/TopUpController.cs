// <copyright file="TopUpController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using HNMO.Interfaces;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

/// <summary>
/// Top-ups by bank transfer (the "Bank top-up" plug-in): what the web game's top-up page shows, and the
/// webhooks of Casso and SePay, which report incoming transfers. No login: the page is public, and the
/// webhooks prove themselves with the keys set in the plug-in, compared in constant time.
/// </summary>
[Route("api/topup/")]
[AllowAnonymous]
[RequiresHubFeature("payments-vip:bank-topups", allowDisabledJsonOnAnonymousGet: true)]
public class TopUpController : Controller
{
    private readonly IPersistenceContextProvider _contextProvider;
    private readonly BankTopUpService _topUps;
    private readonly ILogger<TopUpController> _logger;

    /// <summary>
    /// Initializes a new instance of the <see cref="TopUpController"/> class.
    /// </summary>
    /// <param name="contextProvider">The persistence context provider.</param>
    /// <param name="topUps">The top-up service.</param>
    /// <param name="logger">The logger.</param>
    public TopUpController(IPersistenceContextProvider contextProvider, BankTopUpService topUps, ILogger<TopUpController> logger)
    {
        this._contextProvider = contextProvider;
        this._topUps = topUps;
        this._logger = logger;
    }

    /// <summary>
    /// What the top-up page shows: the bank accounts, the rate and the transfer word. Never the keys.
    /// </summary>
    /// <returns>The public top-up information; <c>enabled: false</c> when it's off.</returns>
    [HttpGet("info")]
    public async Task<IActionResult> InfoAsync()
    {
        this.Response.Headers.CacheControl = "no-cache";
        var config = await this.ReadAsync().ConfigureAwait(false);
        if (!BankTopUpPlugIn.IsOffered(config))
        {
            return this.Json(new { enabled = false });
        }

        var accounts = config.UsableAccounts();
        return this.Json(new
        {
            enabled = true,
            accountName = config.HolderOf(accounts[0]),
            banks = accounts.Select(a => new
            {
                code = VietnameseBanks.CodeOf(a.Bin),
                name = VietnameseBanks.NameOf(a.Bin),
                bin = a.Bin,
                account = a.Number.Trim(),
                holder = config.HolderOf(a),
            }).ToList(),
            vndPerCoin = config.VndPerCoin,
            minimumVnd = config.MinimumVnd,
            maximumVnd = BankTopUpService.MaximumVnd,
            coinType = config.CoinType.ToString(),
            prefix = config.TransferPrefix.Trim(),
            codes = true,
        });
    }

    /// <summary>
    /// A player asks for a top-up: { account, amount, bin, number, ticket }. Answers the transfer code to write in the
    /// message; the coins are added when Casso/SePay report the transfer or the host confirms it on the admin panel.
    /// The ticket (16-100 characters the browser made up) lets the same browser follow it; only its hash is kept.
    /// </summary>
    /// <param name="body">The body.</param>
    /// <returns>The top-up, or why not.</returns>
    [HttpPost("pending")]
    public async Task<IActionResult> PendingAsync([FromBody] JsonElement body)
    {
        this.Response.Headers.CacheControl = "no-store";
        var ticket = body.ValueKind == JsonValueKind.Object ? Text(body, "ticket") : string.Empty;
        if (ticket.Length is < 16 or > 100 || !ticket.All(char.IsAsciiLetterOrDigit))
        {
            return this.BadRequest(new { error = "ticket" });
        }

        if (!IsHere)
        {
            return this.StatusCode(StatusCodes.Status503ServiceUnavailable, new { error = "sharedHost" });
        }

        // The Shared Host answers for every season; the website says which one the player looks at.
        var season = HnmoSeasonInstance.IsStandaloneSharedHostEnabled() && this.Request.Query["season"].ToString() is { Length: > 0 } asked
            ? HnmoSeasonInstance.Parse(asked)
            : null;
        var config = await this.ReadAsync().ConfigureAwait(false);
        var (result, topUp) = await this._topUps.CreatePendingAsync(Text(body, "account"), Number(body, "amount"), Text(body, "bin"), Text(body, "number"), config, ticket, this.HttpContext.RequestAborted, season).ConfigureAwait(false);
        if (topUp is null || config is null)
        {
            var error = result.ToString();
            return result == BankTopUpCreateResult.TooMany ? this.StatusCode(StatusCodes.Status429TooManyRequests, new { error }) : this.BadRequest(new { error });
        }

        return this.Json(Describe(topUp, config));
    }

    /// <summary>The top-ups a browser follows: ?t=ticket1,ticket2 (at most 10).</summary>
    /// <param name="t">The tickets, comma separated.</param>
    /// <returns>The top-ups, newest first.</returns>
    [HttpGet("status")]
    [OpenWhileClosing]
    public async Task<IActionResult> StatusAsync([FromQuery] string? t)
    {
        this.Response.Headers.CacheControl = "no-store";
        var tickets = (t ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var config = await this.ReadForPaymentAsync().ConfigureAwait(false) ?? new BankTopUpConfiguration();
        return this.Json(new { topUps = this._topUps.Pending.ForTickets(tickets).Select(p => Describe(p, config)).ToList() });
    }

    /// <summary>
    /// Casso's webhook: header "secure-token", body { error, data: [ { id, tid, description, amount, … } ] }.
    /// Answers 200 with { success: true } once handled, so Casso doesn't send it again.
    /// </summary>
    /// <param name="body">The body.</param>
    /// <returns>The answer.</returns>
    [HttpPost("casso")]
    [OpenWhileClosing]
    public async Task<IActionResult> CassoAsync([FromBody] JsonElement body)
    {
        if (!IsHere)
        {
            // The service sends it again, then it reaches the Shared Host.
            return this.StatusCode(StatusCodes.Status503ServiceUnavailable, new { success = false });
        }

        var config = await this.ReadForPaymentAsync().ConfigureAwait(false);
        var protector = this.HttpContext.RequestServices.GetService(typeof(HNMO.Interfaces.IWebhookSecretProtector)) as HNMO.Interfaces.IWebhookSecretProtector;
        if (config is null
            || !HNMO.Interfaces.WebhookSecretProtection.TryUnprotect(config.CassoSecureToken, HNMO.Interfaces.WebhookSecretProtection.BankTopUpCassoContext, out var cassoToken, protector)
            || !SameSecret(this.Request.Headers["secure-token"].ToString(), cassoToken))
        {
            return this.Unauthorized(new { success = false });
        }

        if (body.ValueKind != JsonValueKind.Object || !body.TryGetProperty("data", out var data))
        {
            return this.BadRequest(new { success = false });
        }

        // An array of transactions (one element per new transaction); an object is taken as one.
        var transactions = data.ValueKind == JsonValueKind.Array ? data.EnumerateArray().ToList() : [data];
        var anyFailed = false;
        foreach (var transaction in transactions)
        {
            var amount = Number(transaction, "amount");
            if (amount <= 0)
            {
                continue; // money going out
            }

            var recipient = Text(transaction, "bankSubAccId") is { Length: > 0 } subAcc ? subAcc : Text(transaction, "accountNumber");
            var transfer = new BankTransfer("casso", Text(transaction, "id"), Text(transaction, "tid") is { Length: > 0 } tid ? tid : Text(transaction, "reference"), amount, Text(transaction, "description"), recipient, "VND");
            if (await this.TryHandleHostEscrowAsync(transfer, this.HttpContext.RequestAborted).ConfigureAwait(false))
            {
                continue;
            }

            var res = await this._topUps.CreditAsync(transfer, config, this.HttpContext.RequestAborted).ConfigureAwait(false);
            if (!IsHandledOrParked(res))
            {
                anyFailed = true;
            }
        }

        return anyFailed
            ? this.StatusCode(StatusCodes.Status422UnprocessableEntity, new { success = false })
            : this.Ok(new { success = true });
    }

    /// <summary>
    /// SePay's webhook: header "Authorization: Apikey KEY", body { id, transferType, transferAmount, content, referenceCode, … }.
    /// Answers 201 with { success: true } once handled (SePay counts only that as delivered).
    /// </summary>
    /// <param name="body">The body.</param>
    /// <returns>The answer.</returns>
    [HttpPost("sepay")]
    [OpenWhileClosing]
    public async Task<IActionResult> SepayAsync([FromBody] JsonElement body)
    {
        if (!IsHere)
        {
            return this.StatusCode(StatusCodes.Status503ServiceUnavailable, new { success = false });
        }

        var config = await this.ReadForPaymentAsync().ConfigureAwait(false);
        var authorization = this.Request.Headers.Authorization.ToString();
        const string scheme = "Apikey ";
        var key = authorization.StartsWith(scheme, StringComparison.OrdinalIgnoreCase) ? authorization[scheme.Length..].Trim() : string.Empty;
        var protector = this.HttpContext.RequestServices.GetService(typeof(HNMO.Interfaces.IWebhookSecretProtector)) as HNMO.Interfaces.IWebhookSecretProtector;
        if (config is null
            || !HNMO.Interfaces.WebhookSecretProtection.TryUnprotect(config.SepayApiKey, HNMO.Interfaces.WebhookSecretProtection.BankTopUpSepayContext, out var sepayKey, protector)
            || !SameSecret(key, sepayKey))
        {
            return this.Unauthorized(new { success = false });
        }

        if (body.ValueKind != JsonValueKind.Object)
        {
            return this.BadRequest(new { success = false });
        }

        if (string.Equals(Text(body, "transferType"), "in", StringComparison.OrdinalIgnoreCase))
        {
            var recipient = Text(body, "accountNumber");
            var transfer = new BankTransfer("sepay", Text(body, "id"), Text(body, "referenceCode"), Number(body, "transferAmount"), Text(body, "content"), recipient, "VND");
            if (!await this.TryHandleHostEscrowAsync(transfer, this.HttpContext.RequestAborted).ConfigureAwait(false))
            {
                var res = await this._topUps.CreditAsync(transfer, config, this.HttpContext.RequestAborted).ConfigureAwait(false);
                if (!IsHandledOrParked(res))
                {
                    return this.StatusCode(StatusCodes.Status422UnprocessableEntity, new { success = false });
                }
            }
        }

        return this.StatusCode(StatusCodes.Status201Created, new { success = true });
    }

    /// <summary>Gets a value indicating whether this program keeps the top-ups; a season next to a Shared Host doesn't.</summary>
    private static bool IsHere => HnmoStateOwnership.IsSectionWritableHere(HnmoStateOwnership.PaidTopUpsSection);

    private static bool IsHandledOrParked(BankTopUpResult result) =>
        result is BankTopUpResult.Credited
            or BankTopUpResult.AlreadyCredited
            or BankTopUpResult.BelowMinimum
            or BankTopUpResult.BelowRequested
            or BankTopUpResult.AccountNotFound
            or BankTopUpResult.NoAccountInMessage
            or BankTopUpResult.WrongRecipientOrCurrency
            or BankTopUpResult.MissingTransferId
            or BankTopUpResult.ReferenceConflict
            or BankTopUpResult.SeasonRequired
            or BankTopUpResult.CodeUsedTwice;

    private static object Describe(BankTopUpPending p, BankTopUpConfiguration config)
    {
        var now = DateTime.UtcNow;
        var account = config.UsableAccounts().FirstOrDefault(a => a.Bin == p.Bin && a.Number.Trim() == p.Number) ?? new BankTopUpAccount { Bin = p.Bin, Number = p.Number };
        return new
        {
            code = p.Code,
            account = p.Login,
            amount = p.AmountVnd,
            coins = p.Coins,
            bin = p.Bin,
            bank = VietnameseBanks.NameOf(p.Bin),
            number = p.Number,
            holder = config.HolderOf(account),
            status = p.Status == BankTopUpPendingStatus.Pending && !p.IsOpen(now) ? "expired" : p.Status.ToString().ToLowerInvariant(),
            created = p.CreatedUtc,
            expires = p.ExpiresUtc,
            done = p.DoneUtc,
        };
    }

    /// <summary>
    /// Compares a sent key with the configured one in constant time; an empty configured key accepts nothing.
    /// </summary>
    private static bool SameSecret(string sent, string configured)
    {
        if (string.IsNullOrEmpty(configured) || string.IsNullOrEmpty(sent))
        {
            return false;
        }

        var a = SHA256.HashData(Encoding.UTF8.GetBytes(sent.Trim()));
        var b = SHA256.HashData(Encoding.UTF8.GetBytes(configured.Trim()));
        return CryptographicOperations.FixedTimeEquals(a, b);
    }

    private static string Text(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) ? value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? string.Empty,
            JsonValueKind.Number => value.GetRawText(),
            _ => string.Empty,
        } : string.Empty;

    private static long Number(JsonElement element, string property)
    {
        if (!element.TryGetProperty(property, out var value))
        {
            return 0;
        }

        if (value.ValueKind == JsonValueKind.Number && value.TryGetDecimal(out var number))
        {
            return (long)Math.Floor(number);
        }

        return value.ValueKind == JsonValueKind.String && decimal.TryParse(value.GetString(), System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var parsed)
            ? (long)Math.Floor(parsed)
            : 0;
    }

    private Task<BankTopUpConfiguration?> ReadAsync() =>
        PlugInSettings.ReadActiveAsync<BankTopUpConfiguration>(this._contextProvider, typeof(BankTopUpPlugIn), this.HttpContext.RequestAborted);

    /// <summary>The settings for a payment which was sent: they count also while top-ups are being closed, so no money gets lost.</summary>
    private Task<BankTopUpConfiguration?> ReadForPaymentAsync() =>
        PlugInSettings.ReadActiveOrClosingAsync<BankTopUpConfiguration>(this._contextProvider, typeof(BankTopUpPlugIn), null, this.HttpContext.RequestAborted);

    private async Task<bool> TryHandleHostEscrowAsync(BankTransfer transfer, CancellationToken cancellationToken)
    {
        var memo = $"{transfer.Message} {transfer.BankReference}".Trim();
        if (string.IsNullOrEmpty(EscrowHostVndEngine.ExtractHnmoReference(memo)))
        {
            return false;
        }

        if (HnmoSeasonInstance.IsStandaloneSharedHostEnabled())
        {
            return EscrowHostPayments.TryHandOver(memo, transfer.AmountVnd, $"{transfer.Provider}:{transfer.ProviderId}", DateTime.UtcNow);
        }

        var cfg = await PlugInSettings.ReadActiveOrClosingAsync<EscrowConfiguration>(
            this._contextProvider,
            typeof(EscrowContractsPlugIn),
            null,
            cancellationToken).ConfigureAwait(false);
        if (cfg is null || !EscrowHostVndEngine.IsCompliantAndEnabled(cfg))
        {
            return false;
        }

        var engine = new EscrowHostVndEngine(cfg, EscrowStore.Open(cfg.FileName));
        var (err, matched) = engine.ConfirmHostPaymentReceived(memo, transfer.AmountVnd, $"{transfer.Provider}:{transfer.ProviderId}", DateTime.UtcNow);
        if (err == "ItemBound")
        {
            // K3: the payment is recorded (refund owed) but nothing is released; the contract is frozen for an admin.
            this._logger.LogError("Escrow: host VND payment for contract {ContractId} was received but an item is bound; nothing was released, the payment is owed back.", matched?.ContractId);
            return true;
        }

        if (err == "PaymentOnHold")
        {
            this._logger.LogWarning("Escrow: a transfer of {AmountVnd} VND arrived for contract {ContractId}, which is on hold; it counts when the hold ends.", transfer.AmountVnd, matched?.ContractId);
            return true;
        }

        if (err is "Ok" or "AlreadyProcessed" or "LatePaymentRefundOwed" or "Underpaid")
        {
            if (err is "LatePaymentRefundOwed" or "Underpaid")
            {
                this._logger.LogWarning("Escrow: a transfer of {AmountVnd} VND for contract {ContractId} doesn't belong to its sale ({Reason}); it is noted on the escrow page to be sent back.", transfer.AmountVnd, matched?.ContractId, err);
            }

            if (err == "Ok" && matched is not null)
            {
                ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
                {
                    Id = $"esc-hvp-{Guid.NewGuid():N}",
                    TimestampUtc = DateTime.UtcNow,
                    Kind = ActivityKind.Trade,
                    Account = matched.AcceptedByLogin,
                    PartnerAccount = matched.SellerLogin,
                    Details = $"Host VND payment via {transfer.Provider} released {matched.ContractId} ({transfer.AmountVnd:N0} VND); seller payout queued.",
                });
            }

            return true;
        }

        return false;
    }
}
