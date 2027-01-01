// <copyright file="DevQaBotStudioDeveloperTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Threading;
using HNMO.GameLogic;
using HNMO.GameLogic.DevQa;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.Api;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>A Bot Studio lease counts for the developer who signed in to the admin panel with Google, and for nobody else.</summary>
[TestFixture]
[NonParallelizable]
public sealed class DevQaBotStudioDeveloperTests
{
    // Made by the hub's own code with a throwaway key: for dev@example.com, this machine and https://play.example.com.
    private const string Lease = """
        {"schemaVersion":1,"domain":"HNMO-DEV-QA-LEASE-V1","kid":"6984ae46c4c54e61","signatureBase64Url":"3DNFdozL7Z0gb0nx28oZkVbx9l-Fpw7rlmOA8fW_8seEq5blGaMSbNV9xR3k1IDiIY7pv66Sx5kvQzddmSC1Aw","payload":{"leaseId":"dqb_e0a35cacd1937206","featureSwitch":"dev-qa:bot-studio","devGoogleIdHash":"eb2b6c0d061bbd5caa545b6d1184a1887b11dba0b1d7fd8ca5b42ebf0ad7d3a8","targetHostId":"0123456789abcdef","targetOriginHash":"5a0534bfcf8f8519b4f693f53fb705ace0d588a2ae19741914d2243e076516b1","ttlSeconds":86400,"revision":1,"issuedAtUtc":"2026-12-30T23:33:13.203Z","expiresAtUtc":"2026-12-31T23:33:13.203Z","nonce":"q_42553761aa65697d","maxVisibleBots":5,"maxSwarmBots":20,"allowIsolatedTestSpeedMultiplier":false,"revoked":false}}
        """;

    private const string PublicKey = """
        -----BEGIN PUBLIC KEY-----
        MCowBQYDK2VwAyEAuuEyNFrdeJ+00usQ3KJ/CCC+zcSDusnYkE8lFBcllYE=
        -----END PUBLIC KEY-----
        """;

    private static readonly DateTimeOffset Issued = DateTimeOffset.Parse("2026-12-30T23:33:13.203Z", CultureInfo.InvariantCulture);

    private readonly string _machineId = DeveloperHub.MachineId;
    private string _folder = null!;
    private DevQaBotStudioHostService _service = null!;

    /// <summary>Saves the lease.</summary>
    [SetUp]
    public void SetUp()
    {
        this._folder = Directory.CreateTempSubdirectory("hnmo-lease").FullName;
        File.WriteAllText(Path.Combine(this._folder, DevQaBotStudioEndpoints.DefaultLeaseFileName), Lease);
        DeveloperHub.MachineId = "0123456789abcdef";
        this._service = new DevQaBotStudioHostService(new DevQaSwarmGuard(isIsolatedTestMode: false), () => true, this._folder, () => Issued.AddHours(1))
        {
            TrustedKeys = [Encoding.ASCII.GetBytes(PublicKey)],
        };
    }

    /// <summary>Removes the lease.</summary>
    [TearDown]
    public void TearDown()
    {
        DeveloperHub.MachineId = this._machineId;
        Directory.Delete(this._folder, true);
    }

    /// <summary>The developer's Google sign-in opens it, however the address is written.</summary>
    /// <param name="email">The address which Google confirmed.</param>
    [TestCase("dev@example.com")]
    [TestCase("Dev@Example.com")]
    public async Task DeveloperIsAcceptedAsync(string email)
        => Assert.That(await this.GetErrorAsync(Login(email)).ConfigureAwait(false), Is.Null);

    /// <summary>Everybody else is refused.</summary>
    [Test]
    public async Task OthersAreRefusedAsync()
    {
        const string mismatch = "DQB_DEV_IDENTITY_MISMATCH";
        Assert.That(await this.GetErrorAsync(null).ConfigureAwait(false), Is.EqualTo(mismatch), "no Google account linked");
        Assert.That(await this.GetErrorAsync(Login("other@example.com")).ConfigureAwait(false), Is.EqualTo(mismatch));
        Assert.That(
            await this.GetErrorAsync(new AdminUserExternalLogin { InvitePending = true, NormalizedEmail = "dev@example.com" }).ConfigureAwait(false),
            Is.EqualTo(mismatch),
            "an invitation which nobody accepted");
        Assert.That(await this.GetErrorAsync(Login("dev@example.com"), isSignedIn: false).ConfigureAwait(false), Is.EqualTo(mismatch));
    }

    /// <summary>A lease for one address of the panel doesn't count at another one.</summary>
    /// <param name="scheme">The scheme.</param>
    /// <param name="host">The host.</param>
    [TestCase("https", "other.example.com")]
    [TestCase("https", "play.example.com:8443")]
    [TestCase("http", "play.example.com")]
    public async Task OtherAddressIsRefusedAsync(string scheme, string host)
        => Assert.That(await this.GetErrorAsync(Login("dev@example.com"), scheme: scheme, host: host).ConfigureAwait(false), Is.EqualTo("DQB_TARGET_MISMATCH"));

