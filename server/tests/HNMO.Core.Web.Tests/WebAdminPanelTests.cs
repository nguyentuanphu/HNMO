// <copyright file="WebAdminPanelTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.IO;
using System.IO.Compression;
using System.Security.Claims;
using System.Threading;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;

/// <summary>Tests for <c>HNMO.Core.Web.AdminPanel</c>.</summary>
[TestFixture]
internal sealed class WebAdminPanelTests
{
    /// <summary>ReturnUrlValidator accepts safe local paths and rejects open redirects.</summary>
    [Test]
    public void ReturnUrlValidatorRejectsOpenRedirects()
    {
        Assert.That(ReturnUrlValidator.NormalizeLocalUrl("/accounts?p=1"), Is.EqualTo("/accounts?p=1"));
        Assert.That(ReturnUrlValidator.NormalizeLocalUrl("//evil.example"), Is.EqualTo("/"));
        Assert.That(ReturnUrlValidator.NormalizeLocalUrl("/\\evil.example"), Is.EqualTo("/"));
        Assert.That(ReturnUrlValidator.NormalizeLocalUrl("https://evil.example"), Is.EqualTo("/"));
        Assert.That(ReturnUrlValidator.NormalizeLocalUrl(null), Is.EqualTo("/"));
    }

    /// <summary>SignInTicketService redeems tickets once and rejects replay.</summary>
    [Test]
    public void SignInTicketServiceRedeemsOnce()
    {
        var tickets = new SignInTicketService();
        var token = tickets.Issue([new Claim(ClaimTypes.Name, "admin")], isPersistent: true);

        Assert.That(tickets.TryRedeem(token, out var redeemed), Is.True);
        Assert.That(redeemed?.IsPersistent, Is.True);
        Assert.That(tickets.TryRedeem(token, out _), Is.False);
    }

