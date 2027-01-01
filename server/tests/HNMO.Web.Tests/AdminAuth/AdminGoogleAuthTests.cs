// <copyright file="AdminGoogleAuthTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.EntityFramework.AdminAuth;
using HNMO.Persistence.EntityFramework.Migrations.AdminPanel;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.Mcp;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Unit, schema migration, and HTTP integration tests for <c>1.0.8</c> AdminPanel Google Sign-In
/// (<c>NC-1..NC-6</c>, Direct Google OIDC + JWKS, K3 protection, MFA parity, and offline fallback).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class AdminGoogleAuthTests
{
    private const string AdminPath = "/admin-secret01";
    private const string PublicOrigin = "https://play.example.test";
    private const string HubBaseUrl = "https://hub.example.test";
    private const string TestPassword = "a-very-long-test-password";

    private string? _previousHubEnv;
    private string? _previousSettingsFileEnv;

    /// <summary>Saves process-level environment state before each test.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousHubEnv = Environment.GetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName);
        this._previousSettingsFileEnv = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);
        K3TestHostSetup.UseHost(K3TestHostSetup.HostLogin);
    }

    /// <summary>Restores environment and K3 test state after each test.</summary>
    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, this._previousHubEnv);
        Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, this._previousSettingsFileEnv);
        K3TestHostSetup.UseHost(K3TestHostSetup.HostLogin);
    }

    /// <summary>
    /// Verifies that <see cref="AdminPanelContext"/> has zero pending model differences relative to
    /// <see cref="AdminPanelContextModelSnapshot"/> and <see cref="AddAdminUserExternalLogins"/>, and enforces
    /// cascade deletion plus the 3 required unique PostgreSQL indexes.
    /// </summary>
    [Test]
    public void EfModelSnapshotAndMigrationMatchWithRequiredIndexes()
    {
        using var context = new OfflineAdminPanelContext();
        var designTimeModel = context.GetService<IDesignTimeModel>().Model;
        var modelDiffer = context.GetService<IMigrationsModelDiffer>();
        var snapshotType = typeof(AdminPanelContext).Assembly.GetType(
            "HNMO.Persistence.EntityFramework.Migrations.AdminPanel.AdminPanelContextModelSnapshot",
            throwOnError: true)!;
        var snapshot = (ModelSnapshot)Activator.CreateInstance(snapshotType, nonPublic: true)!;
        var snapshotModel = context.GetService<IModelRuntimeInitializer>().Initialize(snapshot.Model);

        var pendingForManagedTables = modelDiffer.GetDifferences(
            snapshotModel.GetRelationalModel(),
            designTimeModel.GetRelationalModel())
            .Where(op => !IsExternalRbacTableOp(op))
            .ToList();
        Assert.That(pendingForManagedTables, Is.Empty, "AdminPanelContextModelSnapshot has pending model differences for EF-managed tables.");

        var latestMigration = new AddApiKeyExpiry();
        var migrationModel = context.GetService<IModelRuntimeInitializer>().Initialize(latestMigration.TargetModel!);
        var migrationDiff = modelDiffer.GetDifferences(
            migrationModel.GetRelationalModel(),
            snapshotModel.GetRelationalModel())
            .Where(op => !IsExternalRbacTableOp(op))
            .ToList();
        Assert.That(migrationDiff, Is.Empty, "Latest AdminPanel migration (AddApiKeyExpiry) target model diverges from AdminPanelContextModelSnapshot.");

        var migration = new AddAdminUserExternalLogins();
        var createTable = migration.UpOperations.OfType<CreateTableOperation>().Single(t => t.Name == nameof(AdminUserExternalLogin));
        Assert.That(createTable.Schema, Is.EqualTo("admin"));
        Assert.That(createTable.ForeignKeys.Single().OnDelete, Is.EqualTo(ReferentialAction.Cascade));

        var indexes = migration.UpOperations.OfType<CreateIndexOperation>().Where(i => i.Table == nameof(AdminUserExternalLogin)).ToList();
        Assert.That(indexes, Has.Count.EqualTo(3));
        Assert.That(indexes.Any(i => i.IsUnique && i.Columns.SequenceEqual(["Provider", "ProviderSubject"]) && i.Filter == "\"ProviderSubject\" IS NOT NULL"), Is.True);
        Assert.That(indexes.Any(i => i.IsUnique && i.Columns.SequenceEqual(["AdminUserId", "Provider"])), Is.True);
        Assert.That(indexes.Any(i => i.IsUnique && i.Columns.SequenceEqual(["Provider", "NormalizedEmail"])), Is.True);
    }

    /// <summary>
    /// NC-1: Valid verified Google ID tokens for an unlinked account—including when
    /// the email matches unverified <see cref="AdminUser.Email"/>—are refused fail-closed, create 0 users, issue 0 cookies,
    /// and write <c>admin_auth_google_failed</c> to the audit trail; <see cref="AdminGoogleSignInMode.Disabled"/> refuses cleanly.
    /// </summary>
    [Test]
    public async Task NC1_UnlinkedAndMemoEmailGoogleLoginIsRefusedWithZeroAutoCreateAsync()
    {
        await using var harness = await TestHarness.StartAsync(useDirectModelB: true).ConfigureAwait(false);
        var memoUser = await harness.CreateUserAsync("alice", AdminRoles.Operator, memoEmail: "stranger@gmail.com").ConfigureAwait(false);
        var initialCount = await harness.Users.GetCountAsync().ConfigureAwait(false);

        harness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-stranger-1", "stranger@gmail.com", EmailVerified: true);

        var (callbackRes, cookies) = await harness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false);
        Assert.That(callbackRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(callbackRes.Headers.Location?.ToString(), Does.Contain("/login?error=google-not-linked"));
        Assert.That(cookies.Any(c => c.Name == AdminAuthenticationDefaults.CookieName), Is.False, "No auth cookie may be issued.");
        Assert.That(await harness.Users.GetCountAsync().ConfigureAwait(false), Is.EqualTo(initialCount), "0 AdminUser rows may be auto-created.");
        Assert.That(await harness.ExternalLogins.GetByUserIdAsync(memoUser.Id).ConfigureAwait(false), Is.Null);

        var audits = await harness.ReadAuditAsync().ConfigureAwait(false);
        Assert.That(audits.Any(a => a.Operation == "admin_auth_google_failed" && a.Outcome == "Refused"), Is.True);
    }

    /// <summary>
    /// Verifies that <c>/login?error=google-not-linked</c> renders the owner-approved EN and VI guidance
    /// instructing the host to sign in with username and password first and then open Host profile to link Google.
    /// </summary>
    [Test]
    public async Task NC1b_GoogleNotLinkedErrorMessageInEnAndViAsync()
    {
        const string expectedEn = "This Google account is not linked yet. Sign in with your username and password below first, then open Host profile to link Google; next time Google sign-in will work.";
        const string expectedVi = "Tài khoản Google này chưa được liên kết. Hãy đăng nhập bằng tên và mật khẩu ở bên dưới trước, rồi mở Hồ sơ server để liên kết Google; lần sau sẽ đăng nhập được bằng Google.";

        await using var harness = await TestHarness.StartAsync(useDirectModelB: true).ConfigureAwait(false);
        await harness.CreateUserAsync("hostuser", AdminRoles.Administrator).ConfigureAwait(false);

        using var enReq = new HttpRequestMessage(HttpMethod.Get, "/login?error=google-not-linked");
        enReq.Headers.TryAddWithoutValidation("Cookie", ".AspNetCore.Culture=c%3Den%7Cuic%3Den");
        var enRes = await harness.Client.SendAsync(enReq).ConfigureAwait(false);
        var enHtml = WebUtility.HtmlDecode(await enRes.Content.ReadAsStringAsync().ConfigureAwait(false));
        Assert.That(enRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(enHtml, Does.Contain(expectedEn));

        using var viReq = new HttpRequestMessage(HttpMethod.Get, "/login?error=google-not-linked");
        viReq.Headers.TryAddWithoutValidation("Cookie", ".AspNetCore.Culture=c%3Dvi%7Cuic%3Dvi");
        var viRes = await harness.Client.SendAsync(viReq).ConfigureAwait(false);
        var viHtml = WebUtility.HtmlDecode(await viRes.Content.ReadAsStringAsync().ConfigureAwait(false));
        Assert.That(viRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
        Assert.That(viHtml, Does.Contain(expectedVi));
    }

    /// <summary>
    /// NC-2: Tampered/missing/replayed <c>state</c>, missing <c>hnmo_admin_oauth</c> cookie (Login CSRF),
    /// wrong PKCE <c>code_verifier</c>, mismatched <c>nonce</c>, and replayed ID token <c>jti</c> all fail closed
    /// (redirecting to <c>/login?error=...</c> with 0 auth cookies and logging non-secret reason codes).
    /// </summary>
    [Test]
    public async Task NC2_CsrfStateMissingCookiePkceNonceAndReplayFailClosedAsync()
    {
        await using var harness = await TestHarness.StartAsync(useDirectModelB: true).ConfigureAwait(false);
        var user = await harness.CreateUserAsync("operator1", AdminRoles.Operator).ConfigureAwait(false);
        await harness.ExternalLogins.BindDirectAsync(user.Id, ExternalLoginProviders.Google, "sub-op-1", "op1@example.com", user.Id).ConfigureAwait(false);

        // 2a: Tampered state
        var startA = await harness.StartGoogleAuthAsync(fromAfar: false).ConfigureAwait(false);
        using (var tamperedStateReq = harness.CreateCallbackRequest("code-1", "tampered-state", startA.OAuthCookie, fromAfar: false))
        using (var tamperedStateRes = await harness.Client.SendAsync(tamperedStateReq).ConfigureAwait(false))
        {
            AssertRedirectError(tamperedStateRes, "google-state-mismatch");
            Assert.That(harness.ExtractCookie(tamperedStateRes, AdminAuthenticationDefaults.CookieName), Is.Null);
            Assert.That(harness.Logs.Any(l => l.Contains("google-state-mismatch", StringComparison.Ordinal)), Is.True);
        }

        // 2a-replay: Original state invalidated after first failed consumption
        using (var replayAfterTamperReq = harness.CreateCallbackRequest("code-1", startA.State, startA.OAuthCookie, fromAfar: false))
        using (var replayAfterTamperRes = await harness.Client.SendAsync(replayAfterTamperReq).ConfigureAwait(false))
        {
            AssertRedirectError(replayAfterTamperRes, "google-session-expired");
            Assert.That(harness.Logs.Any(l => l.Contains("google-session-expired", StringComparison.Ordinal)), Is.True);
        }

        // 2b: Valid state WITHOUT correlation cookie (Login CSRF)
        var startB = await harness.StartGoogleAuthAsync(fromAfar: false).ConfigureAwait(false);
        using (var missingCookieReq = harness.CreateCallbackRequest("code-2", startB.State, oauthCookie: null, fromAfar: false))
        using (var missingCookieRes = await harness.Client.SendAsync(missingCookieReq).ConfigureAwait(false))
        {
            AssertRedirectError(missingCookieRes, "google-cookie-missing");
            Assert.That(harness.ExtractCookie(missingCookieRes, AdminAuthenticationDefaults.CookieName), Is.Null);
            Assert.That(harness.Logs.Any(l => l.Contains("google-cookie-missing", StringComparison.Ordinal)), Is.True);
        }

        // 2c-pkce: Upstream detects wrong PKCE code_verifier
        harness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-op-1", "op1@example.com", EmailVerified: true);
        harness.MockUpstream.CorruptPkceCheck = true;
        var startC1 = await harness.StartGoogleAuthAsync(fromAfar: false).ConfigureAwait(false);
        using (var badPkceReq = harness.CreateCallbackRequest(startC1.RelayCode, startC1.State, startC1.OAuthCookie, fromAfar: false))
        using (var badPkceRes = await harness.Client.SendAsync(badPkceReq).ConfigureAwait(false))
        {
            AssertRedirectError(badPkceRes, "google-exchange-failed");
            Assert.That(harness.Logs.Any(l => l.Contains("direct_token_http_error_400", StringComparison.Ordinal)), Is.True);
        }
        harness.MockUpstream.CorruptPkceCheck = false;

        // 2c-nonce: Assertion carries mismatched nonce
        harness.MockUpstream.OverrideNonce = "wrong-nonce";
        var startC2 = await harness.StartGoogleAuthAsync(fromAfar: false).ConfigureAwait(false);
        using (var badNonceReq = harness.CreateCallbackRequest(startC2.RelayCode, startC2.State, startC2.OAuthCookie, fromAfar: false))
        using (var badNonceRes = await harness.Client.SendAsync(badNonceReq).ConfigureAwait(false))
        {
            AssertRedirectError(badNonceRes, "google-exchange-failed");
            Assert.That(harness.ExtractCookie(badNonceRes, AdminAuthenticationDefaults.CookieName), Is.Null);
            Assert.That(harness.Logs.Any(l => l.Contains("direct_claim_nonce_mismatch", StringComparison.Ordinal)), Is.True);
        }
        harness.MockUpstream.OverrideNonce = null;

        // 2d: Replaying spent jti across a brand-new OAuth transaction
        harness.MockUpstream.FixedJti = "fixed-jti-replay-test";
        var (firstOk, firstCookies) = await harness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false);
        Assert.That(firstOk.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(firstCookies.Any(c => c.Name == AdminAuthenticationDefaults.CookieName), Is.True);

        var startD = await harness.StartGoogleAuthAsync(fromAfar: false).ConfigureAwait(false);
        using (var replayJtiReq = harness.CreateCallbackRequest(startD.RelayCode, startD.State, startD.OAuthCookie, fromAfar: false))
        using (var replayJtiRes = await harness.Client.SendAsync(replayJtiReq).ConfigureAwait(false))
        {
            AssertRedirectError(replayJtiRes, "google-exchange-failed");
            Assert.That(harness.ExtractCookie(replayJtiRes, AdminAuthenticationDefaults.CookieName), Is.Null);
            Assert.That(harness.Logs.Any(l => l.Contains("direct_jti_replayed", StringComparison.Ordinal)), Is.True);
        }

        // Verify no OAuth codes, states, or cookie values are ever written to AdminGoogleAuthService logs.
        Assert.That(harness.AuthLogs, Is.Not.Empty);
        var combinedAuthLogs = string.Join('\n', harness.AuthLogs);
        Assert.That(combinedAuthLogs, Does.Not.Contain("code-1"));
        Assert.That(combinedAuthLogs, Does.Not.Contain("code-2"));
        Assert.That(combinedAuthLogs, Does.Not.Contain(startA.State));
        Assert.That(combinedAuthLogs, Does.Not.Contain(startB.State));
        Assert.That(combinedAuthLogs, Does.Not.Contain(startA.OAuthCookie.Value));
    }

    /// <summary>
    /// NC-3: Unverified email, wrong <c>aud</c>/<c>iss</c>, expired <c>exp</c>, tampered RSA signature,
    /// and <c>alg=none</c> JWT all fail closed (redirecting to <c>/login?error=google-exchange-failed</c> with 0 auth cookies).
    /// </summary>
    [Test]
    public async Task NC3_ClaimAndSignatureFailuresFailClosedInDirectOidcAsync()
    {
        await using var directHarness = await TestHarness.StartAsync(useDirectModelB: true).ConfigureAwait(false);
        var user = await directHarness.CreateUserAsync("admin2", AdminRoles.Administrator).ConfigureAwait(false);
        await directHarness.ExternalLogins.BindDirectAsync(user.Id, ExternalLoginProviders.Google, "sub-b1", "b1@example.com", user.Id).ConfigureAwait(false);

        // email_verified=false
        directHarness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-b1", "b1@example.com", EmailVerified: false);
        AssertRedirectError((await directHarness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false)).Response, "google-exchange-failed");
        Assert.That(directHarness.Logs.Any(l => l.Contains("direct_claim_email_unverified", StringComparison.Ordinal)), Is.True);
        directHarness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-b1", "b1@example.com", EmailVerified: true);

        // wrong aud (including player website GoogleClientId)
        directHarness.MockUpstream.OverrideAudience = "player-website-client-id.apps.googleusercontent.com";
        AssertRedirectError((await directHarness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false)).Response, "google-exchange-failed");
        Assert.That(directHarness.Logs.Any(l => l.Contains("direct_claim_aud_mismatch", StringComparison.Ordinal)), Is.True);
        directHarness.MockUpstream.OverrideAudience = null;

        // wrong iss
        directHarness.MockUpstream.OverrideIssuer = "https://evil-idp.example.test";
        AssertRedirectError((await directHarness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false)).Response, "google-exchange-failed");
        Assert.That(directHarness.Logs.Any(l => l.Contains("direct_claim_iss_invalid", StringComparison.Ordinal)), Is.True);
        directHarness.MockUpstream.OverrideIssuer = null;

        // expired exp (beyond 300s clock-skew tolerance)
        directHarness.MockUpstream.ExpiredSeconds = 420;
        AssertRedirectError((await directHarness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false)).Response, "google-exchange-failed");
        Assert.That(directHarness.Logs.Any(l => l.Contains("direct_claim_expired", StringComparison.Ordinal)), Is.True);
        directHarness.MockUpstream.ExpiredSeconds = 0;

        // tampered RSA signature
        directHarness.MockUpstream.TamperJwtSignature = true;
        AssertRedirectError((await directHarness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false)).Response, "google-exchange-failed");
        Assert.That(directHarness.Logs.Any(l => l.Contains("direct_jwt_signature_invalid", StringComparison.Ordinal)), Is.True);
        directHarness.MockUpstream.TamperJwtSignature = false;

        // alg=none unsigned JWT (empty signature rejected at JWT format check before header/key lookup)
        directHarness.MockUpstream.UseUnsignedAlgNoneJwt = true;
        AssertRedirectError((await directHarness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false)).Response, "google-exchange-failed");
        Assert.That(directHarness.AuthLogs.Any(l => l.Contains("direct_jwt_format_invalid", StringComparison.Ordinal) || l.Contains("direct_jwt_header_invalid", StringComparison.Ordinal)), Is.True);
    }

    /// <summary>
    /// NC-4: Unsafe <c>returnUrl</c> is stripped, spoofed <c>Host</c> / <c>X-Forwarded-Host</c> fails closed (<c>400</c>/<c>403</c>)
    /// without leaking into <c>redirect_uri</c>, and plain non-loopback HTTP refuses Google OAuth cleanly.
    /// </summary>
    [Test]
    public async Task NC4_OpenRedirectHostSpoofingAndInsecureTransportFailClosedAsync()
    {
        await using var harness = await TestHarness.StartAsync(useDirectModelB: true).ConfigureAwait(false);
        var user = await harness.CreateUserAsync("op", AdminRoles.Operator).ConfigureAwait(false);
        await harness.ExternalLogins.BindDirectAsync(user.Id, ExternalLoginProviders.Google, "sub-nc4", "nc4@example.com", user.Id).ConfigureAwait(false);
        harness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-nc4", "nc4@example.com", EmailVerified: true);

        // 4a: Unsafe returnUrl stripped before and after OAuth
        foreach (var unsafeReturn in new[] { "https://evil.example", "//evil.example", "javascript:alert(1)", "a\\..\\..\\evil" })
        {
            var (res, _) = await harness.ExecuteFullGoogleFlowAsync(fromAfar: false, returnUrl: unsafeReturn).ConfigureAwait(false);
            Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            var location = res.Headers.Location?.ToString() ?? string.Empty;
            Assert.That(location, Does.Not.Contain("evil.example"));
            Assert.That(location, Does.Not.Contain("javascript:"));
        }

        // 4b: Spoofed Host / X-Forwarded-Host fails closed on both start and callback
        var initialUpstreamCalls = harness.MockUpstream.StartCallCount;
        using (var spoofedReq = new HttpRequestMessage(HttpMethod.Get, AdminAuthenticationDefaults.GoogleStartEndpointPath))
        {
            spoofedReq.Headers.Host = "evil.example";
            spoofedReq.Headers.TryAddWithoutValidation(WebsitePrefixMiddleware.HeaderName, AdminPath);
            spoofedReq.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.55");
            spoofedReq.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
            spoofedReq.Headers.TryAddWithoutValidation("X-Forwarded-Host", "evil.example");
            using var spoofedRes = await harness.Client.SendAsync(spoofedReq).ConfigureAwait(false);
            Assert.That((int)spoofedRes.StatusCode, Is.AnyOf(400, 403));
            Assert.That(harness.MockUpstream.StartCallCount, Is.EqualTo(initialUpstreamCalls), "Spoofed host must never reach upstream OAuth/Hub.");
        }

        using (var spoofedCbReq = new HttpRequestMessage(HttpMethod.Get, $"{AdminAuthenticationDefaults.GoogleCallbackEndpointPath}?code=x&state=y"))
        {
            spoofedCbReq.Headers.Host = "evil.example";
            spoofedCbReq.Headers.TryAddWithoutValidation(WebsitePrefixMiddleware.HeaderName, AdminPath);
            spoofedCbReq.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.55");
            spoofedCbReq.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
            spoofedCbReq.Headers.TryAddWithoutValidation("X-Forwarded-Host", "evil.example");
            using var spoofedCbRes = await harness.Client.SendAsync(spoofedCbReq).ConfigureAwait(false);
            Assert.That((int)spoofedCbRes.StatusCode, Is.AnyOf(400, 403));
            Assert.That(harness.Logs.Any(l => l.Contains("google-origin-mismatch", StringComparison.Ordinal)), Is.True);
        }

        // 4c: Non-loopback plain HTTP (X-Forwarded-Proto: http) refuses OAuth and guides to HTTPS/Password+TOTP
        using (var httpProxyReq = new HttpRequestMessage(HttpMethod.Get, AdminAuthenticationDefaults.GoogleStartEndpointPath))
        {
            httpProxyReq.Headers.Host = "play.example.test";
            httpProxyReq.Headers.TryAddWithoutValidation(WebsitePrefixMiddleware.HeaderName, AdminPath);
            httpProxyReq.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.55");
            httpProxyReq.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "http");
            using var httpProxyRes = await harness.Client.SendAsync(httpProxyReq).ConfigureAwait(false);
            Assert.That(httpProxyRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That(httpProxyRes.Headers.Location?.ToString(), Does.Contain("google-requires-https"));
            Assert.That(harness.MockUpstream.StartCallCount, Is.EqualTo(initialUpstreamCalls));
        }
    }

    /// <summary>
    /// Verifies Google OAuth sign-in preserves safe deep-link <c>returnUrl</c> targets
    /// (<c>host-profile</c> for D6 Hub link page and <c>timetable</c> for D7 event timetable).
    /// </summary>
    /// <param name="returnUrl">The requested relative route.</param>
    /// <returns>The async test task.</returns>
    [TestCase("host-profile")]
    [TestCase("timetable")]
    public async Task GoogleSignInPreservesDeepLinkReturnUrlAsync(string returnUrl)
    {
        await using var harness = await TestHarness.StartAsync(useDirectModelB: true).ConfigureAwait(false);
        var user = await harness.CreateUserAsync("admin-deeplink", AdminRoles.Administrator).ConfigureAwait(false);
        await harness.ExternalLogins.BindDirectAsync(user.Id, ExternalLoginProviders.Google, "sub-deeplink", "deeplink@example.com", user.Id).ConfigureAwait(false);
        harness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-deeplink", "deeplink@example.com", EmailVerified: true);

        var (res, _) = await harness.ExecuteFullGoogleFlowAsync(fromAfar: false, returnUrl: returnUrl).ConfigureAwait(false);
        Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(res.Headers.Location?.ToString(), Is.EqualTo($"/{returnUrl}"));
    }

    /// <summary>
    /// NC-5 + Positive RBAC &amp; Multi-Realm:
    /// Remote logins require <c>amr == "mfa"</c> (or valid <c>hnmo_admin_trusted</c>), disabled/locked/unlinked users
    /// fail immediately (<c>SecurityStamp</c> rotated), K3 protects <see cref="HostSettings.HostAdminUserId"/>,
    /// RBAC roles/permissions are preserved identically to password login, and multi-realm <c>PathBase</c> (<c>/s9</c>, <c>/arena</c>) is preserved.
    /// </summary>
    [Test]
    public async Task NC5_Remote2FaRevocationK3RbacAndMultiRealmEnforcedAsync()
    {
        await using var harness = await TestHarness.StartAsync(useDirectModelB: true).ConfigureAwait(false);

        // 5b: Remote Google login without TOTP enabled refuses with TwoFactorSetupRequired
        var noTotpUser = await harness.CreateUserAsync("nototp", AdminRoles.Operator).ConfigureAwait(false);
        await harness.ExternalLogins.BindDirectAsync(noTotpUser.Id, ExternalLoginProviders.Google, "sub-nototp", "nototp@example.com", noTotpUser.Id).ConfigureAwait(false);
        harness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-nototp", "nototp@example.com", EmailVerified: true);

        var (noTotpRes, noTotpCookies) = await harness.ExecuteFullGoogleFlowAsync(fromAfar: true).ConfigureAwait(false);
        Assert.That(noTotpRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(noTotpRes.Headers.Location?.ToString(), Does.Contain("google-2fa-setup-required"));
        Assert.That(noTotpCookies.Any(c => c.Name == AdminAuthenticationDefaults.CookieName), Is.False);

        // 5a: Remote Google login with TOTP enabled -> pending step=2fa; /auth/complete refuses forged non-MFA ticket; valid TOTP -> mfa + trusted cookie -> 1-click repeat!
        var (mfaUser, totpKey) = await harness.CreateUserWithAuthenticatorAsync("host", AdminRoles.Administrator).ConfigureAwait(false);
        await harness.ExternalLogins.BindDirectAsync(mfaUser.Id, ExternalLoginProviders.Google, "sub-host", "host@example.com", mfaUser.Id).ConfigureAwait(false);
        harness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-host", "host@example.com", EmailVerified: true);

        var (step2faRes, step2faCookies) = await harness.ExecuteFullGoogleFlowAsync(fromAfar: true).ConfigureAwait(false);
        Assert.That(step2faRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(step2faRes.Headers.Location?.ToString(), Does.Contain($"{AdminPath}/login?step=2fa"));
        var ext2faCookie = step2faCookies.FirstOrDefault(c => c.Name == AdminAuthenticationDefaults.PendingExternalTwoFactorCookieName);
        Assert.That(ext2faCookie, Is.Not.Null);
        Assert.That(ext2faCookie!.Secure, Is.True, "Forwarded HTTPS proxy cookie must have Secure flag.");
        Assert.That(ext2faCookie.HttpOnly, Is.True);
        Assert.That(step2faCookies.Any(c => c.Name == AdminAuthenticationDefaults.CookieName), Is.False);

        // Attempt to forge/post a non-MFA ticket to /auth/complete from afar -> 401 Unauthorized
        var ticketService = harness.Services.GetRequiredService<SignInTicketService>();
        var nonMfaTicket = ticketService.Issue(AdminLoginService.CreateClaims(mfaUser, usedSecondFactor: false), isPersistent: false);
        using (var nonMfaPost = harness.CreateForwardedJsonPost(AdminAuthenticationDefaults.SignInEndpointPath, new { ticket = nonMfaTicket }))
        using (var nonMfaPostRes = await harness.Client.SendAsync(nonMfaPost).ConfigureAwait(false))
        {
            Assert.That(nonMfaPostRes.StatusCode, Is.EqualTo(HttpStatusCode.Unauthorized));
        }

        // Complete external 2FA with valid TOTP + trustBrowser=true
        AdminLoginResult mfaResult;
        using (var scope = harness.Services.CreateScope())
        {
            var loginSvc = scope.ServiceProvider.GetRequiredService<AdminLoginService>();
            mfaResult = await loginSvc.CheckExternalTwoFactorAsync(ext2faCookie.Value, TestTotpGenerator.Generate(totpKey), isRecoveryCode: false, trustBrowser: true).ConfigureAwait(false);
        }

        Assert.That(mfaResult.Status, Is.EqualTo(AdminLoginStatus.Succeeded));
        Assert.That(mfaResult.Claims!.Any(c => c.Type == AdminAuthenticationDefaults.AuthenticationMethodClaimType && c.Value == AdminAuthenticationDefaults.MultiFactorAuthenticationMethod), Is.True);

        using var completeReq = harness.CreateForwardedJsonPost(AdminAuthenticationDefaults.SignInEndpointPath, new { ticket = mfaResult.Ticket });
        using var completeRes = await harness.Client.SendAsync(completeReq).ConfigureAwait(false);
        Assert.That(completeRes.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var authCookie = harness.ExtractCookie(completeRes, AdminAuthenticationDefaults.CookieName);
        var trustedCookie = harness.ExtractCookie(completeRes, TrustedBrowserService.CookieName);
        Assert.That(authCookie, Is.Not.Null);
        Assert.That(trustedCookie, Is.Not.Null);
        Assert.That(trustedCookie!.Secure, Is.True);

        // Repeat remote Google sign-in on trusted browser -> 1-click completion directly!
        var (trustedRes, trustedCookies) = await harness.ExecuteFullGoogleFlowAsync(fromAfar: true, extraCookie: trustedCookie).ConfigureAwait(false);
        Assert.That(trustedRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(trustedRes.Headers.Location?.ToString(), Does.Not.Contain("step=2fa"));
        var secondAuthCookie = trustedCookies.FirstOrDefault(c => c.Name == AdminAuthenticationDefaults.CookieName);
        Assert.That(secondAuthCookie, Is.Not.Null);

        // 5c: Unlinking rotates SecurityStamp and immediately invalidates the active session cookie
        Assert.That(await harness.ExternalLogins.UnlinkAsync(mfaUser.Id).ConfigureAwait(false), Is.True);
        using (var afterUnlinkReq = harness.CreateForwardedGet("/users", secondAuthCookie!))
        using (var afterUnlinkRes = await harness.Client.SendAsync(afterUnlinkReq).ConfigureAwait(false))
        {
            Assert.That(afterUnlinkRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That(afterUnlinkRes.Headers.Location?.ToString(), Does.Contain("/login"));
        }

        // 5d: K3 protection — secondary Administrator cannot invite or unlink Host user
        var secondaryAdmin = await harness.CreateUserAsync("second", AdminRoles.Administrator).ConfigureAwait(false);
        K3TestHostSetup.UseHost(mfaUser.LoginName, mfaUser.Id.ToString());
        var mgmtBySecondary = harness.CreateUserManagementService(secondaryAdmin.Id);
        var k3Invite = await mgmtBySecondary.InviteGoogleAsync(mfaUser, "hijack@gmail.com", TestPassword).ConfigureAwait(false);
        Assert.That(k3Invite, Is.False, "Secondary admin cannot invite Google login on Host user.");
        Assert.That(await harness.ExternalLogins.GetByUserIdAsync(mfaUser.Id).ConfigureAwait(false), Is.Null);

        // 5e: Atomic pending invite claim -> exact CashShop role & custom RBAC preservation + /s9 multi-realm PathBase
        var cashUser = await harness.CreateUserAsync("cashier", AdminRoles.CashShop).ConfigureAwait(false);
        var inviteRes = await harness.ExternalLogins.CreateInviteAsync(cashUser.Id, ExternalLoginProviders.Google, "Cashier@Example.com", mfaUser.Id).ConfigureAwait(false);
        Assert.That(inviteRes.Status, Is.EqualTo(AdminExternalLoginMutationStatus.Succeeded));
        Assert.That(inviteRes.Login!.InvitePending, Is.True);

        harness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-cash-1", "cashier@example.com", EmailVerified: true);
        var s9Start = await harness.StartGoogleAuthAsync(fromAfar: true, realmPathSuffix: "/s9").ConfigureAwait(false);
        Assert.That(harness.MockUpstream.LastCallbackUrl, Is.EqualTo($"{PublicOrigin}{AdminPath}/s9/auth/google/callback"));

        // Localhost login for invited CashShop user -> claims invite and receives exact CashShop role (not Administrator!)
        var (cashRes, cashCookies) = await harness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false);
        Assert.That(cashRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        var cashAuth = cashCookies.First(c => c.Name == AdminAuthenticationDefaults.CookieName);
        var claimed = await harness.ExternalLogins.GetByUserIdAsync(cashUser.Id).ConfigureAwait(false);
        Assert.That(claimed!.InvitePending, Is.False);
        Assert.That(claimed.ProviderSubject, Is.EqualTo("sub-cash-1"));

        // CashShop user can access / (CashShop) but is forbidden (403) on /users (Administrator only)
        using (var usersReq = harness.CreateForwardedGet("/users", cashAuth))
        using (var usersRes = await harness.Client.SendAsync(usersReq).ConfigureAwait(false))
        {
            Assert.That(usersRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That(usersRes.Headers.Location?.ToString(), Does.Contain(AdminAuthenticationDefaults.AccessDeniedPath));
        }
    }

    /// <summary>
    /// NC-5f (Domain Isolation): Player website <see cref="WebsiteConfiguration.GoogleClientId"/> is NEVER used
    /// by AdminPanel Model B OAuth.
    /// </summary>
    [Test]
    public async Task NC5_DomainIsolationNeverUsesWebsiteGoogleClientIdAsync()
    {
        await using var harness = await TestHarness.StartAsync(
            useDirectModelB: true,
            configureDirectClientId: string.Empty,
            configureDirectClientSecret: string.Empty,
            websiteGoogleClientId: "player-site-google-client-id").ConfigureAwait(false);

        using var req = new HttpRequestMessage(HttpMethod.Get, AdminAuthenticationDefaults.GoogleStartEndpointPath);
        using var res = await harness.Client.SendAsync(req).ConfigureAwait(false);
        Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(res.Headers.Location?.ToString(), Does.Contain("google-unavailable"));
    }

    /// <summary>
    /// NC-6 (Fallback Guarantee Under Outage / Offline Mode):
    /// When Google OAuth fails/outages (<c>503</c>) on Direct OIDC exchange, callback fails closed (<c>403</c>)
    /// with 0 auth cookies; when Google Sign-In is <c>Disabled</c>, <c>/auth/google/start</c> redirects gracefully
    /// to <c>/login?error=google-unavailable</c>; and under <c>HNMO_DEVELOPER_HUB=off</c>, Username + Password + TOTP
    /// login remains 100% functional for both linked and unlinked admins.
    /// </summary>
    [Test]
    public async Task NC6_OutageAndOfflineFallbackKeepPasswordAndTotpWorkingAsync()
    {
        // Explicit Disabled mode gracefully redirects /auth/google/start -> google-unavailable even with live Hub,
        // and Auto fails closed to Disabled when HNMO_DEVELOPER_HUB=off.
        await using (var disabledHarness = await TestHarness.StartAsync(
            useDirectModelB: false,
            modeOverride: nameof(AdminGoogleSignInMode.Disabled),
            configureDirectClientId: string.Empty,
            configureDirectClientSecret: string.Empty).ConfigureAwait(false))
        {
            using var startReq = new HttpRequestMessage(HttpMethod.Get, AdminAuthenticationDefaults.GoogleStartEndpointPath);
            using var startRes = await disabledHarness.Client.SendAsync(startReq).ConfigureAwait(false);
            Assert.That(startRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That(startRes.Headers.Location?.ToString(), Does.Contain("google-unavailable"));
            Assert.That(disabledHarness.MockUpstream.StartCallCount, Is.EqualTo(0));
        }

        await using (var autoOfflineHarness = await TestHarness.StartAsync(
            useDirectModelB: false,
            modeOverride: string.Empty,
            configureDirectClientId: string.Empty,
            configureDirectClientSecret: string.Empty).ConfigureAwait(false))
        {
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
            using var startReq = new HttpRequestMessage(HttpMethod.Get, AdminAuthenticationDefaults.GoogleStartEndpointPath);
            using var startRes = await autoOfflineHarness.Client.SendAsync(startReq).ConfigureAwait(false);
            Assert.That(startRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That(startRes.Headers.Location?.ToString(), Does.Contain("google-unavailable"));
            Assert.That(autoOfflineHarness.MockUpstream.StartCallCount, Is.EqualTo(0));
        }

        await using var harness = await TestHarness.StartAsync(useDirectModelB: true).ConfigureAwait(false);
        var (linkedUser, linkedKey) = await harness.CreateUserWithAuthenticatorAsync("linked", AdminRoles.Administrator).ConfigureAwait(false);
        await harness.ExternalLogins.BindDirectAsync(linkedUser.Id, ExternalLoginProviders.Google, "sub-linked", "linked@example.com", linkedUser.Id).ConfigureAwait(false);
        await harness.CreateUserAsync("unlinked", AdminRoles.Operator).ConfigureAwait(false);

        // Simulate Google token/JWKS 503 outage in Direct mode -> callback redirects with google-exchange-failed and 0 auth cookies
        harness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-linked", "linked@example.com", EmailVerified: true);
        harness.MockUpstream.SimulateOutage = true;
        var (outageRes, outageCookies) = await harness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false);
        AssertRedirectError(outageRes, "google-exchange-failed");
        Assert.That(outageCookies.Any(c => c.Name == AdminAuthenticationDefaults.CookieName), Is.False);
        Assert.That(harness.Logs.Any(l => l.Contains("direct_token_http_error_503", StringComparison.Ordinal)), Is.True);

        // Offline HNMO_DEVELOPER_HUB=off
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        using (var loginPageRes = await harness.Client.GetAsync(AdminAuthenticationDefaults.LoginPath).ConfigureAwait(false))
        {
            Assert.That(loginPageRes.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var html = await loginPageRes.Content.ReadAsStringAsync().ConfigureAwait(false);
            Assert.That(html, Does.Contain("id=\"login-name\""));
            Assert.That(html, Does.Contain("id=\"login-password\""));
        }

        // Linked user and unlinked user both sign in cleanly via Password + TOTP
        using var scope = harness.Services.CreateScope();
        var loginService = scope.ServiceProvider.GetRequiredService<AdminLoginService>();
        var step1 = await loginService.CheckPasswordAsync("linked", TestPassword, isPersistent: false, fromAfar: true).ConfigureAwait(false);
        Assert.That(step1.Status, Is.EqualTo(AdminLoginStatus.TwoFactorRequired));
        var step2 = await loginService.CheckTwoFactorAsync(TestTotpGenerator.Generate(linkedKey), isRecoveryCode: false).ConfigureAwait(false);
        Assert.That(step2.Status, Is.EqualTo(AdminLoginStatus.Succeeded));

        var localUnlinked = await loginService.CheckPasswordAsync("unlinked", TestPassword, isPersistent: false, fromAfar: false).ConfigureAwait(false);
        Assert.That(localUnlinked.Status, Is.EqualTo(AdminLoginStatus.Succeeded));
    }

    /// <summary>
    /// Must-Fix 1: Even from the host computer (loopback), a Google login for an admin who has 2FA enabled MUST go
    /// through <c>?step=2fa</c> (unless the browser already carries a valid <c>hnmo_admin_trusted</c> cookie).
    /// </summary>
    [Test]
    public async Task MustFix1_HostComputerGoogleLoginRequiresTotpWhenTwoFactorEnabledAsync()
    {
        await using var harness = await TestHarness.StartAsync(useDirectModelB: true).ConfigureAwait(false);
        var (mfaUser, totpKey) = await harness.CreateUserWithAuthenticatorAsync("hostmfa", AdminRoles.Administrator).ConfigureAwait(false);
        await harness.ExternalLogins.BindDirectAsync(mfaUser.Id, ExternalLoginProviders.Google, "sub-host-mfa", "hostmfa@example.com", mfaUser.Id).ConfigureAwait(false);
        harness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-host-mfa", "hostmfa@example.com", EmailVerified: true);

        // Untrusted localhost login -> MUST require TOTP via step=2fa (never issue auth cookie before TOTP!)
        var (stepRes, stepCookies) = await harness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false);
        Assert.That(stepRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(stepRes.Headers.Location?.ToString(), Does.Contain("/login?step=2fa"));
        Assert.That(stepCookies.Any(c => c.Name == AdminAuthenticationDefaults.CookieName), Is.False);
        var ext2fa = stepCookies.FirstOrDefault(c => c.Name == AdminAuthenticationDefaults.PendingExternalTwoFactorCookieName);
        Assert.That(ext2fa, Is.Not.Null);

        AdminLoginResult mfaResult;
        using (var scope = harness.Services.CreateScope())
        {
            var loginSvc = scope.ServiceProvider.GetRequiredService<AdminLoginService>();
            mfaResult = await loginSvc.CheckExternalTwoFactorAsync(ext2fa!.Value, TestTotpGenerator.Generate(totpKey), isRecoveryCode: false, trustBrowser: true).ConfigureAwait(false);
        }

        Assert.That(mfaResult.Status, Is.EqualTo(AdminLoginStatus.Succeeded));
        using var completeReq = new HttpRequestMessage(HttpMethod.Post, AdminAuthenticationDefaults.SignInEndpointPath)
        {
            Content = JsonContent.Create(new { ticket = mfaResult.Ticket }),
        };
        using var completeRes = await harness.Client.SendAsync(completeReq).ConfigureAwait(false);
        Assert.That(completeRes.StatusCode, Is.EqualTo(HttpStatusCode.NoContent));
        var trustedCookie = harness.ExtractCookie(completeRes, TrustedBrowserService.CookieName);
        Assert.That(trustedCookie, Is.Not.Null);

        // Repeat localhost Google login WITH trusted browser cookie -> completes directly with amr=mfa!
        var (trustedRes, trustedCookies) = await harness.ExecuteFullGoogleFlowAsync(fromAfar: false, extraCookie: trustedCookie).ConfigureAwait(false);
        Assert.That(trustedRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(trustedRes.Headers.Location?.ToString(), Does.Not.Contain("step=2fa"));
        Assert.That(trustedCookies.Any(c => c.Name == AdminAuthenticationDefaults.CookieName), Is.True);
    }

    /// <summary>
    /// Stage 2 (1.0.8): Default mode is <see cref="AdminGoogleSignInMode.Auto"/> (activating <see cref="AdminGoogleSignInMode.HubRelay"/>
    /// when <see cref="DeveloperHubAddress.Url"/> points to a safe HTTPS hub), while explicit <c>off</c> and
    /// <c>HNMO_DEVELOPER_HUB=off</c> fail closed cleanly.
    /// </summary>
    [Test]
    public async Task Stage2_DefaultsToAutoHubRelay_HonorsExplicitModes_AndSupportsOfflineFallbackAsync()
    {
        // A: Default config + HTTPS Hub resolves to HubRelay and opens /api/admin-auth/start
        await using (var defaultHarness = await TestHarness.StartAsync(
            useDirectModelB: false,
            modeOverride: string.Empty,
            configureDirectClientId: string.Empty,
            configureDirectClientSecret: string.Empty).ConfigureAwait(false))
        {
            using var scope = defaultHarness.Services.CreateScope();
            var googleAuth = scope.ServiceProvider.GetRequiredService<AdminGoogleAuthService>();
            Assert.That(googleAuth.IsAvailable(), Is.True);
            Assert.That(googleAuth.GetActiveMode(), Is.EqualTo(AdminGoogleSignInMode.HubRelay));

            // Turning HNMO_DEVELOPER_HUB=off switches Auto cleanly to Disabled
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
            Assert.That(googleAuth.IsAvailable(), Is.False);
            Assert.That(googleAuth.GetActiveMode(), Is.EqualTo(AdminGoogleSignInMode.Disabled));
        }

        // B: Explicit mode=off stays Disabled even with live HTTPS Hub
        await using (var explicitOffHarness = await TestHarness.StartAsync(
            useDirectModelB: false,
            modeOverride: nameof(AdminGoogleSignInMode.Disabled),
            configureDirectClientId: string.Empty,
            configureDirectClientSecret: string.Empty).ConfigureAwait(false))
        {
            using var scope = explicitOffHarness.Services.CreateScope();
            var googleAuth = scope.ServiceProvider.GetRequiredService<AdminGoogleAuthService>();
            Assert.That(googleAuth.IsAvailable(), Is.False);

            using var req = new HttpRequestMessage(HttpMethod.Get, AdminAuthenticationDefaults.GoogleStartEndpointPath);
            using var res = await explicitOffHarness.Client.SendAsync(req).ConfigureAwait(false);
            Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That(res.Headers.Location?.ToString(), Does.Contain("google-unavailable"));
            Assert.That(explicitOffHarness.MockUpstream.StartCallCount, Is.EqualTo(0));
        }

        Assert.That(HostSettingsValidator.IsValidAdminGoogleMode(string.Empty), Is.True);
        Assert.That(HostSettingsValidator.IsValidAdminGoogleMode("auto"), Is.True);
        Assert.That(HostSettingsValidator.IsValidAdminGoogleMode("hub_relay"), Is.True);
        Assert.That(HostSettingsValidator.IsValidAdminGoogleMode("hubrelay"), Is.True);
        Assert.That(HostSettingsValidator.IsValidAdminGoogleMode("direct"), Is.True);
        Assert.That(HostSettingsValidator.IsValidAdminGoogleMode("off"), Is.True);
        Assert.That(HostSettingsValidator.IsValidAdminGoogleMode("disabled"), Is.True);
        Assert.That(HostSettingsValidator.IsValidAdminGoogleMode("invalid-mode"), Is.False);

        Assert.That(new AdminGoogleAuthOptions().Mode, Is.EqualTo(AdminGoogleSignInMode.Auto));
        Assert.That(AdminGoogleAuthService.TryParseMode(string.Empty, out var emptyMode) && emptyMode == AdminGoogleSignInMode.Auto, Is.True);
        Assert.That(AdminGoogleAuthService.TryParseMode("auto", out var autoMode) && autoMode == AdminGoogleSignInMode.Auto, Is.True);
        Assert.That(AdminGoogleAuthService.TryParseMode("hub_relay", out var hubRelayMode) && hubRelayMode == AdminGoogleSignInMode.HubRelay, Is.True);
        Assert.That(AdminGoogleAuthService.TryParseMode("hubrelay", out var hubRelayAlias) && hubRelayAlias == AdminGoogleSignInMode.HubRelay, Is.True);
        Assert.That(AdminGoogleAuthService.TryParseMode("direct", out var directMode) && directMode == AdminGoogleSignInMode.Direct, Is.True);
        Assert.That(AdminGoogleAuthService.TryParseMode("off", out var offMode) && offMode == AdminGoogleSignInMode.Disabled, Is.True);
    }

    /// <summary>
    /// Stage 2 End-to-End Hub Relay OIDC:
    /// verifies strict Ed25519 key separation (<c>admin</c> vs <c>hnmo-host-link</c>), canonical Hub issuer enforcement,
    /// anti-replay <c>jti</c>, 2FA-deferred and immediate <c>hostLink</c> persistence to <c>developer-hub.json</c>
    /// (verified offline when Hub is off), and K3 prevention of non-host link overwrite.
    /// </summary>
    [Test]
    public async Task Stage2_HubRelayOidc_EnforcesStrictKeysIssuerAndPersistsVerifiedHostLinkAsync()
    {
        var previousStateFile = DeveloperHub.StateFile;
        var previousMachine = DeveloperHub.MachineId;
        var previousLegacyMachine = DeveloperHub.LegacyMachineId;
        var previousFolder = DeveloperHub.FolderCode;
        try
        {
            await using var harness = await TestHarness.StartAsync(
                useDirectModelB: false,
                modeOverride: nameof(AdminGoogleSignInMode.Auto),
                configureDirectClientId: string.Empty,
                configureDirectClientSecret: string.Empty).ConfigureAwait(false);

            var saveDir = Path.Combine(harness.TempDirectoryPath, "save");
            var stateFile = Path.Combine(saveDir, HubFolderLimits.StateFileName);
            DeveloperHub.StateFile = stateFile;
            DeveloperHub.MachineId = HostMachineIdentity.MachineId;
            DeveloperHub.LegacyMachineId = HostMachineIdentity.LegacyMachineId;
            DeveloperHub.FolderCode = FolderIdentity.CodeForSaveDirectory(saveDir);
            DeveloperHub.ResetMemoryState();

            var hostUser = await harness.CreateUserAsync("hostrelay", AdminRoles.Administrator).ConfigureAwait(false);
            await harness.ExternalLogins.BindDirectAsync(hostUser.Id, ExternalLoginProviders.Google, "sub-host-relay", "hostrelay@gmail.com", hostUser.Id).ConfigureAwait(false);
            harness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-host-relay", "hostrelay@gmail.com", EmailVerified: true);

            // 1. Happy path: local Host Administrator signs in via Google (HNMO Hub) -> gets auth cookie AND verified HostLink receipt!
            var (okRes, okCookies) = await harness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false);
            Assert.That(okRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That(okCookies.Any(c => c.Name == AdminAuthenticationDefaults.CookieName), Is.True);
            Assert.That(harness.MockUpstream.RelayStartCallCount, Is.EqualTo(1));
            Assert.That(harness.MockUpstream.RelayExchangeCallCount, Is.EqualTo(1));

            // Switch Hub offline and verify HostAccountLink status strictly offline (via ephemeral test key vs embedded production key).
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
            Assert.That(DeveloperHub.IsHostLinkedToHub().IsLinked, Is.False, "Ephemeral test-signed receipt must NOT validate under production embedded hub-link-pub.pem.");
            var offlineStatus = TestHarness.IsHostLinkedWithTestKey(harness.MockUpstream.HostLinkPublicKeyBytes);
            Assert.That(offlineStatus.IsLinked, Is.True, offlineStatus.Reason);
            Assert.That(offlineStatus.Purpose, Is.EqualTo("admin"));
            Assert.That(offlineStatus.AuthMethod, Is.EqualTo("google-relay"));
            Assert.That(offlineStatus.MaskedEmail, Is.EqualTo(AdminGoogleAuthService.MaskEmail("hostrelay@gmail.com")));
            Assert.That(offlineStatus.AuthMethods, Does.Contain("google"));
            var savedLink = DeveloperHub.ReadState().HostAccountLink;
            Assert.That(savedLink?.ExpiresAtUtc, Is.Not.Null);
            Assert.That(savedLink?.PinnedPublicKeyPem, Is.Null, "PinnedPublicKeyPem must never be stored or trusted.");
            Assert.That(DeveloperHub.ReadState().HostAccountToken, Is.EqualTo("hub_acc_token_01"), "every later sign-in keeps the server signed in too");
            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, HubBaseUrl);

            // 1b. A hub that sends no sign-in for the server yet: the host still gets in, a sign-in that holds stays, and a
            // refused one is given up, so that the plan page doesn't ask for the sign-in again and again.
            harness.MockUpstream.AccountToken = null;
            foreach (var refused in new[] { false, true })
            {
                DeveloperHub.ChangeState(s => s.HostAccountRefusedUtc = refused ? DateTime.UtcNow : null);
                var (olderRes, olderCookies) = await harness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false);
                Assert.That(olderRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
                Assert.That(olderCookies.Any(c => c.Name == AdminAuthenticationDefaults.CookieName), Is.True);
                Assert.That(TestHarness.IsHostLinkedWithTestKey(harness.MockUpstream.HostLinkPublicKeyBytes).IsLinked, Is.True);
                Assert.That(DeveloperHub.ReadState().HostAccountToken, Is.EqualTo(refused ? null : "hub_acc_token_01"));
                Assert.That(DeveloperHub.IsAccountSignInMissing(DeveloperHub.ReadState()), Is.EqualTo(refused));
            }

            harness.MockUpstream.AccountToken = "hub_acc_token_01";

            // 2. Host with 2FA enabled: receipt MUST NOT persist while pending step=2fa; commits only after valid TOTP!
            DeveloperHub.ClearHostAccountLink();
            Assert.That(TestHarness.IsHostLinkedWithTestKey(harness.MockUpstream.HostLinkPublicKeyBytes).IsLinked, Is.False);
            var (mfaUser, totpKey) = await harness.CreateUserWithAuthenticatorAsync("hostmfa2", AdminRoles.Administrator).ConfigureAwait(false);
            await harness.ExternalLogins.BindDirectAsync(mfaUser.Id, ExternalLoginProviders.Google, "sub-host-mfa2", "hostmfa2@gmail.com", mfaUser.Id).ConfigureAwait(false);
            harness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-host-mfa2", "hostmfa2@gmail.com", EmailVerified: true);

            var (stepRes, stepCookies) = await harness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false);
            Assert.That(stepRes.Headers.Location?.ToString(), Does.Contain("/login?step=2fa"));
            Assert.That(TestHarness.IsHostLinkedWithTestKey(harness.MockUpstream.HostLinkPublicKeyBytes).IsLinked, Is.False, "Receipt must NOT persist before 2FA code succeeds.");

            var ext2fa = stepCookies.First(c => c.Name == AdminAuthenticationDefaults.PendingExternalTwoFactorCookieName);
            using (var scope = harness.Services.CreateScope())
            {
                var loginSvc = scope.ServiceProvider.GetRequiredService<AdminLoginService>();
                var totpResult = await loginSvc.CheckExternalTwoFactorAsync(ext2fa.Value, TestTotpGenerator.Generate(totpKey), isRecoveryCode: false).ConfigureAwait(false);
                Assert.That(totpResult.Status, Is.EqualTo(AdminLoginStatus.Succeeded));
            }

            var linkedAfter2fa = TestHarness.IsHostLinkedWithTestKey(harness.MockUpstream.HostLinkPublicKeyBytes);
            Assert.That(linkedAfter2fa.IsLinked, Is.True, "Verified receipt must persist after 2FA verification succeeds.");

            // 3. K3 protection: an invited Operator signing in via HubRelay cannot overwrite HostAccountLink!
            DeveloperHub.ClearHostAccountLink();
            var opUser = await harness.CreateUserAsync("oprelay", AdminRoles.Operator).ConfigureAwait(false);
            await harness.ExternalLogins.BindDirectAsync(opUser.Id, ExternalLoginProviders.Google, "sub-op-relay", "oprelay@gmail.com", hostUser.Id).ConfigureAwait(false);
            harness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-op-relay", "oprelay@gmail.com", EmailVerified: true);
            var (opRes, opCookies) = await harness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false);
            Assert.That(opRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That(opCookies.Any(c => c.Name == AdminAuthenticationDefaults.CookieName), Is.True);
            Assert.That(TestHarness.IsHostLinkedWithTestKey(harness.MockUpstream.HostLinkPublicKeyBytes).IsLinked, Is.False, "Non-Administrator must not persist folder host link.");

            // Restore Administrator target for security refusal checks
            harness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-host-relay", "hostrelay@gmail.com", EmailVerified: true);

            // 4a. Reject raw unprefixed Ed25519 signature on admin-auth assertion (requires HNMO-ADMIN-AUTH-V1\n domain separation).
            harness.MockUpstream.UseRawAdminAuthSignature = true;
            AssertRedirectError((await harness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false)).Response, "google-exchange-failed");
            Assert.That(harness.Logs.Any(l => l.Contains("hub_signature_invalid", StringComparison.Ordinal)), Is.True);
            harness.MockUpstream.UseRawAdminAuthSignature = false;

            // 4. Reject random Netlify deploy-preview / mismatched iss on admin assertion
            harness.MockUpstream.OverrideIssuer = "https://deploy-preview-65--hnmo.netlify.app";
            AssertRedirectError((await harness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false)).Response, "google-exchange-failed");
            Assert.That(harness.Logs.Any(l => l.Contains("hub_claim_iss_mismatch", StringComparison.Ordinal)), Is.True);
            harness.MockUpstream.OverrideIssuer = null;

            // 5. Reject relay assertion declaring wrong purpose ("hnmo-host-link" instead of "admin")
            harness.MockUpstream.OverrideRelayAssertionPurpose = "hnmo-host-link";
            AssertRedirectError((await harness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false)).Response, "google-exchange-failed");
            Assert.That(harness.Logs.Any(l => l.Contains("hub_claim_purpose_invalid", StringComparison.Ordinal)), Is.True);
            harness.MockUpstream.OverrideRelayAssertionPurpose = null;

            // 6. Reject cross-origin relayStartUrl from /api/admin-auth/start
            harness.MockUpstream.OverrideRelayStartUrl = "https://evil.example/steal-login";
            var crossStartRes = await harness.Client.GetAsync(AdminAuthenticationDefaults.GoogleStartEndpointPath).ConfigureAwait(false);
            Assert.That(crossStartRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That(crossStartRes.Headers.Location?.ToString(), Does.Contain("google-unavailable"));
            harness.MockUpstream.OverrideRelayStartUrl = null;

            // 7. Reject hostLink receipt signed with admin-auth key OR /api/hub-link/key claiming purpose:"admin" (fails closed as unlinked!)
            DeveloperHub.ClearHostAccountLink();
            harness.MockUpstream.SignHostLinkWithAdminKey = true;
            var (signedWrongRes, signedWrongCookies) = await harness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false);
            Assert.That(signedWrongRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That(signedWrongCookies.Any(c => c.Name == AdminAuthenticationDefaults.CookieName), Is.True);
            Assert.That(TestHarness.IsHostLinkedWithTestKey(harness.MockUpstream.HostLinkPublicKeyBytes).IsLinked, Is.False, "HostLink receipt signed with admin-auth key must fail closed as unlinked.");
            harness.MockUpstream.SignHostLinkWithAdminKey = false;

            // 8. Reject /api/hub-link/key returning purpose:"admin" even when receipt key matches!
            await using var isolatedPurposeHarness = await TestHarness.StartAsync(
                useDirectModelB: false,
                modeOverride: nameof(AdminGoogleSignInMode.HubRelay),
                configureDirectClientId: string.Empty,
                configureDirectClientSecret: string.Empty).ConfigureAwait(false);
            var isoUser = await isolatedPurposeHarness.CreateUserAsync("hostiso", AdminRoles.Administrator).ConfigureAwait(false);
            await isolatedPurposeHarness.ExternalLogins.BindDirectAsync(isoUser.Id, ExternalLoginProviders.Google, "sub-iso", "iso@gmail.com", isoUser.Id).ConfigureAwait(false);
            isolatedPurposeHarness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-iso", "iso@gmail.com", EmailVerified: true);
            isolatedPurposeHarness.MockUpstream.OverrideHostLinkKeyEndpointPurpose = "admin";
            DeveloperHub.StateFile = Path.Combine(isolatedPurposeHarness.TempDirectoryPath, "save", HubFolderLimits.StateFileName);
            DeveloperHub.FolderCode = FolderIdentity.CodeForSaveDirectory(Path.Combine(isolatedPurposeHarness.TempDirectoryPath, "save"));
            DeveloperHub.ResetMemoryState();
            await isolatedPurposeHarness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false);
            Assert.That(TestHarness.IsHostLinkedWithTestKey(isolatedPurposeHarness.MockUpstream.HostLinkPublicKeyBytes).IsLinked, Is.False, "/api/hub-link/key with purpose=admin must be rejected fail-closed as unlinked.");

            // 9. Reject /api/admin-auth/public-key returning purpose:"hnmo-host-link" (strict one key, one purpose)
            await using var badAdminKeyHarness = await TestHarness.StartAsync(
                useDirectModelB: false,
                modeOverride: nameof(AdminGoogleSignInMode.HubRelay),
                configureDirectClientId: string.Empty,
                configureDirectClientSecret: string.Empty).ConfigureAwait(false);
            var badKeyUser = await badAdminKeyHarness.CreateUserAsync("hostbadk", AdminRoles.Administrator).ConfigureAwait(false);
            await badAdminKeyHarness.ExternalLogins.BindDirectAsync(badKeyUser.Id, ExternalLoginProviders.Google, "sub-badk", "badk@gmail.com", badKeyUser.Id).ConfigureAwait(false);
            badAdminKeyHarness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-badk", "badk@gmail.com", EmailVerified: true);
            badAdminKeyHarness.MockUpstream.OverrideAdminKeyEndpointPurpose = "hnmo-host-link";
            AssertRedirectError((await badAdminKeyHarness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false)).Response, "google-exchange-failed");
            Assert.That(badAdminKeyHarness.Logs.Any(l => l.Contains("hub_admin_key_unavailable", StringComparison.Ordinal)), Is.True);

            // 10. Reject live key collision when /api/hub-link/key serves the same public key as /api/admin-auth/public-key
            await using var collideHarness = await TestHarness.StartAsync(
                useDirectModelB: false,
                modeOverride: nameof(AdminGoogleSignInMode.HubRelay),
                configureDirectClientId: string.Empty,
                configureDirectClientSecret: string.Empty).ConfigureAwait(false);
            var colUser = await collideHarness.CreateUserAsync("hostcol", AdminRoles.Administrator).ConfigureAwait(false);
            await collideHarness.ExternalLogins.BindDirectAsync(colUser.Id, ExternalLoginProviders.Google, "sub-col", "col@gmail.com", colUser.Id).ConfigureAwait(false);
            collideHarness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-col", "col@gmail.com", EmailVerified: true);
            collideHarness.MockUpstream.SignHostLinkWithAdminKey = true;
            collideHarness.MockUpstream.CollideHubKeys = true;
            DeveloperHub.StateFile = Path.Combine(collideHarness.TempDirectoryPath, "save", HubFolderLimits.StateFileName);
            DeveloperHub.FolderCode = FolderIdentity.CodeForSaveDirectory(Path.Combine(collideHarness.TempDirectoryPath, "save"));
            DeveloperHub.ResetMemoryState();
            var (colRes, colCookies) = await collideHarness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false);
            Assert.That(colRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That(colCookies.Any(c => c.Name == AdminAuthenticationDefaults.CookieName), Is.True);
            Assert.That(TestHarness.IsHostLinkedWithTestKey(collideHarness.MockUpstream.HostLinkPublicKeyBytes).IsLinked, Is.False, "Colliding /api/admin-auth/public-key and /api/hub-link/key must be rejected.");
        }
        finally
        {
            DeveloperHub.StateFile = previousStateFile;
            DeveloperHub.MachineId = previousMachine;
            DeveloperHub.LegacyMachineId = previousLegacyMachine;
            DeveloperHub.FolderCode = previousFolder;
            DeveloperHub.ResetMemoryState();
        }
    }

    /// <summary>
    /// Should-Fix 4: The <c>AllowGoogleWithoutLocalTotpFromAfar</c> bypass setting does not exist on options or settings.
    /// </summary>
    [Test]
    public void ShouldFix4_NoAllowGoogleWithoutLocalTotpFromAfarBypassExists()
    {
        Assert.That(typeof(HostSettings).GetProperty("AllowGoogleWithoutLocalTotpFromAfar"), Is.Null);
        Assert.That(typeof(AdminGoogleAuthOptions).GetProperty("AllowGoogleWithoutLocalTotpFromAfar"), Is.Null);
    }

    /// <summary>
    /// Verifies Release anti-forge guards (<c>AllowTestOverrides = false</c>): refuses <c>HubBaseUrlOverride</c>,
    /// non-<c>hnmo.au</c> <c>HNMO_DEVELOPER_HUB</c> URLs, config public key overrides, and runtime key fetching,
    /// while cleanly treating <c>off</c> as disabled.
    /// </summary>
    [Test]
    public async Task ReleaseProductionGuardsRejectOverridesPinnedKeysAndNonHubOriginsAsync()
    {
#if !DEBUG
        await using var prodHarness = await TestHarness.StartAsync(
            useDirectModelB: false,
            modeOverride: nameof(AdminGoogleSignInMode.Auto),
            configureDirectClientId: string.Empty,
            configureDirectClientSecret: string.Empty,
            allowTestOverrides: false,
            extraConfig: new Dictionary<string, string?>
            {
                ["AdminPanel:Auth:Google:HubBaseUrlOverride"] = HubBaseUrl,
                ["AdminPanel:Auth:Google:HubEd25519PublicKeyPem"] = "-----BEGIN PUBLIC KEY-----\nMCowBQYDK2VwAyEA0000000000000000000000000000000000000000000=\n-----END PUBLIC KEY-----",
                ["AdminPanel:Auth:Google:HubLinkEd25519PublicKeyPem"] = "-----BEGIN PUBLIC KEY-----\nMCowBQYDK2VwAyEA1111111111111111111111111111111111111111111=\n-----END PUBLIC KEY-----",
            }).ConfigureAwait(false);

        using var scope = prodHarness.Services.CreateScope();
        var googleAuth = scope.ServiceProvider.GetRequiredService<AdminGoogleAuthService>();

        // TestHarness sets HNMO_DEVELOPER_HUB=https://hub.example.test -> rejected in Release despite HubBaseUrlOverride.
        Assert.That(googleAuth.IsAvailable(), Is.False);
        Assert.That(googleAuth.GetActiveMode(), Is.EqualTo(AdminGoogleSignInMode.Disabled));

        // HNMO_DEVELOPER_HUB=off cleanly maps to Disabled.
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "off");
        Assert.That(googleAuth.GetActiveMode(), Is.EqualTo(AdminGoogleSignInMode.Disabled));

        // Only canonical https://hnmo.au activates HubRelay, and runtime key overrides are ignored (403 on mock test key).
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hnmo.au");
        Assert.That(googleAuth.GetActiveMode(), Is.EqualTo(AdminGoogleSignInMode.HubRelay));
        var prodAdmin = await prodHarness.CreateUserAsync("prodhost", AdminRoles.Administrator).ConfigureAwait(false);
        await prodHarness.ExternalLogins.BindDirectAsync(prodAdmin.Id, ExternalLoginProviders.Google, "sub-prod", "prod@gmail.com", prodAdmin.Id).ConfigureAwait(false);
        prodHarness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-prod", "prod@gmail.com", EmailVerified: true);
        var (prodRes, _) = await prodHarness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false);
        AssertRedirectError(prodRes, "google-exchange-failed");
#else
        await Task.CompletedTask.ConfigureAwait(false);
        Assert.Pass("Release-specific preprocessor guards verified in -c Release CI runs.");
#endif
    }

    /// <summary>
    /// Upgrade guarantee: an existing host whose <c>hostsettings.json</c> lacks <c>AdminGoogleSignInMode</c>
    /// defaults cleanly to <c>Auto</c> (<c>HubRelay</c>) and keeps username + password + TOTP login 100% functional
    /// when HNMO Hub is unreachable (<c>503</c>).
    /// </summary>
    [Test]
    public async Task UpgradeHostWithoutAdminGoogleSettingDefaultsToAutoAndAllowsOfflinePasswordFallbackAsync()
    {
        await using var harness = await TestHarness.StartAsync(
            useDirectModelB: false,
            modeOverride: string.Empty,
            configureDirectClientId: string.Empty,
            configureDirectClientSecret: string.Empty,
            allowTestOverrides: false).ConfigureAwait(false);

        var settingsPath = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName)!;
        await File.WriteAllTextAsync(settingsPath, "{\"ServerName\":\"Upgraded Host\"}").ConfigureAwait(false);
        Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, "https://hnmo.au");

        using (var scope = harness.Services.CreateScope())
        {
            var googleAuth = scope.ServiceProvider.GetRequiredService<AdminGoogleAuthService>();
            Assert.That(googleAuth.GetActiveMode(), Is.EqualTo(AdminGoogleSignInMode.HubRelay));
        }

        var (adminUser, totpKey) = await harness.CreateUserWithAuthenticatorAsync("upgradedhost", AdminRoles.Administrator).ConfigureAwait(false);
        harness.MockUpstream.SimulateOutage = true;

        using (var outageStart = await harness.Client.GetAsync(AdminAuthenticationDefaults.GoogleStartEndpointPath).ConfigureAwait(false))
        {
            Assert.That(outageStart.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That(outageStart.Headers.Location?.ToString(), Does.Contain("google-unavailable"));
        }

        using var loginScope = harness.Services.CreateScope();
        var loginService = loginScope.ServiceProvider.GetRequiredService<AdminLoginService>();
        var passStep = await loginService.CheckPasswordAsync(adminUser.LoginName, TestPassword, isPersistent: false, fromAfar: true).ConfigureAwait(false);
        Assert.That(passStep.Status, Is.EqualTo(AdminLoginStatus.TwoFactorRequired));
        var totpStep = await loginService.CheckTwoFactorAsync(TestTotpGenerator.Generate(totpKey), isRecoveryCode: false).ConfigureAwait(false);
        Assert.That(totpStep.Status, Is.EqualTo(AdminLoginStatus.Succeeded));
    }

    /// <summary>
    /// Verifies the live Hub-relay claim shape (<c>nonce == nonceHash</c>) passes validation while any mismatch
    /// in <c>nonce</c> or <c>nonceHash</c> fails closed with <c>hub_claim_nonce_mismatch</c> mapped to <c>nonce</c>.
    /// </summary>
    [Test]
    public async Task HubRelayNonceClaimMatchesLiveContractAndFailsClosedOnMismatchAsync()
    {
        await using var harness = await TestHarness.StartAsync(
            useDirectModelB: false,
            modeOverride: nameof(AdminGoogleSignInMode.HubRelay),
            configureDirectClientId: string.Empty,
            configureDirectClientSecret: string.Empty).ConfigureAwait(false);
        var admin = await harness.CreateUserAsync("livehubhost", AdminRoles.Administrator).ConfigureAwait(false);
        await harness.ExternalLogins.BindDirectAsync(admin.Id, ExternalLoginProviders.Google, "sub-live-hub", "owner@example.com", admin.Id).ConfigureAwait(false);
        harness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-live-hub", "owner@example.com", EmailVerified: true);

        // Live Hub shape: { nonce: <nonceHash>, nonceHash: <nonceHash> } succeeds.
        harness.MockUpstream.EmitLiveNonceAsHash = true;
        harness.MockUpstream.OverrideRelayNonce = null;
        harness.MockUpstream.OverrideRelayNonceHash = null;
        var (okRes, _) = await harness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false);
        Assert.That(okRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(okRes.Headers.Location?.ToString(), Is.EqualTo("/"));

        // Negative 1: wrong nonce with valid nonceHash fails closed.
        harness.MockUpstream.OverrideRelayNonce = "wrong-nonce";
        harness.MockUpstream.OverrideRelayNonceHash = null;
        var (badNonceRes, _) = await harness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false);
        AssertRedirectError(badNonceRes, "google-exchange-failed");
        Assert.That(harness.Logs.Any(l => l.Contains("hub_claim_nonce_mismatch", StringComparison.Ordinal)), Is.True);

        // Negative 2: wrong nonceHash with valid nonce fails closed.
        harness.MockUpstream.OverrideRelayNonce = null;
        harness.MockUpstream.OverrideRelayNonceHash = "wrong-nonce-hash";
        var (badHashRes, _) = await harness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false);
        AssertRedirectError(badHashRes, "google-exchange-failed");

        // Negative 3: both nonce and nonceHash wrong fails closed.
        harness.MockUpstream.OverrideRelayNonce = "wrong-nonce";
        harness.MockUpstream.OverrideRelayNonceHash = "wrong-nonce-hash";
        var (bothBadRes, _) = await harness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false);
        AssertRedirectError(bothBadRes, "google-exchange-failed");

        Assert.That(AdminGoogleAuthService.MapVerificationFailureReasonCode("hub_claim_nonce_mismatch"), Is.EqualTo("nonce"));
        Assert.That(AdminGoogleAuthService.NormalizeVerifyReasonCode("nonce"), Is.EqualTo("nonce"));
        Assert.That(AdminGoogleAuthService.NormalizeVerifyReasonCode("raw-internal-exception"), Is.EqualTo("claims"));
    }

    /// <summary>
    /// Should-Fix 5: Invites carry 24h <c>ExpiresUtc</c> &amp; one-time consumption, ALWAYS require actor re-auth
    /// (even for non-Administrator targets), and set <c>AdminUser.ExternalLoginNotice</c> for target users.
    /// </summary>
    [Test]
    public async Task ShouldFix5_InviteExpiryOneTimeUseMandatoryReauthAndTargetNoticeAsync()
    {
        await using var harness = await TestHarness.StartAsync(useDirectModelB: true).ConfigureAwait(false);
        var host = await harness.CreateUserAsync("host_s5", AdminRoles.Administrator).ConfigureAwait(false);
        var op1 = await harness.CreateUserAsync("op_s5_1", AdminRoles.Operator).ConfigureAwait(false);
        var op2 = await harness.CreateUserAsync("op_s5_2", AdminRoles.CashShop).ConfigureAwait(false);

        // Always require actor re-auth even for non-Administrator targets!
        var mgmt = harness.CreateUserManagementService(host.Id);
        Assert.That(await mgmt.InviteGoogleAsync(op1, "op_s5_1@example.com", actorReauthSecret: null).ConfigureAwait(false), Is.False);
        Assert.That(await harness.ExternalLogins.GetByUserIdAsync(op1.Id).ConfigureAwait(false), Is.Null);

        Assert.That(await mgmt.InviteGoogleAsync(op1, "op_s5_1@example.com", actorReauthSecret: TestPassword).ConfigureAwait(false), Is.True);
        var op1Invite = await harness.ExternalLogins.GetByUserIdAsync(op1.Id).ConfigureAwait(false);
        Assert.That(op1Invite, Is.Not.Null);
        Assert.That(op1Invite!.ExpiresUtc, Is.Not.Null);
        Assert.That((op1Invite.ExpiresUtc!.Value - op1Invite.CreatedAtUtc).TotalHours, Is.EqualTo(24).Within(0.1));

        var refreshedOp1 = await harness.Users.GetByIdAsync(op1.Id).ConfigureAwait(false);
        Assert.That(refreshedOp1!.ExternalLoginNotice, Does.Contain("invited"));

        // Unlinking non-Administrator also requires reauth and sets unlinked notice
        Assert.That(await mgmt.UnlinkGoogleAsync(op1, actorReauthSecret: null).ConfigureAwait(false), Is.False);
        Assert.That(await mgmt.UnlinkGoogleAsync(op1, actorReauthSecret: TestPassword).ConfigureAwait(false), Is.True);
        refreshedOp1 = await harness.Users.GetByIdAsync(op1.Id).ConfigureAwait(false);
        Assert.That(refreshedOp1!.ExternalLoginNotice, Does.Contain("unlinked"));

        // Claiming an invite marks ConsumedAtUtc and rejects claiming a second time for a different sub
        Assert.That(await mgmt.InviteGoogleAsync(op2, "op_s5_2@example.com", actorReauthSecret: TestPassword).ConfigureAwait(false), Is.True);
        var claimed = await harness.ExternalLogins.ResolveOrClaimForLoginAsync(ExternalLoginProviders.Google, "sub-op2-first", "op_s5_2@example.com").ConfigureAwait(false);
        Assert.That(claimed.Status, Is.EqualTo(AdminExternalLoginResolveStatus.ClaimedInvite));
        Assert.That(claimed.Login!.ConsumedAtUtc, Is.Not.Null);
        var secondAttempt = await harness.ExternalLogins.ResolveOrClaimForLoginAsync(ExternalLoginProviders.Google, "sub-op2-second", "op_s5_2@example.com").ConfigureAwait(false);
        Assert.That(secondAttempt.Status, Is.EqualTo(AdminExternalLoginResolveStatus.NotLinked));
    }

    /// <summary>
    /// Should-Fix 6: <see cref="AdminLoginService.VerifyUserSecretAsync"/> increments failed access attempts and enforces lockout.
    /// </summary>
    [Test]
    public async Task ShouldFix6_VerifyUserSecretLocksOutAfterMaxFailedAttemptsAsync()
    {
        await using var harness = await TestHarness.StartAsync(useDirectModelB: true).ConfigureAwait(false);
        var user = await harness.CreateUserAsync("lockcheck", AdminRoles.Operator).ConfigureAwait(false);
        using var scope = harness.Services.CreateScope();
        var loginSvc = scope.ServiceProvider.GetRequiredService<AdminLoginService>();

        for (var i = 0; i < 6; i++)
        {
            Assert.That(await loginSvc.VerifyUserSecretAsync(user, "definitely-wrong-secret").ConfigureAwait(false), Is.False);
            user = (await harness.Users.GetByIdAsync(user.Id).ConfigureAwait(false))!;
        }

        Assert.That(user.LockoutEnd, Is.Not.Null.And.GreaterThan(DateTimeOffset.UtcNow));
        Assert.That(await loginSvc.VerifyUserSecretAsync(user, TestPassword).ConfigureAwait(false), Is.False, "Locked-out user must fail even with right secret.");
    }

    /// <summary>
    /// Should-Fix 9: Classic (<c>/classic</c> and root admin path), Season 9 (<c>/s9</c>), and Arena (<c>/arena</c>)
    /// <c>PathBase</c> values are preserved end-to-end in <c>redirect_uri</c>, <c>aud</c>, and cookie <c>Path</c>.
    /// </summary>
    [Test]
    public async Task ShouldFix9_ClassicS9AndArenaMultiRealmPathBasesPreservedAsync()
    {
        await using var harness = await TestHarness.StartAsync(useDirectModelB: true).ConfigureAwait(false);
        var (user, _) = await harness.CreateUserWithAuthenticatorAsync("multi", AdminRoles.Administrator).ConfigureAwait(false);
        await harness.ExternalLogins.BindDirectAsync(user.Id, ExternalLoginProviders.Google, "sub-multi", "multi@example.com", user.Id).ConfigureAwait(false);
        harness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-multi", "multi@example.com", EmailVerified: true);
        var trustedToken = harness.Services.GetRequiredService<TrustedBrowserService>().Issue(user);
        var trustedCookie = new CookieHeaderValue(TrustedBrowserService.CookieName, trustedToken, Secure: false, HttpOnly: true, Path: "/");

        foreach (var (suffix, expectedPath) in new[]
        {
            (string.Empty, AdminPath),
            ("/s9", $"{AdminPath}/s9"),
            ("/arena", $"{AdminPath}/arena"),
            ("/classic", $"{AdminPath}/classic"),
        })
        {
            var start = await harness.StartGoogleAuthAsync(fromAfar: true, realmPathSuffix: suffix).ConfigureAwait(false);
            Assert.That(harness.MockUpstream.LastCallbackUrl, Is.EqualTo($"{PublicOrigin}{expectedPath}/auth/google/callback"), suffix);

            using var cbReq = harness.CreateCallbackRequest(start.RelayCode, start.State, start.OAuthCookie, fromAfar: true, extraCookie: trustedCookie, realmPathSuffix: suffix);
            using var cbRes = await harness.Client.SendAsync(cbReq).ConfigureAwait(false);
            Assert.That(cbRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect), suffix);
            var authCookie = harness.ExtractCookie(cbRes, AdminAuthenticationDefaults.CookieName);
            Assert.That(authCookie, Is.Not.Null, suffix);
            Assert.That(authCookie!.Path, Is.EqualTo(expectedPath), suffix);
        }
    }

    /// <summary>
    /// Verifies <see cref="AdminGoogleAuthStateStore"/> skips creating circuit handoff entries when neither valid
    /// pending external 2FA nor valid trusted-browser cookies exist, rejects malformed tokens, and enforces a
    /// bounded cap with oldest eviction under flood.
    /// </summary>
    [Test]
    public void LoginCircuitHandoffStoreSkipsEmptyAndEnforcesBoundedCapacity()
    {
        var dp = Microsoft.AspNetCore.DataProtection.DataProtectionProvider.Create("HNMO.Tests.CircuitCap");
        var stateStore = new AdminGoogleAuthStateStore(dp);
        var trustedBrowsers = new TrustedBrowserService(dp);
        var trustedUser = new AdminUser { Id = Guid.NewGuid(), LoginName = "cap-user", SecurityStamp = "stamp-cap" };

        // 1) Empty cookies (anonymous /login) must return null and allocate 0 server-side entries
        Assert.That(stateStore.TryCreateLoginCircuitHandoff(externalTwoFactorCookie: null, isFromAfar: true, trustedBrowserCookie: null, canUseGoogleOnThisRequest: true), Is.Null);
        Assert.That(stateStore.TryCreateLoginCircuitHandoff(externalTwoFactorCookie: string.Empty, isFromAfar: false, trustedBrowserCookie: string.Empty, canUseGoogleOnThisRequest: false), Is.Null);
        Assert.That(stateStore.LoginCircuitHandoffCount, Is.EqualTo(0));

        // 2) Sustained flood of valid cookie-backed handoffs must stay capped cleanly and evict oldest entries
        const int totalToInsert = AdminGoogleAuthStateStore.MaxLoginCircuitHandoffs + 30;
        var createdIds = new List<string>(totalToInsert);
        for (var i = 0; i < totalToInsert; i++)
        {
            var extCookie = i % 2 == 0
                ? stateStore.CreatePendingExternalTwoFactor(trustedUser.Id, ExternalLoginProviders.Google, $"sub-{i}", "servers")
                : null;
            var trustedCookie = i % 2 == 1
                ? trustedBrowsers.Issue(trustedUser)
                : null;
            var id = stateStore.TryCreateLoginCircuitHandoff(
                externalTwoFactorCookie: extCookie,
                isFromAfar: true,
                trustedBrowserCookie: trustedCookie,
                canUseGoogleOnThisRequest: true);
            Assert.That(id, Is.Not.Null.And.Not.Empty);
            createdIds.Add(id!);
        }

        Assert.That(stateStore.LoginCircuitHandoffCount, Is.EqualTo(AdminGoogleAuthStateStore.MaxLoginCircuitHandoffs));
        Assert.That(stateStore.TryTakeLoginCircuitHandoff(createdIds[0], out _), Is.False, "Oldest entry must be evicted when cap is exceeded.");
        Assert.That(stateStore.TryTakeLoginCircuitHandoff(createdIds[29], out _), Is.False, "First 30 entries must be evicted under cap.");
        Assert.That(stateStore.TryTakeLoginCircuitHandoff(createdIds[30], out _), Is.True, "Entry right inside bounded window must remain.");
        Assert.That(stateStore.TryTakeLoginCircuitHandoff(createdIds[^1], out var newest), Is.True, "Newest entry must remain retrievable.");
        Assert.That(newest, Is.Not.Null);
    }

    /// <summary>
    /// L3: verifies HubRelay <c>/api/admin-auth/exchange</c> refusal codes <c>account-disabled</c> and
    /// <c>machine-owned</c> redirect cleanly to <c>/login</c> with distinct error codes and zero auth cookies.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task HubRelayExchangeRefusalsMapAccountDisabledAndMachineOwnedAsync()
    {
        await using var harness = await TestHarness.StartAsync(
            useDirectModelB: false,
            modeOverride: nameof(AdminGoogleSignInMode.HubRelay),
            configureDirectClientId: string.Empty,
            configureDirectClientSecret: string.Empty).ConfigureAwait(false);

        harness.MockUpstream.OverrideExchangeErrorCode = "account-disabled";
        var (disabledRes, disabledCookies) = await harness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false);
        Assert.That(disabledRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(disabledRes.Headers.Location?.ToString(), Does.Contain("/login?error=google-hub-account-disabled"));
        Assert.That(disabledCookies.Any(c => c.Name == AdminAuthenticationDefaults.CookieName), Is.False);

        harness.MockUpstream.OverrideExchangeErrorCode = "machine-owned";
        var (ownedRes, ownedCookies) = await harness.ExecuteFullGoogleFlowAsync(fromAfar: false).ConfigureAwait(false);
        Assert.That(ownedRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(ownedRes.Headers.Location?.ToString(), Does.Contain("/login?error=google-machine-owned"));
        Assert.That(ownedCookies.Any(c => c.Name == AdminAuthenticationDefaults.CookieName), Is.False);

        // Security review MEDIUM #2: flow=link refusal redirects to /account/security and audits PrincipalName="link".
        var linkUser = await harness.CreateUserAsync("linkaudit", AdminRoles.Administrator).ConfigureAwait(false);
        var stateStore = harness.Services.GetRequiredService<AdminGoogleAuthStateStore>();
        var (linkTx, linkCookie) = stateStore.CreateOAuthTransaction(
            AdminGoogleSignInMode.HubRelay,
            $"{harness.Client.BaseAddress!.ToString().TrimEnd('/')}{AdminAuthenticationDefaults.GoogleCallbackEndpointPath}",
            string.Empty,
            AdminGoogleFlowKind.Link,
            linkUser.Id);
        harness.MockUpstream.OverrideExchangeErrorCode = "account-disabled";
        using var linkReq = harness.CreateCallbackRequest(
            "link-code",
            linkTx.State,
            new CookieHeaderValue(AdminAuthenticationDefaults.OAuthStateCookieName, linkCookie, false, true, "/"),
            fromAfar: false);
        using var linkRes = await harness.Client.SendAsync(linkReq).ConfigureAwait(false);
        Assert.That(linkRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(linkRes.Headers.Location?.ToString(), Does.Contain("/account/security?error=google-hub-account-disabled"));
        var audits = await harness.ReadAuditAsync().ConfigureAwait(false);
        Assert.That(audits.Any(a => a.Operation == "admin_auth_google_failed" && a.PrincipalName == "link"), Is.True);
    }

    /// <summary>
    /// Verifies <see cref="AdminGoogleAuthStateStore.TryCreateLoginCircuitHandoff"/> rejects malformed, oversized,
    /// wrong-key, wrong-purpose, or bad-payload trusted-browser and pending-2FA cookies without allocating handoffs.
    /// </summary>
    [Test]
    public void LoginCircuitHandoffRejectsMalformedTrustedBrowserAndPendingCookies()
    {
        var dp = new EphemeralDataProtectionProvider();
        var otherDp = new EphemeralDataProtectionProvider();
        var stateStore = new AdminGoogleAuthStateStore(dp);
        var trustedBrowsers = new TrustedBrowserService(dp);
        var otherTrustedBrowsers = new TrustedBrowserService(otherDp);

        var wrongPurposeProtector = dp.CreateProtector("HNMO.AdminPanel.SomeOtherPurpose").ToTimeLimitedDataProtector();
        var trustedPurposeProtector = dp.CreateProtector(TrustedBrowserService.ProtectorPurpose).ToTimeLimitedDataProtector();

        var user = new AdminUser { Id = Guid.NewGuid(), LoginName = "trusted-admin", SecurityStamp = "stamp-1" };
        var validTrustedCookie = trustedBrowsers.Issue(user);
        var validExt2faCookie = stateStore.CreatePendingExternalTwoFactor(user.Id, ExternalLoginProviders.Google, "sub-valid", "servers");

        var invalidTrustedCookies = new[]
        {
            " ",
            "trust-garbage",
            "CfDJ8not-actually-data-protection",
            new string('A', TrustedBrowserService.MaxCookieValueLength + 1),
            otherTrustedBrowsers.Issue(user),
            wrongPurposeProtector.Protect($"{user.Id}|{user.SecurityStamp}", TimeSpan.FromMinutes(5)),
            trustedPurposeProtector.Protect("not-a-guid|stamp-1", TimeSpan.FromMinutes(5)),
            trustedPurposeProtector.Protect($"{Guid.Empty}|stamp-1", TimeSpan.FromMinutes(5)),
            trustedPurposeProtector.Protect($"{user.Id}|", TimeSpan.FromMinutes(5)),
            trustedPurposeProtector.Protect($"{user.Id}|   ", TimeSpan.FromMinutes(5)),
            trustedPurposeProtector.Protect($"{user.Id}|stamp|extra", TimeSpan.FromMinutes(5)),
            trustedPurposeProtector.Protect($"{user.Id}|{user.SecurityStamp}", TimeSpan.FromSeconds(-1)),
        };

        foreach (var badTrusted in invalidTrustedCookies)
        {
            Assert.That(
                stateStore.TryCreateLoginCircuitHandoff(
                    externalTwoFactorCookie: "ext-garbage",
                    isFromAfar: true,
                    trustedBrowserCookie: badTrusted,
                    canUseGoogleOnThisRequest: true),
                Is.Null,
                $"Malformed trusted/pending cookies must not allocate a handoff (len={badTrusted.Length}).");
        }

        Assert.That(stateStore.LoginCircuitHandoffCount, Is.EqualTo(0));

        // Valid trusted-browser cookie succeeds and strips any paired malformed pending-2FA cookie
        var trustedOnlyId = stateStore.TryCreateLoginCircuitHandoff(
            externalTwoFactorCookie: "ext-garbage",
            isFromAfar: true,
            trustedBrowserCookie: validTrustedCookie,
            canUseGoogleOnThisRequest: true);
        Assert.That(trustedOnlyId, Is.Not.Null.And.Not.Empty);
        Assert.That(stateStore.TryTakeLoginCircuitHandoff(trustedOnlyId, out var restoredTrusted), Is.True);
        Assert.That(restoredTrusted!.TrustedBrowserCookie, Is.EqualTo(validTrustedCookie));
        Assert.That(restoredTrusted.ExternalTwoFactorCookie, Is.Null);

        // Valid pending-2FA cookie succeeds and strips any paired malformed trusted-browser cookie
        var extOnlyId = stateStore.TryCreateLoginCircuitHandoff(
            externalTwoFactorCookie: validExt2faCookie,
            isFromAfar: false,
            trustedBrowserCookie: "trust-garbage",
            canUseGoogleOnThisRequest: false);
        Assert.That(extOnlyId, Is.Not.Null.And.Not.Empty);
        Assert.That(stateStore.TryTakeLoginCircuitHandoff(extOnlyId, out var restoredExt), Is.True);
        Assert.That(restoredExt!.ExternalTwoFactorCookie, Is.EqualTo(validExt2faCookie));
        Assert.That(restoredExt.TrustedBrowserCookie, Is.Null);
    }

    /// <summary>
    /// Verifies that local sign-in starts on non-canonical loopback hosts (<c>localhost</c>, <c>[::1]</c>) redirect to
    /// <c>http://127.0.0.1:&lt;port&gt;/auth/google/start</c> preserving the query string before creating any transaction or
    /// setting <c>hnmo_admin_oauth</c>, and that completing the callback on <c>127.0.0.1</c> succeeds; while <c>flow=link</c>
    /// stays on the current loopback host so the host-only session cookie remains valid.
    /// </summary>
    [Test]
    public async Task LoopbackLocalhostStartRedirectsToCanonical127001BeforeCookieAndCompletesCallbackAsync()
    {
        await using var harness = await TestHarness.StartAsync(useDirectModelB: true).ConfigureAwait(false);
        var user = await harness.CreateUserAsync("loopbackop", AdminRoles.Operator).ConfigureAwait(false);
        await harness.ExternalLogins.BindDirectAsync(user.Id, ExternalLoginProviders.Google, "sub-loopback", "loopback@example.com", user.Id).ConfigureAwait(false);
        harness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-loopback", "loopback@example.com", EmailVerified: true);

        var port = harness.Client.BaseAddress!.Port;
        var startPathWithQuery = $"{AdminAuthenticationDefaults.GoogleStartEndpointPath}?returnUrl=users";

        // 1) localhost -> 302 to 127.0.0.1 before creating tx or setting cookie
        string canonicalLocation;
        using (var localhostReq = new HttpRequestMessage(HttpMethod.Get, startPathWithQuery))
        {
            localhostReq.Headers.Host = $"localhost:{port}";
            using var localhostRes = await harness.Client.SendAsync(localhostReq).ConfigureAwait(false);
            Assert.That(localhostRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            canonicalLocation = localhostRes.Headers.Location?.ToString() ?? string.Empty;
            Assert.That(canonicalLocation, Is.EqualTo($"http://127.0.0.1:{port}{startPathWithQuery}"));
            Assert.That(harness.ExtractCookie(localhostRes, AdminAuthenticationDefaults.OAuthStateCookieName), Is.Null);
            Assert.That(harness.MockUpstream.StartCallCount, Is.EqualTo(0));
        }

        // 2) [::1] -> 302 to 127.0.0.1 before creating tx or setting cookie
        using (var ipv6Req = new HttpRequestMessage(HttpMethod.Get, startPathWithQuery))
        {
            ipv6Req.Headers.Host = $"[::1]:{port}";
            using var ipv6Res = await harness.Client.SendAsync(ipv6Req).ConfigureAwait(false);
            Assert.That(ipv6Res.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That(ipv6Res.Headers.Location?.ToString(), Is.EqualTo($"http://127.0.0.1:{port}{startPathWithQuery}"));
            Assert.That(harness.ExtractCookie(ipv6Res, AdminAuthenticationDefaults.OAuthStateCookieName), Is.Null);
        }

        // 3) Follow canonical redirect on 127.0.0.1 and complete callback on 127.0.0.1
        using var canonicalStartRes = await harness.Client.GetAsync(canonicalLocation).ConfigureAwait(false);
        Assert.That(canonicalStartRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        var oauthCookie = harness.ExtractCookie(canonicalStartRes, AdminAuthenticationDefaults.OAuthStateCookieName);
        Assert.That(oauthCookie, Is.Not.Null);
        var authorizeUri = canonicalStartRes.Headers.Location!;
        var query = TestHarness.ParseQueryString(authorizeUri.Query);
        Assert.That(query["redirect_uri"], Is.EqualTo($"http://127.0.0.1:{port}{AdminAuthenticationDefaults.GoogleCallbackEndpointPath}"));
        harness.MockUpstream.SetLastDirectNonce(query["nonce"]);
        harness.MockUpstream.SetLastCallbackUrl(query["redirect_uri"]);

        using var callbackReq = harness.CreateCallbackRequest(harness.MockUpstream.IssueRelayCode(query["state"]), query["state"], oauthCookie, fromAfar: false);
        using var callbackRes = await harness.Client.SendAsync(callbackReq).ConfigureAwait(false);
        Assert.That(callbackRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(callbackRes.Headers.Location?.ToString(), Is.EqualTo("/users"));
        Assert.That(harness.ExtractCookie(callbackRes, AdminAuthenticationDefaults.CookieName), Is.Not.Null);

        // 4) flow=link on localhost stays on localhost so the host-only auth cookie is preserved (fails 403 unauthenticated rather than bouncing to 127.0.0.1)
        using (var linkReq = new HttpRequestMessage(HttpMethod.Get, $"{AdminAuthenticationDefaults.GoogleStartEndpointPath}?flow=link&challenge=dummy"))
        {
            linkReq.Headers.Host = $"localhost:{port}";
            using var linkRes = await harness.Client.SendAsync(linkReq).ConfigureAwait(false);
            Assert.That(linkRes.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));
        }
    }

    /// <summary>
    /// Verifies that user-facing callback refusals (missing cookie, corrupt cookie, expired transaction, replayed state,
    /// loopback origin mismatch, and missing code) redirect to <c>/login?error=&lt;code&gt;</c> and log the reason code
    /// without logging secrets.
    /// </summary>
    [Test]
    public async Task CallbackRefusalsRedirectWithReasonCodesAndLogWithoutSecretsAsync()
    {
        await using var harness = await TestHarness.StartAsync(useDirectModelB: true).ConfigureAwait(false);
        var user = await harness.CreateUserAsync("refusalop", AdminRoles.Operator).ConfigureAwait(false);
        await harness.ExternalLogins.BindDirectAsync(user.Id, ExternalLoginProviders.Google, "sub-refuse", "refuse@example.com", user.Id).ConfigureAwait(false);
        harness.MockUpstream.NextIdentity = new MockGoogleIdentity("sub-refuse", "refuse@example.com", EmailVerified: true);
        var port = harness.Client.BaseAddress!.Port;

        // 1) Missing cookie on localhost callback (simulates browser switching from 127.0.0.1 to localhost)
        var start1 = await harness.StartGoogleAuthAsync(fromAfar: false).ConfigureAwait(false);
        using (var switchHostNoCookie = harness.CreateCallbackRequest("secret-code-1", start1.State, oauthCookie: null, fromAfar: false))
        {
            switchHostNoCookie.Headers.Host = $"localhost:{port}";
            using var res = await harness.Client.SendAsync(switchHostNoCookie).ConfigureAwait(false);
            AssertRedirectError(res, "google-cookie-missing");
            Assert.That(harness.Logs.Any(l => l.Contains("cookie_missing", StringComparison.Ordinal)), Is.True);
        }

        // 2) Corrupt / unprotectable non-empty cookie
        var corruptCookie = new CookieHeaderValue(AdminAuthenticationDefaults.OAuthStateCookieName, "corrupt-cookie-secret-val", Secure: false, HttpOnly: true, Path: "/");
        using (var corruptReq = harness.CreateCallbackRequest("secret-code-2", "some-state-val", corruptCookie, fromAfar: false))
        using (var res = await harness.Client.SendAsync(corruptReq).ConfigureAwait(false))
        {
            AssertRedirectError(res, "google-session-expired");
            Assert.That(harness.Logs.Any(l => l.Contains("cookie_unprotect_failed", StringComparison.Ordinal)), Is.True);
        }

        // 3) Expired (>5m) server transaction
        var startExpired = await harness.StartGoogleAuthAsync(fromAfar: false).ConfigureAwait(false);
        var stateStore = harness.Services.GetRequiredService<AdminGoogleAuthStateStore>();
        var txField = typeof(AdminGoogleAuthStateStore).GetField("_transactions", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var txDict = (System.Collections.Concurrent.ConcurrentDictionary<string, AdminGoogleAuthStateStore.OAuthTransaction>)txField.GetValue(stateStore)!;
        txDict[startExpired.State] = txDict[startExpired.State] with { ExpiresAtUtc = DateTimeOffset.UtcNow.AddMinutes(-6) };
        using (var expiredReq = harness.CreateCallbackRequest(startExpired.RelayCode, startExpired.State, startExpired.OAuthCookie, fromAfar: false))
        using (var res = await harness.Client.SendAsync(expiredReq).ConfigureAwait(false))
        {
            AssertRedirectError(res, "google-session-expired");
            Assert.That(harness.Logs.Any(l => l.Contains("tx_expired", StringComparison.Ordinal)), Is.True);
        }

        // 4) Replayed state after a successful sign-in
        var startReplay = await harness.StartGoogleAuthAsync(fromAfar: false).ConfigureAwait(false);
        using (var okReq = harness.CreateCallbackRequest(startReplay.RelayCode, startReplay.State, startReplay.OAuthCookie, fromAfar: false))
        using (var okRes = await harness.Client.SendAsync(okReq).ConfigureAwait(false))
        {
            Assert.That(okRes.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
            Assert.That(harness.ExtractCookie(okRes, AdminAuthenticationDefaults.CookieName), Is.Not.Null);
        }

        using (var replayReq = harness.CreateCallbackRequest(startReplay.RelayCode, startReplay.State, startReplay.OAuthCookie, fromAfar: false))
        using (var res = await harness.Client.SendAsync(replayReq).ConfigureAwait(false))
        {
            AssertRedirectError(res, "google-session-expired");
            Assert.That(harness.Logs.Any(l => l.Contains("tx_missing_or_replayed", StringComparison.Ordinal)), Is.True);
        }

        // 5) Loopback origin mismatch (valid cookie sent to localhost instead of 127.0.0.1)
        var startMismatch = await harness.StartGoogleAuthAsync(fromAfar: false).ConfigureAwait(false);
        using (var mismatchReq = harness.CreateCallbackRequest(startMismatch.RelayCode, startMismatch.State, startMismatch.OAuthCookie, fromAfar: false))
        {
            mismatchReq.Headers.Host = $"localhost:{port}";
            using var res = await harness.Client.SendAsync(mismatchReq).ConfigureAwait(false);
            AssertRedirectError(res, "google-origin-mismatch");
            Assert.That(harness.Logs.Any(l => l.Contains("callback_origin_mismatch", StringComparison.Ordinal)), Is.True);
        }

        // 6) Missing authorization code
        var startNoCode = await harness.StartGoogleAuthAsync(fromAfar: false).ConfigureAwait(false);
        using (var noCodeReq = new HttpRequestMessage(HttpMethod.Get, $"{AdminAuthenticationDefaults.GoogleCallbackEndpointPath}?state={Uri.EscapeDataString(startNoCode.State)}"))
        {
            noCodeReq.Headers.TryAddWithoutValidation("Cookie", $"{startNoCode.OAuthCookie.Name}={startNoCode.OAuthCookie.Value}");
            using var res = await harness.Client.SendAsync(noCodeReq).ConfigureAwait(false);
            AssertRedirectError(res, "google-missing-code");
            Assert.That(harness.Logs.Any(l => l.Contains("google-missing-code", StringComparison.Ordinal)), Is.True);
        }

        Assert.That(harness.AuthLogs, Is.Not.Empty);
        var combinedAuthLogs = string.Join('\n', harness.AuthLogs);
        Assert.That(combinedAuthLogs, Does.Not.Contain("secret-code-1"));
        Assert.That(combinedAuthLogs, Does.Not.Contain("secret-code-2"));
        Assert.That(combinedAuthLogs, Does.Not.Contain("corrupt-cookie-secret-val"));
        Assert.That(combinedAuthLogs, Does.Not.Contain("some-state-val"));
        Assert.That(combinedAuthLogs, Does.Not.Contain(start1.State));
    }

    private static void AssertRedirectError(HttpResponseMessage response, string expectedErrorCode)
    {
        Assert.That(response.StatusCode, Is.EqualTo(HttpStatusCode.Redirect));
        Assert.That(response.Headers.Location?.ToString(), Does.Contain($"/login?error={expectedErrorCode}"));
    }

    private static bool IsExternalRbacTableOp(MigrationOperation op)
    {
        string? table = op switch
        {
            CreateTableOperation ct => ct.Name,
            CreateIndexOperation ci => ci.Table,
            AddForeignKeyOperation fk => fk.Table,
            _ => null,
        };
        return table is "Role" or "RoleGrant" or "UserRole" or "KeyRole";
    }

    private sealed class OfflineAdminPanelContext : AdminPanelContext
    {
        protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
        {
            optionsBuilder.UseNpgsql("Host=127.0.0.1;Port=55432;Database=offline;Username=offline;Password=offline");
        }
    }

    private sealed record MockGoogleIdentity(string Subject, string Email, bool EmailVerified);

    private sealed record StartedOAuth(string State, CookieHeaderValue OAuthCookie, string RelayCode);

    private sealed record CookieHeaderValue(string Name, string Value, bool Secure, bool HttpOnly, string? Path);

    private sealed class TestHarness : IAsyncDisposable
    {
        private readonly string _previousDirectory;
        private readonly bool _prevEmbedded;
        private readonly bool _prevTestTools;
        private readonly bool _prevGrafana;
        private readonly DirectoryInfo _tempDir;
        private readonly WebApplication _app;
        private readonly CapturingLoggerProvider _logs;

        private TestHarness(
            WebApplication app,
            HttpClient client,
            InMemoryAdminUserRepository users,
            InMemoryAdminUserExternalLoginRepository externalLogins,
            InMemoryAdminAuditRepository audits,
            MockUpstreamHandler mockUpstream,
            CapturingLoggerProvider logs,
            DirectoryInfo tempDir,
            string previousDirectory,
            bool prevEmbedded,
            bool prevTestTools,
            bool prevGrafana)
        {
            this._app = app;
            this.Client = client;
            this.Users = users;
            this.ExternalLogins = externalLogins;
            this.Audits = audits;
            this.MockUpstream = mockUpstream;
            this._logs = logs;
            this._tempDir = tempDir;
            this._previousDirectory = previousDirectory;
            this._prevEmbedded = prevEmbedded;
            this._prevTestTools = prevTestTools;
            this._prevGrafana = prevGrafana;
        }

        public HttpClient Client { get; }

        public InMemoryAdminUserRepository Users { get; }

        public InMemoryAdminUserExternalLoginRepository ExternalLogins { get; }

        public InMemoryAdminAuditRepository Audits { get; }

        public MockUpstreamHandler MockUpstream { get; }

        public IReadOnlyList<string> Logs => this._logs.Entries.Select(e => e.Message).ToArray();

        public IReadOnlyList<string> AuthLogs => this._logs.Entries
            .Where(e => string.Equals(e.Category, typeof(AdminGoogleAuthService).FullName, StringComparison.Ordinal))
            .Select(e => e.Message)
            .ToArray();

        public string TempDirectoryPath => this._tempDir.FullName;

        public IServiceProvider Services => this._app.Services;

        public static async Task<TestHarness> StartAsync(
            bool useDirectModelB,
            string? configureDirectClientId = "admin-google-client-id.apps.googleusercontent.com",
            string? configureDirectClientSecret = "admin-google-client-secret",
            string? websiteGoogleClientId = null,
            string? modeOverride = null,
            bool allowTestOverrides = true,
            IReadOnlyDictionary<string, string?>? extraConfig = null)
        {
            var previousDirectory = Directory.GetCurrentDirectory();
            var prevEmbedded = AdminPanelEnvironment.IsHostingEmbedded;
            var prevTestTools = AdminPanelEnvironment.AreTestToolsAvailable;
            var prevGrafana = AdminPanelEnvironment.IsGrafanaAvailable;
            var tempDir = Directory.CreateTempSubdirectory("hnmo-google-auth-");
            Directory.CreateDirectory(Path.Combine(tempDir.FullName, "logs"));
            Directory.CreateDirectory(Path.Combine(tempDir.FullName, "save"));
            await File.WriteAllTextAsync(Path.Combine(tempDir.FullName, "appsettings.json"), "{}").ConfigureAwait(false);
            Directory.SetCurrentDirectory(tempDir.FullName);

            Environment.SetEnvironmentVariable(DeveloperHubAddress.EnvironmentVariableName, HubBaseUrl);
            Environment.SetEnvironmentVariable(
                HostSettingsStore.EnvironmentVariableName,
                Path.Combine(tempDir.FullName, "save", HostSettingsStore.FileName));

            var users = new InMemoryAdminUserRepository();
            var externalLogins = new InMemoryAdminUserExternalLoginRepository(users);
            var audits = new InMemoryAdminAuditRepository();
            var persistence = new InMemoryPersistenceContextProvider();
            GameConfiguration gameConfig;
            using (var setup = persistence.CreateNewContext())
            {
                gameConfig = setup.CreateNew<GameConfiguration>();
                if (!string.IsNullOrEmpty(websiteGoogleClientId))
                {
                    var websitePlugin = setup.CreateNew<PlugInConfiguration>();
                    websitePlugin.TypeId = typeof(WebsitePlugIn).GUID;
                    websitePlugin.IsActive = true;
                    websitePlugin.CustomConfiguration = JsonSerializer.Serialize(new WebsiteConfiguration { GoogleClientId = websiteGoogleClientId });
                    gameConfig.PlugInConfigurations.Add(websitePlugin);
                }

                await setup.SaveChangesAsync().ConfigureAwait(false);
            }

            var configSource = new Mock<IDataSource<GameConfiguration>>();
            configSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfig);
            configSource.Setup(s => s.GetContextAsync(It.IsAny<CancellationToken>())).ReturnsAsync(() => persistence.CreateNewContext());
            var serverProvider = new Mock<IServerProvider>();
            serverProvider.SetupGet(s => s.Servers).Returns([]);

            var mockUpstream = new MockUpstreamHandler(
                HubBaseUrl,
                configureDirectClientId ?? string.Empty);

            var builder = WebApplication.CreateBuilder(new WebApplicationOptions
            {
                ApplicationName = typeof(WebApplicationExtensions).Assembly.GetName().Name,
                ContentRootPath = tempDir.FullName,
                EnvironmentName = Environments.Production,
            });
            var capturedLogs = new CapturingLoggerProvider();
            builder.Logging.ClearProviders();
            builder.Logging.AddProvider(capturedLogs);
            builder.WebHost.UseUrls("http://127.0.0.1:0");

            var effectiveModeValue = modeOverride ?? (useDirectModelB ? nameof(AdminGoogleSignInMode.Direct) : nameof(AdminGoogleSignInMode.Disabled));

            var configValues = new Dictionary<string, string?>
            {
                ["AdminPanel:Auth:DataProtectionKeyPath"] = Path.Combine(tempDir.FullName, "dp-keys"),
                ["AdminPanel:Auth:Google:AllowedPublicOrigin"] = PublicOrigin,
                ["AdminPanel:Auth:Google:DirectAuthorizeEndpoint"] = $"{HubBaseUrl}/o/oauth2/v2/auth",
                ["AdminPanel:Auth:Google:DirectTokenEndpoint"] = $"{HubBaseUrl}/oauth2/token",
                ["AdminPanel:Auth:Google:DirectJwksEndpoint"] = $"{HubBaseUrl}/oauth2/v3/certs",
                ["AdminPanel:RateLimits:AuthPermitsPerWindow"] = "100",
            };
            if (!string.IsNullOrEmpty(effectiveModeValue))
            {
                configValues["AdminPanel:Auth:Google:Mode"] = effectiveModeValue;
            }
            if (!string.IsNullOrEmpty(configureDirectClientId))
            {
                configValues["AdminPanel:Auth:Google:ClientId"] = configureDirectClientId;
            }

            if (!string.IsNullOrEmpty(configureDirectClientSecret))
            {
                configValues["AdminPanel:Auth:Google:ClientSecret"] = configureDirectClientSecret;
            }

            if (extraConfig is not null)
            {
                foreach (var kv in extraConfig)
                {
                    configValues[kv.Key] = kv.Value;
                }
            }

            builder.Configuration.AddInMemoryCollection(configValues);
            builder.Services.AddSingleton<IAdminUserRepository>(users);
            builder.Services.AddSingleton<IAdminUserExternalLoginRepository>(externalLogins);
            builder.Services.AddSingleton<IApiKeyRepository>(new InMemoryApiKeyRepository());
            builder.Services.AddSingleton<IAdminAuditRepository>(audits);
            builder.Services.AddSingleton<IList<IManageableServer>>(new List<IManageableServer>());
            builder.Services.AddSingleton<IConfigurationChangePublisher>(IConfigurationChangePublisher.None);
            builder.Services.AddSingleton<IPersistenceContextProvider>(persistence);
            builder.Services.AddSingleton(serverProvider.Object);
            builder.Services.AddSingleton(new PlugInManager([], NullLoggerFactory.Instance, null, null));

            builder.AddAdminPanel();
            builder.Services.PostConfigure<AdminPanelAuthOptions>(o =>
            {
                o.Google.AllowTestOverrides = allowTestOverrides;
                if (allowTestOverrides)
                {
                    o.Google.VerifyHostLinkWithTestKey = static (payload, sig, kid, machine, legacyMachine, folder, nowUtc, keyPem)
                        => HostLinkVerifier.VerifyWithTestKey(payload, sig, kid, machine, legacyMachine, folder, nowUtc, overridePublicKeyPem: keyPem);
                    o.Google.SaveHostLinkWithTestKey = SaveHostLinkWithTestKey;
                }
            });
            builder.Services.AddSingleton<IPersistenceContextProvider>(persistence);
            builder.Services.AddSingleton(configSource.Object);
            builder.Services.AddHttpClient(AdminGoogleAuthService.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => mockUpstream);

            var app = builder.Build();
            app.ConfigureAdminPanel();
            await app.StartAsync().ConfigureAwait(false);

            var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false, UseCookies = false })
            {
                BaseAddress = new Uri(app.Urls.Single()),
            };

            return new TestHarness(
                app,
                client,
                users,
                externalLogins,
                audits,
                mockUpstream,
                capturedLogs,
                tempDir,
                previousDirectory,
                prevEmbedded,
                prevTestTools,
                prevGrafana);
        }

        public static HostHubLinkStatus IsHostLinkedWithTestKey(byte[] overridePublicKeyPem)
        {
            var state = DeveloperHub.ReadState();
            return HostAccountLinkStore.EvaluateOfflineStatusWithTestKey(
                state.HostAccountLink,
                state.HostAccountLinkMinRevision,
                state.HostAccountLinkClockHighWaterUtc,
                DeveloperHub.MachineId,
                DeveloperHub.LegacyMachineId,
                DeveloperHub.FolderCode,
                DateTimeOffset.UtcNow,
                overridePublicKeyPem);
        }

        private static HostLinkValidationResult SaveHostLinkWithTestKey(AdminGoogleAuthStateStore.PendingHostLinkReceipt receipt)
        {
            var now = DateTimeOffset.UtcNow;
            if (!string.IsNullOrWhiteSpace(DeveloperHub.StateFile) || string.IsNullOrWhiteSpace(receipt.TargetStateFilePath))
            {
                var validationResult = new HostLinkValidationResult(HostLinkValidationStatus.Missing, "Not evaluated");
                DeveloperHub.ChangeState(state =>
                {
                    var minRev = Math.Max(state.HostAccountLinkMinRevision, state.HostAccountLink?.Revision ?? 0);
                    var highWater = state.HostAccountLink?.ClockHighWaterUtc is { } linkClock
                        && (state.HostAccountLinkClockHighWaterUtc is null || linkClock > state.HostAccountLinkClockHighWaterUtc)
                        ? linkClock
                        : state.HostAccountLinkClockHighWaterUtc;

                    validationResult = HostAccountLinkStore.TryCreateLinkStateWithTestKey(
                        receipt.PayloadBase64,
                        receipt.SignatureBase64,
                        receipt.KeyId,
                        receipt.MachineId,
                        receipt.LegacyMachineId,
                        receipt.FolderCode,
                        now,
                        minRev,
                        highWater,
                        receipt.OverridePublicKeyPem,
                        out var nextLink,
                        out var nextMinRevision,
                        out var nextClockHighWaterUtc);

                    if (!validationResult.IsValid || nextLink is null)
                    {
                        return;
                    }

                    state.HostAccountLink = nextLink;
                    if (!string.IsNullOrWhiteSpace(receipt.AccountToken))
                    {
                        state.HostAccountToken = receipt.AccountToken.Trim();
                    }

                    state.HostAccountLinkMinRevision = nextMinRevision;
                    state.HostAccountLinkClockHighWaterUtc = nextClockHighWaterUtc;
                });

                return validationResult;
            }

            HostAccountLinkStore.TrySaveVerifiedLinkWithTestKey(
                receipt.TargetStateFilePath!,
                receipt.PayloadBase64,
                receipt.SignatureBase64,
                receipt.KeyId,
                receipt.AccountToken,
                receipt.MachineId,
                receipt.LegacyMachineId,
                receipt.FolderCode,
                now,
                receipt.OverridePublicKeyPem,
                out var fileResult);
            return fileResult;
        }

        public async ValueTask DisposeAsync()
        {
            this.Client.Dispose();
            await this._app.DisposeAsync().ConfigureAwait(false);
            Directory.SetCurrentDirectory(this._previousDirectory);
            AdminPanelEnvironment.IsHostingEmbedded = this._prevEmbedded;
            AdminPanelEnvironment.AreTestToolsAvailable = this._prevTestTools;
            AdminPanelEnvironment.IsGrafanaAvailable = this._prevGrafana;
            if (this._tempDir.Exists)
            {
                this._tempDir.Delete(recursive: true);
            }
        }

        public async Task<AdminUser> CreateUserAsync(string loginName, string roles, string? memoEmail = null)
        {
            using var scope = this.Services.CreateScope();
            var userManager = scope.ServiceProvider.GetRequiredService<UserManager<AdminUser>>();
            var user = new AdminUser
            {
                LoginName = loginName,
                Roles = roles,
                Email = memoEmail,
            };
            var result = await userManager.CreateAsync(user, TestPassword).ConfigureAwait(false);
            Assert.That(result.Succeeded, Is.True, string.Join(' ', result.Errors.Select(e => e.Description)));
            return user;
        }

        public async Task<(AdminUser User, string Key)> CreateUserWithAuthenticatorAsync(string loginName, string roles)
        {
            var user = await this.CreateUserAsync(loginName, roles).ConfigureAwait(false);
            using var scope = this.Services.CreateScope();
            var setupService = scope.ServiceProvider.GetRequiredService<AuthenticatorSetupService>();
            var setup = await setupService.BeginSetupAsync(user).ConfigureAwait(false);
            var key = setup.SharedKey.Replace(" ", string.Empty);
            var codes = await setupService.ConfirmSetupAsync(user, TestTotpGenerator.Generate(key)).ConfigureAwait(false);
            Assert.That(codes, Is.Not.Null);
            return (user, key);
        }

        public AdminUserManagementService CreateUserManagementService(Guid actingUserId)
        {
            var availability = new AdminUserAvailabilityService(this.Users, this.Services.GetRequiredService<BootstrapAdminUserProvider>());
            var httpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, actingUserId.ToString())], CookieAuthenticationDefaults.AuthenticationScheme)),
            };
            return new AdminUserManagementService(
                this.Services.CreateScope().ServiceProvider.GetRequiredService<UserManager<AdminUser>>(),
                this.Users,
                this.Services.CreateScope().ServiceProvider.GetRequiredService<AuthenticatorSetupService>(),
                availability,
                Mock.Of<IModalService>(),
                Mock.Of<IToastService>(),
                this.Services.GetRequiredService<AdminPanelSetupMode>(),
                new HttpContextAccessor { HttpContext = httpContext },
                this.ExternalLogins,
                this.Audits);
        }

        public async Task<IReadOnlyList<AdminAuditEntry>> ReadAuditAsync()
        {
            var (items, _) = await this.Audits.ReadAsync(0, 100).ConfigureAwait(false);
            return items;
        }

        public async Task<StartedOAuth> StartGoogleAuthAsync(bool fromAfar, string? returnUrl = null, string realmPathSuffix = "")
        {
            var path = AdminAuthenticationDefaults.GoogleStartEndpointPath;
            if (!string.IsNullOrEmpty(returnUrl))
            {
                path += $"?returnUrl={Uri.EscapeDataString(returnUrl)}";
            }

            using var req = new HttpRequestMessage(HttpMethod.Get, path);
            if (fromAfar)
            {
                req.Headers.Host = "play.example.test";
                req.Headers.TryAddWithoutValidation(WebsitePrefixMiddleware.HeaderName, AdminPath + realmPathSuffix);
                req.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.55");
                req.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
            }

            using var res = await this.Client.SendAsync(req).ConfigureAwait(false);
            Assert.That(res.StatusCode, Is.EqualTo(HttpStatusCode.Redirect), await res.Content.ReadAsStringAsync().ConfigureAwait(false));
            var oauthCookie = this.ExtractCookie(res, AdminAuthenticationDefaults.OAuthStateCookieName);
            Assert.That(oauthCookie, Is.Not.Null);

            var redirectLocation = res.Headers.Location!.ToString();
            var queryParams = ParseQuery(new Uri(redirectLocation).Query);
            var state = queryParams["state"];
            if (queryParams.TryGetValue("nonce", out var directNonce))
            {
                this.MockUpstream.SetLastDirectNonce(directNonce);
            }

            if (queryParams.TryGetValue("redirect_uri", out var directRedirect))
            {
                this.MockUpstream.SetLastCallbackUrl(directRedirect);
            }

            var relayCode = this.MockUpstream.IssueRelayCode(state);
            return new StartedOAuth(state, oauthCookie!, relayCode);
        }

        public async Task<(HttpResponseMessage Response, IReadOnlyList<CookieHeaderValue> Cookies)> ExecuteFullGoogleFlowAsync(
            bool fromAfar,
            string? returnUrl = null,
            CookieHeaderValue? extraCookie = null)
        {
            var started = await this.StartGoogleAuthAsync(fromAfar, returnUrl).ConfigureAwait(false);
            using var callbackReq = this.CreateCallbackRequest(started.RelayCode, started.State, started.OAuthCookie, fromAfar, extraCookie);
            var callbackRes = await this.Client.SendAsync(callbackReq).ConfigureAwait(false);
            var cookies = ExtractAllCookies(callbackRes);
            return (callbackRes, cookies);
        }

        public HttpRequestMessage CreateCallbackRequest(
            string code,
            string state,
            CookieHeaderValue? oauthCookie,
            bool fromAfar,
            CookieHeaderValue? extraCookie = null,
            string realmPathSuffix = "")
        {
            var path = $"{AdminAuthenticationDefaults.GoogleCallbackEndpointPath}?code={Uri.EscapeDataString(code)}&state={Uri.EscapeDataString(state)}";
            var req = new HttpRequestMessage(HttpMethod.Get, path);
            if (fromAfar)
            {
                req.Headers.Host = "play.example.test";
                req.Headers.TryAddWithoutValidation(WebsitePrefixMiddleware.HeaderName, AdminPath + realmPathSuffix);
                req.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.55");
                req.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
            }

            var cookieParts = new List<string>();
            if (oauthCookie is not null)
            {
                cookieParts.Add($"{oauthCookie.Name}={oauthCookie.Value}");
            }

            if (extraCookie is not null)
            {
                cookieParts.Add($"{extraCookie.Name}={extraCookie.Value}");
            }

            if (cookieParts.Count > 0)
            {
                req.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", cookieParts));
            }

            return req;
        }

        public HttpRequestMessage CreateForwardedJsonPost(string path, object payload)
        {
            var req = new HttpRequestMessage(HttpMethod.Post, path)
            {
                Content = JsonContent.Create(payload),
            };
            req.Headers.Host = "play.example.test";
            req.Headers.TryAddWithoutValidation(WebsitePrefixMiddleware.HeaderName, AdminPath);
            req.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.55");
            req.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
            return req;
        }

        public HttpRequestMessage CreateForwardedGet(string path, CookieHeaderValue cookie)
        {
            var req = new HttpRequestMessage(HttpMethod.Get, path);
            req.Headers.Host = "play.example.test";
            req.Headers.TryAddWithoutValidation(WebsitePrefixMiddleware.HeaderName, AdminPath);
            req.Headers.TryAddWithoutValidation("X-Forwarded-For", "203.0.113.55");
            req.Headers.TryAddWithoutValidation("X-Forwarded-Proto", "https");
            req.Headers.TryAddWithoutValidation("Cookie", $"{cookie.Name}={cookie.Value}");
            return req;
        }

        public CookieHeaderValue? ExtractCookie(HttpResponseMessage response, string cookieName)
            => ExtractAllCookies(response).FirstOrDefault(c => string.Equals(c.Name, cookieName, StringComparison.Ordinal));

        private static IReadOnlyList<CookieHeaderValue> ExtractAllCookies(HttpResponseMessage response)
        {
            if (!response.Headers.TryGetValues("Set-Cookie", out var values))
            {
                return [];
            }

            var list = new List<CookieHeaderValue>();
            foreach (var raw in values)
            {
                var segments = raw.Split(';', StringSplitOptions.TrimEntries);
                var eq = segments[0].IndexOf('=');
                if (eq <= 0)
                {
                    continue;
                }

                var name = segments[0][..eq];
                var val = segments[0][(eq + 1)..];
                if (string.IsNullOrEmpty(val))
                {
                    continue;
                }

                var secure = segments.Any(s => string.Equals(s, "secure", StringComparison.OrdinalIgnoreCase));
                var httpOnly = segments.Any(s => string.Equals(s, "httponly", StringComparison.OrdinalIgnoreCase));
                var pathSeg = segments.FirstOrDefault(s => s.StartsWith("path=", StringComparison.OrdinalIgnoreCase));
                var path = pathSeg is null ? null : pathSeg[5..];
                list.Add(new CookieHeaderValue(name, val, secure, httpOnly, path));
            }

            return list;
        }

        public static Dictionary<string, string> ParseQueryString(string query) => ParseQuery(query);

        private static Dictionary<string, string> ParseQuery(string query)
        {
            var result = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var part in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = part.IndexOf('=');
                if (eq > 0)
                {
                    result[Uri.UnescapeDataString(part[..eq])] = Uri.UnescapeDataString(part[(eq + 1)..]);
                }
            }

            return result;
        }
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public System.Collections.Concurrent.ConcurrentQueue<(string Category, string Message)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, this.Entries);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(string categoryName, System.Collections.Concurrent.ConcurrentQueue<(string Category, string Message)> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state)
                where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
                => entries.Enqueue((categoryName, formatter(state, exception)));
        }
    }

    private sealed class MockUpstreamHandler : HttpMessageHandler
    {
        private readonly string _hubBaseUrl;
        private readonly string _directClientId;
        private readonly RSA _rsa;
        private readonly string _rsaKid = "test-google-kid-1";
        private readonly AsymmetricCipherKeyPair _adminAuthKey;
        private readonly string _adminAuthPem;
        private readonly string _adminAuthKeyId;
        private readonly AsymmetricCipherKeyPair _hostLinkKey;
        private readonly string _hostLinkPem;
        private readonly string _hostLinkKeyId;

        public MockUpstreamHandler(string hubBaseUrl, string directClientId)
        {
            this._hubBaseUrl = hubBaseUrl;
            this._directClientId = directClientId;
            this._rsa = RSA.Create(2048);
            this._adminAuthKey = GenerateEd25519KeyPair();
            this._adminAuthPem = ExportPublicKeyPem(this._adminAuthKey.Public);
            this._adminAuthKeyId = HNMO.Security.Core.Ed25519Verifier.ComputeKeyId(Encoding.UTF8.GetBytes(this._adminAuthPem))!;
            this._hostLinkKey = GenerateEd25519KeyPair();
            this._hostLinkPem = ExportPublicKeyPem(this._hostLinkKey.Public);
            this._hostLinkKeyId = HNMO.Security.Core.Ed25519Verifier.ComputeKeyId(Encoding.UTF8.GetBytes(this._hostLinkPem))!;
        }

        public MockGoogleIdentity NextIdentity { get; set; } = new("sub-default", "default@example.com", EmailVerified: true);

        public int StartCallCount { get; private set; }

        public int RelayStartCallCount { get; private set; }

        public int RelayExchangeCallCount { get; private set; }

        public string? LastCallbackUrl { get; private set; }

        public bool SimulateOutage { get; set; }

        public bool CorruptPkceCheck { get; set; }

        public string? OverrideExchangeErrorCode { get; set; }

        public string? OverrideNonce { get; set; }

        public string? FixedJti { get; set; }

        public string? OverrideAudience { get; set; }

        public string? OverrideIssuer { get; set; }

        public string? OverrideRelayStartUrl { get; set; }

        public string? OverrideRelayAssertionPurpose { get; set; }

        public string? OverrideAdminKeyEndpointPurpose { get; set; }

        public string? OverrideHostLinkKeyEndpointPurpose { get; set; }

        public bool SignHostLinkWithAdminKey { get; set; }

        /// <summary>The server's own sign-in in the answer; null as from a hub that doesn't send one yet.</summary>
        public string? AccountToken { get; set; } = "hub_acc_token_01";

        public bool CollideHubKeys { get; set; }

        public int ExpiredSeconds { get; set; }

        public bool TamperJwtSignature { get; set; }

        public bool UseUnsignedAlgNoneJwt { get; set; }

        public bool UseRawAdminAuthSignature { get; set; }

        public bool EmitLiveNonceAsHash { get; set; }

        public string? OverrideRelayNonce { get; set; }

        public string? OverrideRelayNonceHash { get; set; }

        public byte[] HostLinkPublicKeyBytes => Encoding.UTF8.GetBytes(this._hostLinkPem);

        public void SetLastCallbackUrl(string url) => this.LastCallbackUrl = url;

        public string IssueRelayCode(string state)
        {
            _ = state;
            return "code-" + Guid.NewGuid().ToString("N");
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (this.SimulateOutage)
            {
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }

            var path = request.RequestUri?.AbsolutePath ?? string.Empty;

            if (path == "/api/admin-auth/public-key")
            {
                return JsonResponse(new
                {
                    publicPem = this._adminAuthPem,
                    keyId = this._adminAuthKeyId,
                    purpose = this.OverrideAdminKeyEndpointPurpose ?? "admin",
                    algorithm = "Ed25519",
                });
            }

            if (path == "/api/hub-link/key")
            {
                var useAdminKey = this.CollideHubKeys;
                return JsonResponse(new
                {
                    publicPem = useAdminKey ? this._adminAuthPem : this._hostLinkPem,
                    keyId = useAdminKey ? this._adminAuthKeyId : this._hostLinkKeyId,
                    purpose = this.OverrideHostLinkKeyEndpointPurpose ?? "hnmo-host-link",
                    algorithm = "Ed25519",
                });
            }

            if (path == "/api/admin-auth/start")
            {
                this.StartCallCount++;
                this.RelayStartCallCount++;
                var body = await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                using var doc = JsonDocument.Parse(body);
                var root = doc.RootElement;
                this._lastRelayState = root.TryGetProperty("state", out var st) ? st.GetString() : string.Empty;
                this._lastRelayNonceHash = root.TryGetProperty("nonceHash", out var nh) ? nh.GetString() : string.Empty;
                this._lastRelayCallback = root.TryGetProperty("callbackUrl", out var cb) ? cb.GetString() : string.Empty;
                this._lastRelayMachine = root.TryGetProperty("machine", out var mc) ? mc.GetString() : string.Empty;
                this._lastRelayLegacyMachine = root.TryGetProperty("legacyMachine", out var lm) && lm.ValueKind == JsonValueKind.String ? lm.GetString() : null;
                this._lastRelayFolder = root.TryGetProperty("folder", out var fd) && fd.ValueKind == JsonValueKind.String ? fd.GetString() : null;

                var requestOrigin = request.RequestUri!.GetLeftPart(UriPartial.Authority);
                var startUrl = this.OverrideRelayStartUrl
                    ?? $"{requestOrigin}/admin-auth?state={Uri.EscapeDataString(this._lastRelayState ?? string.Empty)}";
                return JsonResponse(new { relayStartUrl = startUrl });
            }

            if (path == "/api/admin-auth/exchange")
            {
                this.RelayExchangeCallCount++;
                if (this.CorruptPkceCheck)
                {
                    return new HttpResponseMessage(HttpStatusCode.BadRequest);
                }

                if (!string.IsNullOrEmpty(this.OverrideExchangeErrorCode))
                {
                    return new HttpResponseMessage(this.OverrideExchangeErrorCode == "machine-owned" ? HttpStatusCode.Conflict : HttpStatusCode.Forbidden)
                    {
                        Content = JsonContent.Create(new { error = this.OverrideExchangeErrorCode }),
                    };
                }

                var now = DateTimeOffset.UtcNow;
                var nowSec = now.ToUnixTimeSeconds();
                var exp = this.ExpiredSeconds > 0 ? nowSec - this.ExpiredSeconds : nowSec + 300;
                var requestOrigin = request.RequestUri!.GetLeftPart(UriPartial.Authority);
                var assertionClaims = new JsonObject
                {
                    ["typ"] = "hnmo-admin-oidc-v1",
                    ["purpose"] = this.OverrideRelayAssertionPurpose ?? "admin",
                    ["iss"] = this.OverrideIssuer ?? requestOrigin,
                    ["aud"] = this.OverrideAudience ?? this._lastRelayCallback ?? string.Empty,
                    ["keyId"] = this._adminAuthKeyId,
                    ["jti"] = this.FixedJti ?? Guid.NewGuid().ToString("N"),
                    ["iat"] = nowSec,
                    ["exp"] = exp,
                    ["nonceHash"] = this.OverrideRelayNonceHash ?? this.OverrideNonce ?? this._lastRelayNonceHash ?? string.Empty,
                    ["machine"] = this._lastRelayMachine ?? HostMachineIdentity.MachineId,
                    ["legacyMachine"] = this._lastRelayLegacyMachine,
                    ["folder"] = this._lastRelayFolder,
                    ["provider"] = "google",
                    ["sub"] = this.NextIdentity.Subject,
                    ["email"] = this.NextIdentity.Email,
                    ["emailVerified"] = this.NextIdentity.EmailVerified,
                };
                if (this.EmitLiveNonceAsHash || this.OverrideRelayNonce is not null)
                {
                    assertionClaims["nonce"] = this.OverrideRelayNonce ?? this._lastRelayNonceHash ?? string.Empty;
                }

                var assertionBytes = Encoding.UTF8.GetBytes(assertionClaims.ToJsonString());
                var adminAuthPrefix = this.UseRawAdminAuthSignature ? [] : Encoding.UTF8.GetBytes("HNMO-ADMIN-AUTH-V1\n");
                var assertionSignedBytes = new byte[adminAuthPrefix.Length + assertionBytes.Length];
                adminAuthPrefix.CopyTo(assertionSignedBytes, 0);
                assertionBytes.CopyTo(assertionSignedBytes, adminAuthPrefix.Length);
                var assertionSig = SignEd25519(assertionSignedBytes, (Ed25519PrivateKeyParameters)this._adminAuthKey.Private);
                if (this.TamperJwtSignature)
                {
                    assertionSig[0] ^= 0xFF;
                }

                var hostLinkClaims = new JsonObject
                {
                    ["v"] = 1,
                    ["iss"] = "hnmo-hub",
                    ["authMethod"] = "google-relay",
                    ["purpose"] = "admin",
                    ["accountId"] = "acc_hub_01",
                    ["maskedEmail"] = AdminGoogleAuthService.MaskEmail(this.NextIdentity.Email),
                    ["authMethods"] = new JsonArray("google"),
                    ["machine"] = this._lastRelayMachine ?? HostMachineIdentity.MachineId,
                    ["legacyMachine"] = this._lastRelayLegacyMachine,
                    ["folder"] = this._lastRelayFolder,
                    ["rev"] = ++this._hostLinkRev,
                    ["issuedAtUtc"] = now.ToString("O"),
                    ["expiresAtUtc"] = now.AddDays(30).ToString("O"),
                    ["unlimitedSeasons"] = true,
                };
                var hlPayloadBytes = Encoding.UTF8.GetBytes(hostLinkClaims.ToJsonString());
                var prefixBytes = Encoding.UTF8.GetBytes(HostLinkVerifier.DomainPrefix);
                var hlSignedBytes = new byte[prefixBytes.Length + hlPayloadBytes.Length];
                prefixBytes.CopyTo(hlSignedBytes, 0);
                hlPayloadBytes.CopyTo(hlSignedBytes, prefixBytes.Length);
                var signingKeyForHostLink = this.SignHostLinkWithAdminKey
                    ? (Ed25519PrivateKeyParameters)this._adminAuthKey.Private
                    : (Ed25519PrivateKeyParameters)this._hostLinkKey.Private;
                var hlKeyId = this.SignHostLinkWithAdminKey ? this._adminAuthKeyId : this._hostLinkKeyId;
                var hlSig = SignEd25519(hlSignedBytes, signingKeyForHostLink);

                // Exactly the fields of the hub's own answer; its test 2 in tests/admin-auth.test.mts holds them fast.
                var answer = new JsonObject
                {
                    ["payload"] = Convert.ToBase64String(assertionBytes),
                    ["signature"] = Convert.ToBase64String(assertionSig),
                    ["keyId"] = this._adminAuthKeyId,
                    ["purpose"] = "admin",
                    ["hostLink"] = new JsonObject
                    {
                        ["payload"] = Convert.ToBase64String(hlPayloadBytes),
                        ["signature"] = Convert.ToBase64String(hlSig),
                        ["keyId"] = hlKeyId,
                    },
                };
                if (this.AccountToken is not null)
                {
                    answer["accountToken"] = this.AccountToken;
                }

                return JsonResponse(answer);
            }

            if (path == "/oauth2/v3/certs")
            {
                var p = this._rsa.ExportParameters(false);
                return JsonResponse(new
                {
                    keys = new[]
                    {
                        new
                        {
                            kty = "RSA",
                            alg = "RS256",
                            use = "sig",
                            kid = this._rsaKid,
                            n = Base64Url(p.Modulus!),
                            e = Base64Url(p.Exponent!),
                        },
                    },
                });
            }

            if (path == "/oauth2/token")
            {
                var form = await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var parsed = ParseForm(form);
                if (this.CorruptPkceCheck)
                {
                    return new HttpResponseMessage(HttpStatusCode.BadRequest);
                }

                var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
                var exp = this.ExpiredSeconds > 0 ? now - this.ExpiredSeconds : now + 300;
                var headerObj = this.UseUnsignedAlgNoneJwt
                    ? new JsonObject { ["alg"] = "none", ["typ"] = "JWT" }
                    : new JsonObject { ["alg"] = "RS256", ["typ"] = "JWT", ["kid"] = this._rsaKid };
                var claimsObj = new JsonObject
                {
                    ["iss"] = this.OverrideIssuer ?? "https://accounts.google.com",
                    ["aud"] = this.OverrideAudience ?? this._directClientId,
                    ["sub"] = this.NextIdentity.Subject,
                    ["email"] = this.NextIdentity.Email,
                    ["email_verified"] = this.NextIdentity.EmailVerified,
                    ["nonce"] = this.OverrideNonce ?? this._lastDirectNonce ?? string.Empty,
                    ["iat"] = now,
                    ["exp"] = exp,
                    ["jti"] = this.FixedJti ?? Guid.NewGuid().ToString("N"),
                };
                var headerB64 = Base64Url(Encoding.UTF8.GetBytes(headerObj.ToJsonString()));
                var payloadB64 = Base64Url(Encoding.UTF8.GetBytes(claimsObj.ToJsonString()));
                var signingInput = $"{headerB64}.{payloadB64}";
                var sigBytes = this.UseUnsignedAlgNoneJwt
                    ? []
                    : this._rsa.SignData(Encoding.ASCII.GetBytes(signingInput), HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                if (this.TamperJwtSignature && sigBytes.Length > 0)
                {
                    sigBytes[0] ^= 0xFF;
                }

                var idToken = $"{signingInput}.{Base64Url(sigBytes)}";
                _ = parsed;
                return JsonResponse(new { id_token = idToken, token_type = "Bearer", expires_in = 300 });
            }

            return new HttpResponseMessage(HttpStatusCode.NotFound);
        }

        private string? _lastDirectNonce;
        private string? _lastRelayState;
        private string? _lastRelayNonceHash;
        private string? _lastRelayCallback;
        private string? _lastRelayMachine;
        private string? _lastRelayLegacyMachine;
        private string? _lastRelayFolder;
        private long _hostLinkRev;

        public void SetLastDirectNonce(string nonce) => this._lastDirectNonce = nonce;

        private static AsymmetricCipherKeyPair GenerateEd25519KeyPair()
        {
            var generator = new Ed25519KeyPairGenerator();
            generator.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
            return generator.GenerateKeyPair();
        }

        private static string ExportPublicKeyPem(AsymmetricKeyParameter publicKey)
        {
            using var writer = new StringWriter();
            new PemWriter(writer).WriteObject(publicKey);
            return writer.ToString();
        }

        private static byte[] SignEd25519(byte[] message, Ed25519PrivateKeyParameters privateKey)
        {
            var signer = new Ed25519Signer();
            signer.Init(true, privateKey);
            signer.BlockUpdate(message, 0, message.Length);
            return signer.GenerateSignature();
        }

        private static HttpResponseMessage JsonResponse(object obj) => new(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(obj),
        };

        private static string Base64Url(byte[] bytes)
            => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        private static Dictionary<string, string> ParseForm(string body)
        {
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var part in body.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = part.IndexOf('=');
                if (eq > 0)
                {
                    dict[Uri.UnescapeDataString(part[..eq].Replace('+', ' '))] = Uri.UnescapeDataString(part[(eq + 1)..].Replace('+', ' '));
                }
            }

            return dict;
        }
    }
}
