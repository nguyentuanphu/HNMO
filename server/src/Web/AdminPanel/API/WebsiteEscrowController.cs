// <copyright file="WebsiteEscrowController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

/// <summary>
/// Escrow Contracts website and account-page endpoints:
/// public browse (<c>GET /api/website/escrow</c>), account contracts &amp; reputation
/// (<c>POST /api/website/escrow/account</c>), and offline-safe seller cancel
/// (<c>POST /api/website/escrow/cancel</c>).
/// </summary>
[ApiController]
[Route("api/website/escrow")]
[RequiresHubFeature("payments-vip:escrow", allowDisabledJsonOnAnonymousGet: true)]
public sealed class WebsiteEscrowController(
    IPersistenceContextProvider persistence,
    IDataSource<GameConfiguration> gameConfigurationSource,
    IServerProvider serverProvider,
    ISharedPersistenceContextProvider? sharedPersistence = null) : ControllerBase
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Gets public open escrow contracts, rules, and aggregate fee income.</summary>
    /// <returns>JSON payload.</returns>
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> GetAsync()
    {
        this.Response.Headers.CacheControl = "no-store";
        var ct = this.HttpContext.RequestAborted;
        var (cfg, engine) = await this.LoadAsync(ct).ConfigureAwait(false);
        if (!cfg.Enabled)
        {
            return this.Content(JsonSerializer.Serialize(new { v = 1, enabled = false }, JsonOptions), "application/json");
        }

        var now = DateTime.UtcNow;
        engine.ExpireDueContracts(now);
        var isClosing = EscrowContractsPlugIn.IsClosing || !HNMO.GameLogic.PlugIns.ClassicOptInMigration.IsAllowedForRealm(cfg, HNMO.GameLogic.PlugIns.ClassicRules.Active);
        var snapshot = engine.Store.Read(data =>
        {
            var open = isClosing
                ? []
                : data.Contracts
                    .Where(c => c.Status == EscrowContractStatus.Open && string.IsNullOrWhiteSpace(c.TargetBuyer))
                    .OrderByDescending(c => c.CreatedAtUtc)
                    .Take(100)
                    .Select(c => ToPublicContractDto(EscrowHostVndEngine.ProjectForViewer(EscrowDirectVndEngine.ProjectForViewer(c, string.Empty, redactForList: true), string.Empty)))
                    .ToList();
            var feeTotals = engine.GetCumulativeFeeTotals();
            return new
            {
                v = 1,
                enabled = true,
                isClosing,
                rules = ToRulesDto(cfg),
                openContracts = open,
                feeTotals,
            };
        });

        return this.Content(JsonSerializer.Serialize(snapshot, JsonOptions), "application/json");
    }

    /// <summary>Gets an authenticated account's escrow contracts, reputation, and owed deliveries.</summary>
    /// <param name="request">Credentials.</param>
    /// <returns>Account escrow view.</returns>
    [HttpPost("account")]
    [OpenWhileClosing]
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
    public async Task<IActionResult> AccountAsync([FromBody] EscrowAccountRequest request)
    {
        var ct = this.HttpContext.RequestAborted;
        var (cfg, engine) = await this.LoadAsync(ct).ConfigureAwait(false);
        if (!cfg.Enabled)
        {
            return this.StatusCode(403, new { error = "off" });
        }

        var configuration = await gameConfigurationSource.GetOwnerAsync(Guid.Empty, ct).ConfigureAwait(false);
        using var context = persistence.CreateNewPlayerContext(configuration);
        if (await this.AuthenticateAsync(context, configuration, request.LoginName, request.Password, ct).ConfigureAwait(false) is not { } account)
        {
            return this.Unauthorized(new { error = "login" });
        }

        var now = DateTime.UtcNow;
        engine.ExpireDueContracts(now);
        var login = account.LoginName;
        var payload = engine.Store.Read(data =>
        {
            var mine = data.Contracts
                .Where(c => string.Equals(c.SellerLogin, login, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(c.TargetBuyer, login, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(c.AcceptedByLogin, login, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(c => c.CreatedAtUtc)
                .Take(60)
                .Select(c => ToAccountContractDto(EscrowHostVndEngine.ProjectForViewer(EscrowDirectVndEngine.ProjectForViewer(c, login, redactForList: true), login), login))
                .ToList();
            var owed = data.OwedDeliveries
                .Where(o => string.Equals(o.RecipientLogin, login, StringComparison.OrdinalIgnoreCase))
                .Select(o => new
                {
                    o.DeliveryId,
                    o.ContractId,
                    o.ReasonEn,
                    o.ReasonVi,
                    o.Zen,
                    itemCount = o.Items.Count,
                    jewelCount = o.Jewels.Sum(j => j.Quantity),
                })
                .ToList();
            var rep = data.Reputations.TryGetValue(login, out var r)
                ? r
                : new EscrowReputationEntry { LoginName = login };
            var tcEnabled = EscrowTradeCreditEngine.IsCompliantAndEnabled(cfg);
            var tcAcct = data.TradeCreditAccounts.TryGetValue(login, out var tca)
                ? tca
                : new TradeCreditAccountState { LoginName = login };
            var tcLedger = data.TradeCreditLedger
                .Where(e => string.Equals(e.AccountLogin, login, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(e => e.TimestampUtc)
                .Take(100)
                .ToList();
            var tcCashOuts = data.TradeCreditCashOuts
                .Where(c => string.Equals(c.AccountLogin, login, StringComparison.OrdinalIgnoreCase))
                .OrderByDescending(c => c.CreatedAtUtc)
                .Take(50)
                .ToList();
            return new
            {
                v = 1,
                enabled = true,
                accountLogin = login,
                rules = ToRulesDto(cfg),
                reputation = rep,
                contracts = mine,
                owedDeliveries = owed,
                tradeCreditEnabled = tcEnabled,
                tradeCreditAccount = new
                {
                    spendableUnits = tcAcct.SpendableUnits,
                    generalUnits = tcAcct.GeneralUnits,
                    eligibleCashOutUnits = tcAcct.EligibleCashOutUnits(now),
                    lockedCashOutUnits = tcAcct.LockedCashOutUnits,
                    bankLocked = tcAcct.BankLocked,
                    verifiedBankName = tcAcct.VerifiedBankName,
                    verifiedBankAccountNumber = tcAcct.VerifiedBankAccountNumber,
                    verifiedBankAccountName = tcAcct.VerifiedBankAccountName,
                },
                tradeCreditLedger = tcLedger,
                tradeCreditCashOuts = tcCashOuts,
            };
        });

        return this.Content(JsonSerializer.Serialize(payload, JsonOptions), "application/json");
    }

    /// <summary>Cancels an open escrow contract owned by the authenticated account (offline-safe via owed deliveries).</summary>
    /// <param name="request">Credentials and contract identifier.</param>
    /// <returns>Updated contract state.</returns>
    [HttpPost("cancel")]
    [OpenWhileClosing]
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
    public async Task<IActionResult> CancelAsync([FromBody] EscrowCancelRequest request)
    {
        var ct = this.HttpContext.RequestAborted;
        var (cfg, engine) = await this.LoadAsync(ct).ConfigureAwait(false);
        if (!cfg.Enabled)
        {
            return this.StatusCode(403, new { error = "off" });
        }

        var configuration = await gameConfigurationSource.GetOwnerAsync(Guid.Empty, ct).ConfigureAwait(false);
        using var context = persistence.CreateNewPlayerContext(configuration);
        if (await this.AuthenticateAsync(context, configuration, request.LoginName, request.Password, ct).ConfigureAwait(false) is not { } account)
        {
            return this.Unauthorized(new { error = "login" });
        }

        var (err, contract) = engine.CancelContract(account.LoginName, request.ContractId?.Trim() ?? string.Empty, isAdmin: false, "Website cancel", DateTime.UtcNow);
        if (err != "Ok" || contract is null)
        {
            return this.BadRequest(new
            {
                error = err,
                messageEn = $"Cannot cancel contract ({err}).",
                messageVi = $"Không thể hủy hợp đồng ({err}).",
            });
        }

        ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
        {
            Id = $"esc-webcancel-{Guid.NewGuid():N}",
            TimestampUtc = DateTime.UtcNow,
            Kind = ActivityKind.Trade,
            Account = account.LoginName,
            ItemSummary = $"Cancelled escrow {contract.ContractId} on website",
            Details = "Seller cancelled contract from website account section; goods queued to owed deliveries.",
        });

        return this.Content(
            JsonSerializer.Serialize(
                new
                {
                    v = 1,
                    result = "Ok",
                    contractId = contract.ContractId,
                    messageEn = "Contract cancelled. Claim returned goods in-game via Contracts (Shift+C).",
                    messageVi = "Đã hủy hợp đồng. Vào game mở Hợp đồng (Shift+C) để nhận lại hàng.",
                },
                JsonOptions),
            "application/json");
    }

    /// <summary>
    /// Pluggable automatic per-seller signed-webhook receiver for Direct P2P VND confirmation:
    /// checks HMAC-SHA256 signature, timestamp window, replay nonce, exact VND amount, and HNMO reference.
    /// </summary>
    /// <param name="contractId">Target Direct P2P VND contract identifier.</param>
    /// <returns>Verification outcome JSON.</returns>
    [HttpPost("direct/webhook/{contractId}")]
    [OpenWhileClosing]
    [AllowAnonymous]
    public async Task<IActionResult> DirectWebhookAsync(string contractId)
    {
        var ct = this.HttpContext.RequestAborted;
        var (cfg, engine) = await this.LoadAsync(ct).ConfigureAwait(false);
        var secretProtector = this.HttpContext.RequestServices.GetService(typeof(HNMO.Interfaces.IWebhookSecretProtector)) as HNMO.Interfaces.IWebhookSecretProtector;
        var direct = new EscrowDirectVndEngine(cfg, engine.Store, secretProtector);
        if (!EscrowDirectVndEngine.IsCompliantAndEnabled(cfg))
        {
            return this.StatusCode(403, new { error = "DirectVndDisabledOrUnacknowledged" });
        }

        const int maxWebhookBytes = 64 * 1024;
        string rawBody;
        using (var buffer = new MemoryStream())
        {
            var chunk = new byte[4096];
            int totalRead = 0;
            int bytesRead;
            while ((bytesRead = await this.Request.Body.ReadAsync(chunk, ct).ConfigureAwait(false)) > 0)
            {
                totalRead += bytesRead;
                if (totalRead > maxWebhookBytes)
                {
                    return this.StatusCode(413, new { error = "PayloadTooLarge" });
                }

                await buffer.WriteAsync(chunk.AsMemory(0, bytesRead), ct).ConfigureAwait(false);
            }

            rawBody = Encoding.UTF8.GetString(buffer.ToArray());
        }

        var signature = this.Request.Headers["X-HNMO-Signature"].FirstOrDefault() ?? string.Empty;
        var tsRaw = this.Request.Headers["X-HNMO-Timestamp"].FirstOrDefault() ?? string.Empty;
        var nonce = this.Request.Headers["X-HNMO-Nonce"].FirstOrDefault() ?? string.Empty;
        if (!long.TryParse(tsRaw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var timestampUnix))
        {
            return this.Unauthorized(new { error = "InvalidTimestamp" });
        }

        long amount = 0;
        var reference = string.Empty;
        try
        {
            using var doc = JsonDocument.Parse(rawBody);
            if (doc.RootElement.TryGetProperty("amount", out var amtEl) && amtEl.TryGetInt64(out var parsedAmt))
            {
                amount = parsedAmt;
            }

            if (doc.RootElement.TryGetProperty("reference", out var refEl) && refEl.ValueKind == JsonValueKind.String)
            {
                reference = refEl.GetString() ?? string.Empty;
            }
        }
        catch (JsonException)
        {
            return this.BadRequest(new { error = "InvalidJson" });
        }

        var (err, completed) = direct.VerifyAndCompleteWebhook(
            contractId,
            rawBody,
            signature,
            timestampUnix,
            nonce,
            amount,
            reference,
            DateTime.UtcNow);

        if (err is "MissingSignature" or "InvalidSignature" or "StaleTimestamp")
        {
            return this.Unauthorized(new { error = err });
        }

        if (err == "ReplayDetected")
        {
            return this.Conflict(new { error = err });
        }

        if (err == "ItemBound")
        {
            // K3: the webhook is refused before anything moves; the contract is frozen with an admin alert.
            (this.HttpContext.RequestServices.GetService(typeof(Microsoft.Extensions.Logging.ILogger<WebsiteEscrowController>)) as Microsoft.Extensions.Logging.ILogger)
                ?.LogError("Escrow: the Direct VND webhook of contract {ContractId} was refused: an item is bound; the contract is frozen for an admin.", contractId);
            return this.Conflict(new { error = err });
        }

        if (err != "Ok" || completed is null)
        {
            return this.BadRequest(new { error = err });
        }

        ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
        {
            Id = $"esc-wh-{Guid.NewGuid():N}",
            TimestampUtc = DateTime.UtcNow,
            Kind = ActivityKind.Trade,
            Account = completed.SellerLogin,
            PartnerAccount = completed.AcceptedByLogin,
            Details = $"Direct VND webhook released {completed.ContractId} (amount={amount}, ref={reference})",
        });

        return this.Ok(new { v = 1, result = "Ok", contractId = completed.ContractId, status = completed.Status.ToString() });
    }

    /// <summary>Authenticated buyer receipt upload / "I've paid" endpoint for Direct P2P VND contracts.</summary>
    /// <param name="request">Credentials, contract ID, and optional PNG/JPG/WEBP receipt image.</param>
    /// <returns>Updated status JSON.</returns>
    [HttpPost("direct/receipt")]
    [OpenWhileClosing]
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
    public async Task<IActionResult> DirectReceiptAsync([FromBody] EscrowReceiptRequest request)
    {
        var ct = this.HttpContext.RequestAborted;
        var (cfg, engine) = await this.LoadAsync(ct).ConfigureAwait(false);
        if (!EscrowDirectVndEngine.IsCompliantAndEnabled(cfg))
        {
            return this.StatusCode(403, new { error = "DirectVndDisabledOrUnacknowledged" });
        }

        var configuration = await gameConfigurationSource.GetOwnerAsync(Guid.Empty, ct).ConfigureAwait(false);
        using var context = persistence.CreateNewPlayerContext(configuration);
        if (await this.AuthenticateAsync(context, configuration, request.LoginName, request.Password, ct).ConfigureAwait(false) is not { } account)
        {
            return this.Unauthorized(new { error = "login" });
        }

        var direct = new EscrowDirectVndEngine(cfg, engine.Store);
        var (err, updated) = direct.MarkBuyerPaid(
            account.LoginName,
            request.ContractId?.Trim() ?? string.Empty,
            request.ReceiptMime,
            request.ReceiptBase64,
            request.Note,
            DateTime.UtcNow);
        if (err != "Ok" || updated is null)
        {
            return this.BadRequest(new { error = err });
        }

        ActivityLogPlugIn.RecordExternal(new ActivityLogEntry
        {
            Id = $"esc-webreceipt-{Guid.NewGuid():N}",
            TimestampUtc = DateTime.UtcNow,
            Kind = ActivityKind.Trade,
            Account = account.LoginName,
            PartnerAccount = updated.SellerLogin,
            Details = $"Buyer marked Direct VND paid via website on {updated.ContractId} ({updated.PriceAmount:N0} VND)",
        });

        return this.Ok(new { v = 1, result = "Ok", contractId = updated.ContractId, status = updated.Status.ToString() });
    }

    /// <summary>Exports the full double-entry Trade Credit accounting ledger and reconciliation summary as CSV (Admin only).</summary>
    /// <returns>CSV file download.</returns>
    [HttpGet("trade-credit/export.csv")]
    [OpenWhileClosing]
    [Authorize(Policy = AdminPolicies.Administrator)]
    public async Task<IActionResult> ExportTradeCreditCsvAsync()
    {
        var ct = this.HttpContext.RequestAborted;
        var (cfg, engine) = await this.LoadAsync(ct).ConfigureAwait(false);
        var tc = new EscrowTradeCreditEngine(cfg, engine.Store);
        var csv = tc.ExportCsv(DateTime.UtcNow);
        return this.File(Encoding.UTF8.GetBytes(csv), "text/csv; charset=utf-8", "hnmo-trade-credit-ledger.csv");
    }

    private static object ToRulesDto(EscrowConfiguration cfg) => new
    {
        feePercent = cfg.FeePercent,
        minFee = cfg.MinFee,
        maxFee = cfg.MaxFee,
        feePayer = cfg.FeePayer.ToString(),
        allowedCurrencies = cfg.AllowedCurrencies.Select(c => c.ToString()).ToList(),
        maxOpenContracts = cfg.MaxOpenContractsPerAccount,
        cooldownHours = cfg.PostEscrowTradeCooldownHours,
        minAccountAgeDays = cfg.MinAccountAgeDays,
        directVndEnabled = EscrowDirectVndEngine.IsCompliantAndEnabled(cfg),
        directVndPaymentWindowMinutes = cfg.DirectVndPaymentWindowMinutes,
        directVndServiceFeeCurrency = cfg.DirectVndServiceFeeCurrency.ToString(),
        directVndServiceFeeCoins = cfg.DirectVndServiceFeeCoins,
        hostVndEnabled = EscrowHostVndEngine.IsCompliantAndEnabled(cfg),
        hostVndFeePercent = cfg.HostVndFeePercent,
        hostVndMinFeeVnd = cfg.HostVndMinFeeVnd,
        hostVndMaxFeeVnd = cfg.HostVndMaxFeeVnd,
        hostVndPayoutDays = cfg.HostVndPayoutDays,
        hostVndDisputeWindowHours = cfg.HostVndDisputeWindowHours,
    };

    private static object ToPublicContractDto(EscrowContract c) => new
    {
        c.ContractId,
        c.Mode,
        c.SellerCharacter,
        status = c.Status.ToString(),
        priceCurrency = c.PriceCurrency.ToString(),
        c.PriceAmount,
        c.FeeAmount,
        feePayer = c.FeePayer.ToString(),
        c.BuyerTotalDebit,
        c.EscrowedZen,
        c.EscrowedJewels,
        c.Items,
        c.CreatedAtSydney,
        c.ExpiresAtSydney,
        bankName = c.DirectVnd?.BankName ?? string.Empty,
        sellerBondCoins = c.DirectVnd?.SellerBondCoins ?? 0,
    };

    private static object ToAccountContractDto(EscrowContract c, string login) => new
    {
        c.ContractId,
        c.Mode,
        // Only the viewer's own login name (audit 2.8); the other party is known by its character.
        sellerLogin = string.Equals(c.SellerLogin, login, StringComparison.OrdinalIgnoreCase) ? c.SellerLogin : string.Empty,
        c.SellerCharacter,
        c.TargetBuyer,
        buyerLogin = string.Equals(c.AcceptedByLogin, login, StringComparison.OrdinalIgnoreCase) ? c.AcceptedByLogin : string.Empty,
        buyerCharacter = c.AcceptedByCharacter,
        isSeller = string.Equals(c.SellerLogin, login, StringComparison.OrdinalIgnoreCase),
        status = c.Status.ToString(),
        c.FrozenByAdmin,
        c.AdminReason,
        priceCurrency = c.PriceCurrency.ToString(),
        c.PriceAmount,
        c.FeeAmount,
        feePayer = c.FeePayer.ToString(),
        c.BuyerTotalDebit,
        c.NetSellerProceeds,
        c.EscrowedZen,
        c.EscrowedJewels,
        c.Items,
        c.CreatedAtSydney,
        c.ExpiresAtSydney,
        hasReceipt = !string.IsNullOrEmpty(c.DirectVnd?.ReceiptMime) || !string.IsNullOrEmpty(c.DirectVnd?.ReceiptBase64),
        c.DirectVnd,
        c.HostVnd,
    };

    private ValueTask<Account?> AuthenticateAsync(IPlayerContext context, GameConfiguration configuration, string? loginName, string? password, CancellationToken cancellationToken)
        => WebsiteSharedAccountAuth.AuthenticateRealmAccountAsync(persistence, sharedPersistence, context, configuration, loginName, password, cancellationToken);

    private async Task<(EscrowConfiguration Config, EscrowEngine Engine)> LoadAsync(CancellationToken cancellationToken)
    {
        foreach (var ctx in serverProvider.Servers.OfType<IGameServerContextProvider>().Select(s => s.Context).Distinct())
        {
            if (EscrowContractsPlugIn.Get(ctx) is { } plugin)
            {
                return (plugin.Configuration ?? new EscrowConfiguration(), plugin.GetEngine());
            }
        }

        var (_, _, saved) = await PlugInSettings.ReadStoredAsync<EscrowConfiguration>(persistence, typeof(EscrowContractsPlugIn), cancellationToken).ConfigureAwait(false);
        var cfg = saved ?? new EscrowConfiguration();
        return (cfg, new EscrowEngine(cfg, EscrowStore.Open(cfg.FileName)));
    }

    /// <summary>Account query request payload.</summary>
    /// <param name="LoginName">Account login name.</param>
    /// <param name="Password">Account password.</param>
    public sealed record EscrowAccountRequest(string LoginName, string Password);

    /// <summary>Contract cancel request payload.</summary>
    /// <param name="LoginName">Account login name.</param>
    /// <param name="Password">Account password.</param>
    /// <param name="ContractId">Target contract identifier.</param>
    public sealed record EscrowCancelRequest(string LoginName, string Password, string ContractId);

    /// <summary>Buyer receipt / payment confirmation payload.</summary>
    /// <param name="LoginName">Buyer login name.</param>
    /// <param name="Password">Buyer password.</param>
    /// <param name="ContractId">Target contract identifier.</param>
    /// <param name="ReceiptMime">Optional image MIME type.</param>
    /// <param name="ReceiptBase64">Optional base64 receipt image.</param>
    /// <param name="Note">Optional payment reference note.</param>
    public sealed record EscrowReceiptRequest(
        string LoginName,
        string Password,
        string ContractId,
        string? ReceiptMime,
        string? ReceiptBase64,
        string? Note);
}