    /// <summary>Another admin who opens the page doesn't stop the bots of the developer.</summary>
    [Test]
    public async Task OtherAdminDoesNotStopTheBotsAsync()
    {
        var stopped = new List<string>();
        var guard = new DevQaSwarmGuard(isIsolatedTestMode: false, onDespawnAll: (_, reason) => stopped.Add(reason));
        this._service = new DevQaBotStudioHostService(guard, () => true, this._folder, () => Issued.AddHours(1)) { TrustedKeys = this._service.TrustedKeys };
        Assert.That(await this.GetErrorAsync(Login("dev@example.com")).ConfigureAwait(false), Is.Null);
        Assert.That(guard.TryStartBotSession("bot-1", isVisible: true, Issued.AddHours(1)).Allowed, Is.True);
        Assert.That(guard.ActiveVisibleBotCount, Is.EqualTo(1));

        Assert.That(await this.GetErrorAsync(Login("other@example.com")).ConfigureAwait(false), Is.EqualTo("DQB_DEV_IDENTITY_MISMATCH"));
        Assert.That(guard.ActiveVisibleBotCount, Is.EqualTo(1));

        File.Delete(Path.Combine(this._folder, DevQaBotStudioEndpoints.DefaultLeaseFileName));
        await this.GetErrorAsync(Login("other@example.com")).ConfigureAwait(false);
        Assert.That(guard.ActiveVisibleBotCount, Is.Zero, "a lease which is gone stops them for everybody");
    }

    /// <summary>Row 134: /api/admin/devqa/lease is closed by default, requires a Hub-signed developer machine, and returns the signed lease when valid.</summary>
    [Test]
    public async Task LeaseEndpoint_ClosedByDefault_RequiresDeveloperMachine_AndHandsOutSignedLeaseAsync()
    {
        var guard = new DevQaSwarmGuard(isIsolatedTestMode: false);
        var nonDevSvc = new DevQaBotStudioHostService(guard, () => true, this._folder, () => Issued.AddHours(1), isDeveloperMachine: () => false)
        {
            TrustedKeys = this._service.TrustedKeys,
        };
        var nonDev = await this.CallLeaseEndpointAsync(nonDevSvc, Login("dev@example.com")).ConfigureAwait(false);
        Assert.That(nonDev.StatusCode, Is.EqualTo(403));
        Assert.That(nonDev.Body, Does.Contain("developer_machine_required"));

        var disabledSvc = new DevQaBotStudioHostService(guard, () => false, this._folder, () => Issued.AddHours(1), isDeveloperMachine: () => true)
        {
            TrustedKeys = this._service.TrustedKeys,
        };
        var disabled = await this.CallLeaseEndpointAsync(disabledSvc, Login("dev@example.com")).ConfigureAwait(false);
        Assert.That(disabled.StatusCode, Is.EqualTo(403));
        Assert.That(disabled.Body, Does.Contain("feature_disabled"));

        var devSvc = new DevQaBotStudioHostService(guard, () => true, this._folder, () => Issued.AddHours(1), isDeveloperMachine: () => true)
        {
            TrustedKeys = this._service.TrustedKeys,
        };
        var ok = await this.CallLeaseEndpointAsync(devSvc, Login("dev@example.com")).ConfigureAwait(false);
        Assert.That(ok.StatusCode, Is.EqualTo(200));
        Assert.That(ok.Body, Does.Contain("HNMO-DEV-QA-LEASE-V1"));
    }

    private async Task<(int StatusCode, string Body)> CallLeaseEndpointAsync(
        DevQaBotStudioHostService service,
        AdminUserExternalLogin? login,
        string scheme = "https",
        string host = "play.example.com")
    {
        var userId = Guid.NewGuid();
        var logins = new Mock<IAdminUserExternalLoginRepository>();
        logins.Setup(l => l.GetByUserIdAsync(userId, ExternalLoginProviders.Google, It.IsAny<CancellationToken>())).ReturnsAsync(login);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(logins.Object);
        await using var provider = services.BuildServiceProvider();
        var context = new DefaultHttpContext
        {
            RequestServices = provider,
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], "test")),
        };
        context.Request.Scheme = scheme;
        context.Request.Host = new HostString(host);
        using var body = new MemoryStream();
        context.Response.Body = body;
        var result = await DevQaBotStudioEndpoints.HandleLeaseAsync(context, service).ConfigureAwait(false);
        await result.ExecuteAsync(context).ConfigureAwait(false);
        return (context.Response.StatusCode, Encoding.UTF8.GetString(body.ToArray()));
    }

    private static AdminUserExternalLogin Login(string email)
        => new() { ProviderSubject = "1", VerifiedEmail = email, NormalizedEmail = email.ToLowerInvariant() };

    private async Task<string?> GetErrorAsync(AdminUserExternalLogin? login, bool isSignedIn = true, string scheme = "https", string host = "play.example.com")
    {
        var userId = Guid.NewGuid();
        var logins = new Mock<IAdminUserExternalLoginRepository>();
        logins.Setup(l => l.GetByUserIdAsync(userId, ExternalLoginProviders.Google, It.IsAny<CancellationToken>())).ReturnsAsync(login);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(logins.Object);
        await using var provider = services.BuildServiceProvider();
        var context = new DefaultHttpContext
        {
            RequestServices = provider,
            User = new ClaimsPrincipal(isSignedIn ? new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, userId.ToString())], "test") : new ClaimsIdentity()),
        };
        context.Request.Scheme = scheme;
        context.Request.Host = new HostString(host);
        using var body = new MemoryStream();
        context.Response.Body = body;
        var result = await DevQaBotStudioEndpoints.HandleStatusAsync(context, this._service).ConfigureAwait(false);
        await result.ExecuteAsync(context).ConfigureAwait(false);
        var status = JsonSerializer.Deserialize<DevQaStatusResponseDto>(body.ToArray())!;
        Assert.That(status.LeaseValid, Is.EqualTo(status.ErrorCode is null));
        return status.ErrorCode;
    }
}
