// <copyright file="WebsiteLoginTicketController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlayerActions;
using HNMO.GameLogic.PlugIns.Moderation;
using HNMO.Integrity;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

/// <summary>
/// Issues short-lived, single-use login tickets for players signed in on the website so "Play now"
/// can open the web game at server selection without typing the password again.
/// </summary>
[ApiController]
[Route("api/website/login-ticket")]
[Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
public sealed class WebsiteLoginTicketController(
    IPersistenceContextProvider persistence,
    IDataSource<GameConfiguration> gameConfigurationSource,
    IHnmoPlayerStateRowBackend? banRows = null,
    ISharedPersistenceContextProvider? sharedPersistence = null) : ControllerBase
{
    private ISharedPersistenceContextProvider SharedPersistence => SharedPersistenceResolver.Resolve(persistence, sharedPersistence);
    /// <summary>
    /// Verifies the account's password and issues a one-time login ticket.
    /// </summary>
    /// <param name="request">The login name and password.</param>
    /// <returns>The login name, ticket, and lifetime in seconds; 401 on wrong password, 403 if blocked with bilingual reason and Sydney expiry.</returns>
    [HttpPost]
    public async Task<IActionResult> IssueAsync([FromBody] LoginTicketRequest request)
    {
        var cancellationToken = this.HttpContext.RequestAborted;
        var loginName = request.LoginName?.Trim() ?? string.Empty;
        if (loginName.Length is < 3 or > 10
            || string.IsNullOrEmpty(request.Password)
            || HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(request.Password, DeveloperHub.StateFile, out _))
        {
            return this.Unauthorized(new { error = "login" });
        }

        var configuration = await gameConfigurationSource.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false);
        using var context = this.SharedPersistence.CreateSharedPlayerContext(configuration);
        AccountState? state;
        try
        {
            state = await context.AuthenticateAsync(loginName, request.Password, cancellationToken).ConfigureAwait(false);
        }
        catch (AccountLoginCaseConflictException ex)
        {
            return this.Conflict(new { error = "account_case_conflict", messageEn = ex.MessageEn, messageVi = ex.MessageVi });
        }

        if (state is null)
        {
            return this.Unauthorized(new { error = "login" });
        }

        if (this.BuildBlockResponse(loginName, state.Value) is { } blocked)
        {
            return blocked;
        }

        var (ticket, _) = await WebLoginTicketStore.Shared.IssueAsync(loginName, HNMO.Persistence.SharedLoginTicketStore.Current, cancellationToken).ConfigureAwait(false);
        this.Response.Headers.CacheControl = "no-store";
        return this.Ok(new
        {
            loginName,
            ticket,
            expiresInSeconds = (int)WebLoginTicketStore.TicketLifetime.TotalSeconds,
        });
    }

    /// <summary>
    /// Issues a one-time login ticket for an account already verified by the website (e.g. Google sign-in).
    /// </summary>
    /// <param name="request">The verified login name.</param>
    /// <returns>The login name, ticket, and lifetime in seconds; 404 if missing, 403 if blocked.</returns>
    [HttpPost("verified")]
    public async Task<IActionResult> IssueVerifiedAsync([FromBody] VerifiedLoginTicketRequest request)
    {
        var cancellationToken = this.HttpContext.RequestAborted;
        var loginName = request.LoginName?.Trim() ?? string.Empty;
        if (loginName.Length is < 3 or > 10)
        {
            return this.BadRequest(new { error = "login" });
        }

        var configuration = await gameConfigurationSource.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false);
        using var context = this.SharedPersistence.CreateSharedPlayerContext(configuration);
        Account? account;
        try
        {
            account = await context.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false);
        }
        catch (AccountLoginCaseConflictException ex)
        {
            return this.Conflict(new { error = "account_case_conflict", messageEn = ex.MessageEn, messageVi = ex.MessageVi });
        }

        if (account is null)
        {
            return this.NotFound(new { error = "missing" });
        }

        if (this.BuildBlockResponse(account.LoginName, account.State) is { } blocked)
        {
            return blocked;
        }

        var (ticket, _) = await WebLoginTicketStore.Shared.IssueAsync(account.LoginName, HNMO.Persistence.SharedLoginTicketStore.Current, cancellationToken).ConfigureAwait(false);
        this.Response.Headers.CacheControl = "no-store";
        return this.Ok(new
        {
            loginName = account.LoginName,
            ticket,
            expiresInSeconds = (int)WebLoginTicketStore.TicketLifetime.TotalSeconds,
        });
    }

    /// <summary>
    /// Issues a single-use, 60-second scoped desktop sign-in ticket bound to account, serverId, and season.
    /// </summary>
    /// <param name="request">The verified login name, target serverId, and season.</param>
    /// <returns>The scoped ticket payload, or 400/403/404 on invalid/blocked/missing account.</returns>
    [HttpPost("desktop")]
    public async Task<IActionResult> IssueDesktopAsync([FromBody] DesktopTicketRequest request)
    {
        var cancellationToken = this.HttpContext.RequestAborted;
        var loginName = request.LoginName?.Trim() ?? string.Empty;
        var serverId = request.ServerId?.Trim() ?? string.Empty;
        var season = request.Season?.Trim() ?? string.Empty;
        if (loginName.Length is < 3 or > 10 || string.IsNullOrEmpty(serverId) || string.IsNullOrEmpty(season))
        {
            return this.BadRequest(new
            {
                error = "invalid_request",
                messageEn = "Account, server, and season are required.",
                messageVi = "Cần có tài khoản, server và season.",
            });
        }

        var configuration = await gameConfigurationSource.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false);
        using var context = this.SharedPersistence.CreateSharedPlayerContext(configuration);
        Account? account;
        try
        {
            account = await context.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false);
        }
        catch (AccountLoginCaseConflictException ex)
        {
            return this.Conflict(new { error = "account_case_conflict", messageEn = ex.MessageEn, messageVi = ex.MessageVi });
        }

        if (account is null)
        {
            return this.NotFound(new { error = "missing" });
        }

        if (this.BuildBlockResponse(account.LoginName, account.State) is { } blocked)
        {
            return blocked;
        }

        var (ticket, _) = await WebLoginTicketStore.Shared.IssueScopedAsync(
            account.LoginName,
            serverId,
            season,
            HNMO.Persistence.SharedLoginTicketStore.Current,
            cancellationToken: cancellationToken).ConfigureAwait(false);
        this.Response.Headers.CacheControl = "no-store";
        return this.Ok(new
        {
            loginName = account.LoginName,
            serverId,
            season,
            ticket,
            expiresInSeconds = (int)WebLoginTicketStore.TicketLifetime.TotalSeconds,
        });
    }

    /// <summary>
    /// Redeems a scoped desktop sign-in ticket (validating single-use, expiry, account, serverId, and season)
    /// and issues a single-use game login ticket for <c>SendHnmoTicketLogin</c>.
    /// </summary>
    /// <param name="request">The desktop ticket redemption payload.</param>
    /// <returns>A single-use game login ticket, or 401/403 with EN/VI message.</returns>
    [HttpPost("desktop/redeem")]
    [AllowAnonymous]
    public async Task<IActionResult> RedeemDesktopAsync([FromBody] DesktopRedeemRequest request)
    {
        var cancellationToken = this.HttpContext.RequestAborted;
        var result = WebLoginTicketStore.Shared.TryRedeemScoped(request.LoginName, request.Ticket, request.ServerId, request.Season);
        if (!result.Ok)
        {
            this.Response.Headers.CacheControl = "no-store";
            return this.Unauthorized(new
            {
                error = result.ErrorCode,
                messageEn = result.MessageEn,
                messageVi = result.MessageVi,
            });
        }

        var loginName = request.LoginName!.Trim();
        var configuration = await gameConfigurationSource.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false);
        using var context = this.SharedPersistence.CreateSharedPlayerContext(configuration);
        var account = await context.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return this.Unauthorized(new
            {
                error = "wrong_account",
                messageEn = "This sign-in link belongs to a different account.",
                messageVi = "Liên kết đăng nhập này thuộc về tài khoản khác.",
            });
        }

        if (this.BuildBlockResponse(account.LoginName, account.State) is { } blocked)
        {
            return blocked;
        }

        var (gameTicket, _) = await WebLoginTicketStore.Shared.IssueAsync(account.LoginName, HNMO.Persistence.SharedLoginTicketStore.Current, cancellationToken).ConfigureAwait(false);
        this.Response.Headers.CacheControl = "no-store";
        return this.Ok(new
        {
            ok = true,
            loginName = account.LoginName,
            serverId = request.ServerId!.Trim(),
            season = request.Season!.Trim(),
            gameTicket,
            expiresInSeconds = (int)WebLoginTicketStore.TicketLifetime.TotalSeconds,
        });
    }

    /// <summary>
    /// Redeems a watch-only ticket (<c>purpose == "watch"</c>) for live events viewing without issuing a game login ticket.
    /// Rejects game sign-in tickets.
    /// </summary>
    /// <param name="request">The watch ticket redemption payload.</param>
    /// <returns>Confirmation payload with account metadata, or 401/403 with EN/VI message.</returns>
    [HttpPost("watch-redeem")]
    [AllowAnonymous]
    public async Task<IActionResult> RedeemWatchAsync([FromBody] DesktopRedeemRequest request)
    {
        var cancellationToken = this.HttpContext.RequestAborted;
        var result = WebLoginTicketStore.Shared.TryRedeemWatchTicket(request.LoginName, request.Ticket, request.ServerId, request.Season);
        if (!result.Ok)
        {
            this.Response.Headers.CacheControl = "no-store";
            return this.Unauthorized(new
            {
                error = result.ErrorCode,
                messageEn = result.MessageEn,
                messageVi = result.MessageVi,
            });
        }

        var loginName = request.LoginName!.Trim();
        var configuration = await gameConfigurationSource.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false);
        using var context = this.SharedPersistence.CreateSharedPlayerContext(configuration);
        var account = await context.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return this.Unauthorized(new
            {
                error = "wrong_account",
                messageEn = "This sign-in link belongs to a different account.",
                messageVi = "Liên kết đăng nhập này thuộc về tài khoản khác.",
            });
        }

        if (this.BuildBlockResponse(account.LoginName, account.State) is { } blocked)
        {
            return blocked;
        }

        this.Response.Headers.CacheControl = "no-store";
        return this.Ok(new
        {
            ok = true,
            purpose = "watch",
            loginName = account.LoginName,
            serverId = request.ServerId!.Trim(),
            season = request.Season!.Trim(),
        });
    }

    private IActionResult? BuildBlockResponse(string loginName, AccountState state)
    {
        var service = banRows is not null ? new BanManagerService(banRows) : BanManagerService.SharedDefault;
        var clientIp = this.Request.Headers["X-HNMO-Client-Ip"].FirstOrDefault();
        var deviceId = this.Request.Headers["X-HNMO-Device-Id"].FirstOrDefault();
        var now = DateTime.UtcNow;
        var active = service.FindActiveLoginBlock(loginName, clientIp, deviceId, now);
        // A permanent ban never ends because an older timed ban ran out: only the temporary state does.
        var persistedBlocked = state == AccountState.Banned
            || (state == AccountState.TemporarilyBanned && !service.HasExpiredAccountBanOnly(loginName, now));
        if (active is null && !persistedBlocked)
        {
            return null;
        }

        var effective = active ?? new BanRecord(
            string.Empty,
            BanTargetKind.AccountBan,
            loginName,
            loginName,
            state == AccountState.TemporarilyBanned ? "Account is temporarily banned." : "Account is permanently banned.",
            state == AccountState.TemporarilyBanned ? "Tài khoản đang bị tạm khóa." : "Tài khoản đã bị khóa vĩnh viễn.",
            now,
            null,
            "system",
            true);
        var payload = System.Text.Json.Nodes.JsonNode.Parse(BanManagerService.BuildNoticeJson(effective))!.AsObject();
        payload["error"] = "blocked";
        return new ContentResult
        {
            Content = payload.ToJsonString(),
            ContentType = "application/json",
            StatusCode = StatusCodes.Status403Forbidden,
        };
    }

    /// <summary>Request body for <see cref="IssueAsync"/>.</summary>
    /// <param name="LoginName">The account login name.</param>
    /// <param name="Password">The account password.</param>
    public sealed record LoginTicketRequest(string? LoginName, string? Password);

    /// <summary>Request body for <see cref="IssueVerifiedAsync"/>.</summary>
    /// <param name="LoginName">The verified account login name.</param>
    public sealed record VerifiedLoginTicketRequest(string? LoginName);

    /// <summary>Request body for <see cref="IssueDesktopAsync"/>.</summary>
    /// <param name="LoginName">The verified account login name.</param>
    /// <param name="ServerId">The target server identifier.</param>
    /// <param name="Season">The target season identifier.</param>
    public sealed record DesktopTicketRequest(string? LoginName, string? ServerId, string? Season);

    /// <summary>Request body for <see cref="RedeemDesktopAsync"/>.</summary>
    /// <param name="LoginName">The account login name.</param>
    /// <param name="Ticket">The scoped one-time ticket.</param>
    /// <param name="ServerId">The server identifier.</param>
    /// <param name="Season">The season identifier.</param>
    public sealed record DesktopRedeemRequest(string? LoginName, string? Ticket, string? ServerId, string? Season);
}