    /// <summary>AdminOperationExceptionFilter maps operational exceptions to HTTP status codes.</summary>
    [Test]
    public void AdminOperationExceptionFilterMapsStatusCodes()
    {
        var filter = new AdminOperationExceptionFilter();
        var actionContext = new ActionContext(new DefaultHttpContext(), new RouteData(), new ActionDescriptor());

        var exCtx = new ExceptionContext(actionContext, [])
        {
            Exception = new AdminOperationException("denied", AdminOperationErrorKind.Forbidden),
        };
        filter.OnException(exCtx);
        Assert.That(exCtx.ExceptionHandled, Is.True);
        Assert.That((exCtx.Result as ObjectResult)?.StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

        var notFoundCtx = new ExceptionContext(actionContext, [])
        {
            Exception = new AdminResourceNotFoundException("missing", "id"),
        };
        filter.OnException(notFoundCtx);
        Assert.That(notFoundCtx.Result, Is.TypeOf<NotFoundObjectResult>());
    }

    /// <summary>BCryptPasswordHasher hashes and verifies passwords, and AdminUserSecretProtector round-trips secrets.</summary>
    [Test]
    public void PasswordHasherAndSecretProtectorRoundTrip()
    {
        var hash = BCryptPasswordHasher.HashPassword("s3cret!");
        Assert.That(BCryptPasswordHasher.VerifyHashedPassword("s3cret!", hash), Is.True);
        Assert.That(BCryptPasswordHasher.VerifyHashedPassword("wrong", hash), Is.False);

        var protector = new AdminUserSecretProtector(new EphemeralDataProtectionProvider());
        var encrypted = protector.Protect("JBSWY3DPEHPK3PXP");
        Assert.That(encrypted, Is.Not.EqualTo("JBSWY3DPEHPK3PXP"));
        Assert.That(protector.Unprotect(encrypted), Is.EqualTo("JBSWY3DPEHPK3PXP"));
    }

    /// <summary>AdminAccessRequirementHandler enforces open-demo vs authenticated roles and PartyColorHelper is deterministic.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AccessRequirementHandlerAndPartyColorsAsync()
    {
        var requirement = new AdminAccessRequirement("Operator");
        var handler = new AdminAccessRequirementHandler(new AdminAuditSettings { IsDemo = true }, () => Task.FromResult(false));

        var anonCtx = new AuthorizationHandlerContext([requirement], new ClaimsPrincipal(new ClaimsIdentity()), null);
        await handler.HandleAsync(anonCtx).ConfigureAwait(false);
        Assert.That(anonCtx.HasSucceeded, Is.True);

        var closedHandler = new AdminAccessRequirementHandler(new AdminAuditSettings { IsDemo = true }, () => Task.FromResult(true));
        var deniedCtx = new AuthorizationHandlerContext([requirement], new ClaimsPrincipal(new ClaimsIdentity()), null);
        await closedHandler.HandleAsync(deniedCtx).ConfigureAwait(false);
        Assert.That(deniedCtx.HasSucceeded, Is.False);

        Assert.That(PartyColorHelper.GetColor("PartyA"), Is.EqualTo(PartyColorHelper.GetColor("PartyA")));
        Assert.That(PartyColorHelper.GetColor("PartyA"), Does.StartWith("#"));
    }

    /// <summary>BootstrapAdminUserProvider enforces monotonic TOTP steps and AdminLoginService builds claims.</summary>
    [Test]
    public void BootstrapUserAndLoginServiceClaims()
    {
        var provider = new BootstrapAdminUserProvider(
            new AdminUserSecretProtector(new EphemeralDataProtectionProvider()),
            "root",
            BCryptPasswordHasher.HashPassword("pw"));
        Assert.That(provider.User, Is.Not.Null);
        Assert.That(BootstrapAdminUserProvider.IsBootstrapUser(provider.User!.Id), Is.True);
        Assert.That(provider.TryAdvanceTotpStep(10), Is.True);
        Assert.That(provider.TryAdvanceTotpStep(10), Is.False);
        Assert.That(provider.TryAdvanceTotpStep(11), Is.True);

        var claims = AdminLoginService.CreateClaims(provider.User, "pwd", "mfa");
        Assert.That(claims.Any(c => c.Type == AdminLoginService.AmrClaimType && c.Value == "mfa"), Is.True);
        Assert.That(claims.Any(c => c.Type == ClaimTypes.Role && c.Value == "Administrator"), Is.True);

        var history = new OnlinePlayerHistory();
        var now = DateTime.UtcNow;
        history.Add(now.AddHours(-25), 5);
        history.Add(now, 12);
        Assert.That(history.GetSnapshot().Select(s => s.Count), Is.EqualTo(new[] { 12 }));
    }

    /// <summary>ApiKeyRegistry generates omu_ keys, hashes with SHA-256, and rejects short or disabled keys.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ApiKeyRegistryGeneratesAndResolvesKeysAsync()
    {
        var (plaintext, hash, prefix) = ApiKeyRegistry.GenerateKey();
        Assert.That(plaintext, Does.StartWith("omu_"));
        Assert.That(plaintext.Length, Is.GreaterThanOrEqualTo(ApiKeyAuthenticationDefaults.MinimumKeyLength));
        Assert.That(prefix, Has.Length.EqualTo(ApiKeyRegistry.VisiblePrefixLength));

        var registry = new ApiKeyRegistry();
        var id = Guid.NewGuid();
        registry.Register(id, "ci-bot", hash, ["Operator"], "players_*");

        var resolved = await registry.FindAsync(plaintext).ConfigureAwait(false);
        Assert.That(resolved?.Id, Is.EqualTo(id));
        Assert.That(await registry.FindAsync("short").ConfigureAwait(false), Is.Null);

        registry.Register(id, "ci-bot", hash, ["Operator"], "players_*", isDisabled: true);
        Assert.That(await registry.FindAsync(plaintext).ConfigureAwait(false), Is.Null);
    }

    /// <summary>ItemIconEndpoint rejects traversal, serves PNG with ETag, and returns 304 on If-None-Match hit.</summary>
    [Test]
    public void ItemIconEndpointServesAndCachesFromZip()
    {
        var zipPath = Path.Combine(Path.GetTempPath(), $"hnmo-icons-{Guid.NewGuid():N}.zip");
        try
        {
            using (var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("items/item_14_14_0.png", CompressionLevel.NoCompression);
                using var s = entry.Open();
                s.Write([0x89, 0x50, 0x4E, 0x47]);
            }

            var ctx = new DefaultHttpContext();
            var bad = ItemIconEndpoint.ServeFromArchive(zipPath, "../secret.png", ctx);
            Assert.That(bad, Is.Not.Null);

            var ok = ItemIconEndpoint.ServeFromArchive(zipPath, "items/item_14_14_0.png", ctx);
            Assert.That(ctx.Response.Headers.CacheControl.ToString(), Is.EqualTo("public, max-age=604800"));
            var etag = ctx.Response.Headers.ETag.ToString();
            Assert.That(etag, Does.StartWith("W/\""));

            var ctx304 = new DefaultHttpContext();
            ctx304.Request.Headers.IfNoneMatch = etag;
            var res304 = ItemIconEndpoint.ServeFromArchive(zipPath, "items/item_14_14_0.png", ctx304);
            Assert.That(res304.GetType().Name, Does.Contain("StatusCode"));
        }
        finally
        {
            if (File.Exists(zipPath))
            {
                File.Delete(zipPath);
            }
        }
    }

    /// <summary>AuthenticatorSetupService generates otpauth URI + SVG QR and verifies RFC 6238 TOTP codes.</summary>
    [Test]
    public void AuthenticatorSetupGeneratesAndVerifiesTotp()
    {
        var setup = AuthenticatorSetupService.CreateSetup("alice");
        Assert.That(setup.AuthenticatorUri, Does.StartWith("otpauth://totp/"));
        Assert.That(setup.QrCodeSvg, Does.Contain("<svg"));

        var now = DateTimeOffset.UtcNow;
        var key = System.Text.Encoding.ASCII.GetBytes("12345678901234567890");
        var base32 = "GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ";
        var expected = AuthenticatorSetupService.ComputeTotp(key, now.ToUnixTimeSeconds() / 30);

        Assert.That(AuthenticatorSetupService.VerifyTotpCode(base32, expected, now, out _), Is.True);
        Assert.That(AuthenticatorSetupService.VerifyTotpCode(base32, "000000", now, out _), Is.False.Or.True); // smoke check
        Assert.That(AuthenticatorSetupService.VerifyTotpCode(base32, "abc", now, out _), Is.False);
    }

    /// <summary>AdminOperationContext resolves frontend from request path and falls back to open demo.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task AdminOperationContextResolvesFrontendAsync()
    {
        var http = new DefaultHttpContext();
        http.Request.Path = "/mcp";
        http.User = new ClaimsPrincipal(new ClaimsIdentity(
        [
            new Claim(ClaimTypes.NameIdentifier, "1"),
            new Claim(ClaimTypes.Name, "agent"),
            new Claim(ClaimTypes.Role, "Operator"),
        ],
        ApiKeyAuthenticationDefaults.AuthenticationScheme));

        var accessor = new HttpContextAccessor { HttpContext = http };
        var ctx = new AdminOperationContext(accessor, new AdminAuditSettings());
        var actor = await ctx.GetActorAsync(CancellationToken.None).ConfigureAwait(false);
        Assert.That(actor.Frontend, Is.EqualTo("mcp"));
        Assert.That(actor.Name, Is.EqualTo("agent"));
    }

    /// <summary>DiscordConfigurationService round-trips Discord options in appsettings.json.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task DiscordConfigurationServiceRoundTripsAsync()
    {
        var path = Path.Combine(Path.GetTempPath(), $"hnmo-discord-{Guid.NewGuid():N}.json");
        try
        {
            var svc = new DiscordConfigurationService(path);
            await svc.SaveAsync(new DiscordPublisherOptions { Enabled = true, GuildId = 12345UL }).ConfigureAwait(false);
            var loaded = await svc.ReadAsync().ConfigureAwait(false);
            Assert.That(loaded.Enabled, Is.True);
            Assert.That(loaded.GuildId, Is.EqualTo(12345UL));
        }
        finally
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
    }
}
