// <copyright file="WebsiteLuckyNumberController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Collections.Concurrent;
using System.Globalization;
using System.Security.Cryptography;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.PlugIns.LuckyNumber;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

/// <summary>
/// Website endpoints for <see cref="LuckyNumberPlugIn"/>: public draw board and authenticated web picks.
/// </summary>
[ApiController]
[Route("api/website/lucky-number")]
[RequiresHubFeature("payments-vip:lucky-number", allowDisabledJsonOnAnonymousGet: true)]
public sealed class WebsiteLuckyNumberController(
    IPersistenceContextProvider persistence,
    IDataSource<GameConfiguration> gameConfigurationSource,
    ILogger<WebsiteLuckyNumberController> logger,
    ISharedPersistenceContextProvider? sharedPersistence = null,
    ILoginServer? loginServer = null) : ControllerBase
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> PickGates = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>Gets public Daily Lucky Number rules, odds, prizes, and recent draws.</summary>
    /// <returns>Plain-ASCII JSON payload.</returns>
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> GetAsync()
    {
        this.Response.Headers.CacheControl = "no-store";
        var ct = this.HttpContext.RequestAborted;
        var engine = await this.EngineAsync(ct).ConfigureAwait(false);
        return this.Content(
            LuckyNumberStateWriter.WritePublic(engine, DateTime.UtcNow, await this.ItemNamesAsync(ct).ConfigureAwait(false)),
            "application/json");
    }

    /// <summary>Gets an authenticated account's current picks, owed jewels, and draw status.</summary>
    /// <param name="request">The login credentials.</param>
    /// <returns>Account lucky number JSON.</returns>
    [HttpPost("account")]
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
    public async Task<IActionResult> AccountAsync([FromBody] LuckyNumberAccountRequest request)
    {
        var ct = this.HttpContext.RequestAborted;
        var engine = await this.EngineAsync(ct).ConfigureAwait(false);
        if (!engine.Enabled || !engine.Configuration.AllowWebsite)
        {
            return this.StatusCode(403, new { error = "off" });
        }

        var gameConfig = await gameConfigurationSource.GetOwnerAsync(Guid.Empty, ct).ConfigureAwait(false);
        if (await this.AccountAsync(gameConfig, request.LoginName, request.Password, ct).ConfigureAwait(false) is not { } account)
        {
            return this.Unauthorized(new { error = "login" });
        }

        return this.Content(
            LuckyNumberStateWriter.WriteAccountState(engine, account.LoginName, DateTime.UtcNow, LuckyNumberPlugIn.ItemNames(gameConfig)),
            "application/json");
    }

    /// <summary>Submits a lucky number pick from the website for an authenticated account.</summary>
    /// <param name="request">The login credentials and picked number.</param>
    /// <returns>Updated account lucky number JSON.</returns>
    [HttpPost("pick")]
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
    public async Task<IActionResult> PickAsync([FromBody] LuckyNumberPickRequest request)
    {
        var ct = this.HttpContext.RequestAborted;
        var engine = await this.EngineAsync(ct).ConfigureAwait(false);
        if (!engine.Enabled || !engine.Configuration.AllowWebsite)
        {
            return this.StatusCode(403, new { error = "off" });
        }

        var gameConfig = await gameConfigurationSource.GetOwnerAsync(Guid.Empty, ct).ConfigureAwait(false);
        if (await this.AccountAsync(gameConfig, request.LoginName, request.Password, ct).ConfigureAwait(false) is not { } account)
        {
            return this.Unauthorized(new { error = "login" });
        }

        var cost = Math.Max(0, engine.Configuration.EntryCostZen);
        var gate = PickGates.GetOrAdd(account.LoginName.ToUpperInvariant(), static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(ct).ConfigureAwait(false);

        var reservation = RandomNumberGenerator.GetInt32(byte.MaxValue + 1, int.MaxValue);
        var reserved = false;
        try
        {
            if (cost > 0 && loginServer is not null)
            {
                if (await loginServer.GetSnapshotAsync().ConfigureAwait(false) is { } preSnapshot
                    && preSnapshot.ContainsKey(account.LoginName))
                {
                    return this.Conflict(new
                    {
                        error = "online",
                        messageEn = "You are in the game: pick there, or log out first.",
                        messageVi = "Bạn đang trong game: hãy chọn trong game, hoặc thoát game trước.",
                    });
                }

                reserved = await loginServer.TryReserveAccountAsync(account.LoginName, reservation).AsTask().WaitAsync(ct).ConfigureAwait(false);
                if (!reserved)
                {
                    return this.Conflict(new
                    {
                        error = "online",
                        messageEn = "You are in the game: pick there, or log out first.",
                        messageVi = "Bạn đang trong game: hãy chọn trong game, hoặc thoát game trước.",
                    });
                }

                if (await loginServer.GetSnapshotAsync().ConfigureAwait(false) is { } postSnapshot
                    && postSnapshot.ContainsKey(account.LoginName))
                {
                    return this.Conflict(new
                    {
                        error = "online",
                        messageEn = "You are in the game: pick there, or log out first.",
                        messageVi = "Bạn đang trong game: hãy chọn trong game, hoặc thoát game trước.",
                    });
                }
            }

            // Re-read the account inside the lock so double-clicks and prior sessions see the latest vault Zen.
            using var owned = persistence.CreateNewPlayerContext(gameConfig);
            if (await WebsiteSharedAccountAuth.AuthenticateRealmAccountAsync(persistence, sharedPersistence, owned, gameConfig, request.LoginName, request.Password, ct).ConfigureAwait(false) is not { } current)
            {
                return this.Unauthorized(new { error = "login" });
            }

            var enCost = cost.ToString("N0", CultureInfo.GetCultureInfo("en-US"));
            var viCost = cost.ToString("N0", CultureInfo.GetCultureInfo("vi-VN"));
            if (cost > 0)
            {
                var vaultMoney = current.Vault?.Money ?? 0;
                if (current.Vault is null || vaultMoney < cost)
                {
                    return this.BadRequest(new
                    {
                        error = "not_enough_zen",
                        messageEn = $"Not enough Zen in your vault ({enCost} Zen required).",
                        messageVi = $"Không đủ Zen trong rương ({viCost} Zen).",
                    });
                }
            }

            var nowUtc = DateTime.UtcNow;
            // Validate the pick before mutating vault Zen; never charge or persist if invalid.
            var checkOutcome = engine.CheckPick(current.LoginName, request.Number, nowUtc);
            if (checkOutcome != LuckyNumberPickResult.Success)
            {
                var (errEn, errVi) = FormatPickOutcome(engine, request.Number, checkOutcome);
                return this.Content(
                    LuckyNumberStateWriter.WriteAccountState(engine, current.LoginName, nowUtc, LuckyNumberPlugIn.ItemNames(gameConfig), checkOutcome.ToString(), errEn, errVi),
                    "application/json");
            }

            if (cost > 0)
            {
                current.Vault!.Money -= cost;
                try
                {
                    await owned.SaveChangesAsync(ct).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    current.Vault.Money += cost;
                    logger.LogError(ex, "Lucky number website pick failed to save vault Zen deduction for {Login}.", current.LoginName);
                    return this.StatusCode(500, new
                    {
                        error = "save_failed",
                        messageEn = "Could not save your pick right now. Nothing was charged.",
                        messageVi = "Chưa thể lưu lượt chọn lúc này. Chưa bị trừ Zen.",
                    });
                }
            }

            var pickOutcome = engine.Pick(current.LoginName, current.LoginName, request.Number, nowUtc, "website");
            var (okEn, okVi) = FormatPickOutcome(engine, request.Number, pickOutcome);
            return this.Content(
                LuckyNumberStateWriter.WriteAccountState(engine, current.LoginName, nowUtc, LuckyNumberPlugIn.ItemNames(gameConfig), pickOutcome.ToString(), okEn, okVi),
                "application/json");
        }
        finally
        {
            if (reserved)
            {
                await loginServer!.ReleaseAccountReservationAsync(account.LoginName, reservation).ConfigureAwait(false);
            }

            gate.Release();
        }
    }

    private static (string En, string Vi) FormatPickOutcome(LuckyNumberEngine engine, int number, LuckyNumberPickResult outcome) => outcome switch
    {
        LuckyNumberPickResult.Success => ($"Picked lucky number {number:00}!", $"Đã chọn số may mắn {number:00}!"),
        LuckyNumberPickResult.OutOfRange => ($"Number must be between {engine.Configuration.MinNumber} and {engine.Configuration.MaxNumber}.", $"Số phải từ {engine.Configuration.MinNumber} đến {engine.Configuration.MaxNumber}."),
        LuckyNumberPickResult.DailyLimitReached => ("You already reached today's pick limit.", "Bạn đã đạt giới hạn chọn số hôm nay."),
        LuckyNumberPickResult.DuplicateNumber => ("You already picked that number for this draw.", "Bạn đã chọn số này cho kỳ quay hôm nay."),
        LuckyNumberPickResult.AlreadyDrawn => ($"Today's number is already drawn. You can pick for tomorrow from {LuckyNumberEngine.ParseDrawTime(engine.Configuration.DrawTime):HH:mm}.", $"Hôm nay đã quay số rồi. Bạn chọn số cho ngày mai được từ {LuckyNumberEngine.ParseDrawTime(engine.Configuration.DrawTime):HH:mm}."),
        _ => ("Daily lucky number is currently turned off.", "Tính năng Con số may mắn hiện đang tắt."),
    };

    private async Task<Account?> AccountAsync(GameConfiguration configuration, string? loginName, string? password, CancellationToken cancellationToken)
    {
        using var context = persistence.CreateNewPlayerContext(configuration);
        return await WebsiteSharedAccountAuth.AuthenticateRealmAccountAsync(persistence, sharedPersistence, context, configuration, loginName, password, cancellationToken).ConfigureAwait(false);
    }

    private async Task<LuckyNumberEngine> EngineAsync(CancellationToken cancellationToken)
    {
        var (_, isActive, saved) = await PlugInSettings.ReadStoredAsync<LuckyNumberConfiguration>(persistence, typeof(LuckyNumberPlugIn), cancellationToken).ConfigureAwait(false);
        var cfg = saved ?? new LuckyNumberConfiguration();
        return new LuckyNumberEngine(cfg, LuckyNumberStore.Open(cfg.FileName), isActive)
        {
            GivesCoins = await CoinRewardSettings.AreCoinsGivenAsync(persistence, cancellationToken).ConfigureAwait(false),
        };
    }

    private async Task<Func<short, short, string?>> ItemNamesAsync(CancellationToken cancellationToken)
    {
        try
        {
            return LuckyNumberPlugIn.ItemNames(await gameConfigurationSource.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false));
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Could not load item names for Daily Lucky Number.");
            return static (_, _) => null;
        }
    }
}
