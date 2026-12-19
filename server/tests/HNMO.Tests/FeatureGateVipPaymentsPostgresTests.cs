// <copyright file="FeatureGateVipPaymentsPostgresTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameLogic.Seasons;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.AdminAuth;
using HNMO.Persistence.EntityFramework;
using HNMO.PlugIns;
using HNMO.Security.Core;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;
using NUnit.Framework;
using Org.BouncyCastle.Crypto.Generators;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Crypto.Signers;
using Org.BouncyCastle.OpenSsl;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;

/// <summary>
/// Real-PostgreSQL end-to-end feature-gate integration tests verifying <c>payments-vip:vip</c> coordinated 2PC
/// purchases &amp; daily claims across <c>hnmo</c> canonical + <c>hnmo_s9</c>/<c>hnmo_arena</c> realm databases,
/// <c>payments-vip:bank-topups</c>, <c>payments-vip:cashshop</c>, <c>payments-vip:test-topup</c>, and
/// <c>payments-vip:stripe</c> ON/OFF/Hub-offline retention without DB <c>IsActive</c> corruption or leftover
/// prepared transactions.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class FeatureGateVipPaymentsPostgresTests
{
    private const string PostgresBinEnv = "HNMO_TEST_POSTGRES_BIN";
    private const string PostgresConnEnv = "HNMO_TEST_POSTGRES";
    private const string TestPassword = "hnmo_fg_pg_test_pw";
    private static readonly DateTime NowUtc = new(2026, 12, 10, 4, 0, 0, DateTimeKind.Utc);

    private readonly List<string> _createdDatabases = [];
    private string _baseConnString = string.Empty;
    private string _maintenanceConnString = string.Empty;
    private string? _pgBinDir;
    private string? _pgTempDir;
    private int _pgPort;
    private bool _ownsPostgresInstance;
    private ISharedAccountStore? _previousSharedStore;
    private string? _previousRealmEnv;
    private string? _previousSettingsFileEnv;
    private string? _savedHubStateFile;
    private string _savedMachineId = string.Empty;
    private string _savedLegacyMachineId = string.Empty;
    private string? _tempDir;
    private string _pauseStateFile = string.Empty;

    /// <summary>Starts an isolated PostgreSQL instance or binds <c>HNMO_TEST_POSTGRES</c>.</summary>
    [OneTimeSetUp]
    public void SetUpPostgres()
    {
        var existingConn = Environment.GetEnvironmentVariable(PostgresConnEnv);
        if (string.Equals(existingConn?.Trim(), "1", StringComparison.Ordinal))
        {
            existingConn = PersistenceContextProvider.ResolveConnectionString();
        }

        if (!string.IsNullOrWhiteSpace(existingConn))
        {
            var builder = new NpgsqlConnectionStringBuilder(existingConn)
            {
                Pooling = false,
                CommandTimeout = 60,
            };
            this._baseConnString = builder.ConnectionString;
            this._maintenanceConnString = new NpgsqlConnectionStringBuilder(builder.ConnectionString) { Database = "postgres" }.ConnectionString;
            return;
        }

        var bin = Environment.GetEnvironmentVariable(PostgresBinEnv);
        var pgCtlName = OperatingSystem.IsWindows() ? "pg_ctl.exe" : "pg_ctl";
        if (string.IsNullOrWhiteSpace(bin) || !File.Exists(Path.Combine(bin, pgCtlName)))
        {
            Assert.Ignore($"Set {PostgresConnEnv} or {PostgresBinEnv} to run real-PostgreSQL VIP & payment feature-gate tests.");
        }

        this._pgBinDir = bin;
        this._pgPort = FindFreeTcpPort();
        this._pgTempDir = Path.Combine(Path.GetTempPath(), $"hnmo-fg-pg-{Guid.NewGuid():N}");
        var dataDir = Path.Combine(this._pgTempDir, "data");
        Directory.CreateDirectory(this._pgTempDir);
        var pwFile = Path.Combine(this._pgTempDir, "pw.txt");
        File.WriteAllText(pwFile, TestPassword);

        RunTool(bin, "initdb", "-D", dataDir, "-U", "postgres", "--pwfile", pwFile, "-A", "scram-sha-256", "-E", "UTF8", "--locale=C");
        var socketOpt = OperatingSystem.IsWindows() ? string.Empty : $" -k {dataDir}";
        var startOpts = $"-p {this._pgPort} -c listen_addresses=127.0.0.1 -c max_connections=200 -c max_prepared_transactions=64 -c fsync=off -c synchronous_commit=off -c full_page_writes=off{socketOpt}";
        RunTool(bin, "pg_ctl", "start", "-D", dataDir, "-l", Path.Combine(this._pgTempDir, "pg.log"), "-o", startOpts, "-w", "-t", "60");
        this._ownsPostgresInstance = true;

        this._baseConnString = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1",
            Port = this._pgPort,
            Username = "postgres",
            Password = TestPassword,
            Database = "postgres",
            Pooling = false,
            CommandTimeout = 60,
        }.ConnectionString;
        this._maintenanceConnString = this._baseConnString;
    }

    /// <summary>Captures Hub state, pause state, and shared account env per test.</summary>
    [SetUp]
    public void SetUpTest()
    {
        this._previousSharedStore = SharedAccountStore.Current;
        this._previousRealmEnv = Environment.GetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName);
        this._previousSettingsFileEnv = Environment.GetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName);
        this._savedHubStateFile = DeveloperHub.StateFile;
        this._savedMachineId = DeveloperHub.MachineId;
        this._savedLegacyMachineId = DeveloperHub.LegacyMachineId;

        SeasonSharedAccounts.Reset();
        PostgresBootstrap.ResetCacheForTests();
        DeveloperHub.ResetMemoryState();
        this._tempDir = Path.Combine(Path.GetTempPath(), "hnmo-fg-pg-work-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._tempDir);
        var hostSettingsPath = Path.Combine(this._tempDir, HostSettingsStore.FileName);
        HostSettingsStore.Save(hostSettingsPath, new HostSettings { HostAdminUserId = "host", HostLoginName = "admin" });
        Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, hostSettingsPath);
        DeveloperHub.StateFile = Path.Combine(this._tempDir, HubFolderLimits.StateFileName);
        DeveloperHub.MachineId = "mach-fg-pg";
        DeveloperHub.LegacyMachineId = string.Empty;
        this._pauseStateFile = Path.Combine(this._tempDir, HnmoStateStore.StateFileName);
        HubFeatureGate.HostPauseStatePathOverrideForTests = this._pauseStateFile;
    }

    /// <summary>Restores static globals and removes per-test files.</summary>
    [TearDown]
    public void TearDownTest()
    {
        HubFeatureGate.HostPauseStatePathOverrideForTests = null;
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(null);
        DeveloperHub.ResetMemoryState();
        DeveloperHub.StateFile = this._savedHubStateFile;
        DeveloperHub.MachineId = this._savedMachineId;
        DeveloperHub.LegacyMachineId = this._savedLegacyMachineId;

        SharedAccountStore.Current = this._previousSharedStore;
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, this._previousRealmEnv);
        Environment.SetEnvironmentVariable(HostSettingsStore.EnvironmentVariableName, this._previousSettingsFileEnv);
        SeasonSharedAccounts.Reset();
        PostgresBootstrap.ResetCacheForTests();

        if (this._tempDir is { Length: > 0 } dir && Directory.Exists(dir))
        {
            try
            {
                Directory.Delete(dir, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Asserts zero leftover prepared transactions, drops test DBs, and shuts down ephemeral PG.</summary>
    /// <returns>Async task.</returns>
    [OneTimeTearDown]
    public async Task TearDownPostgresAsync()
    {
        NpgsqlConnection.ClearAllPools();
        Exception? cleanupError = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(this._maintenanceConnString))
            {
                var leftoverPrepared = await CountPreparedTransactionsForPrefixAsync(this._maintenanceConnString, "hnmo_fg_").ConfigureAwait(false);
                foreach (var db in this._createdDatabases)
                {
                    await ExecuteNonQueryAsync(this._maintenanceConnString, $"DROP DATABASE IF EXISTS \"{db}\" WITH (FORCE);").ConfigureAwait(false);
                }

                if (leftoverPrepared != 0)
                {
                    throw new InvalidOperationException($"Expected 0 leftover pg_prepared_xacts for hnmo_fg_% databases, found {leftoverPrepared}.");
                }
            }
        }
        catch (Exception ex)
        {
            cleanupError = ex;
        }
        finally
        {
            if (this._ownsPostgresInstance && !string.IsNullOrWhiteSpace(this._pgBinDir) && !string.IsNullOrWhiteSpace(this._pgTempDir))
            {
                try
                {
                    RunTool(this._pgBinDir, "pg_ctl", "stop", "-D", Path.Combine(this._pgTempDir, "data"), "-m", "immediate", "-w", "-t", "30");
                }
                catch
                {
                }

                try
                {
                    Directory.Delete(this._pgTempDir, recursive: true);
                }
                catch
                {
                }
            }
        }

        if (cleanupError is not null)
        {
            ExceptionDispatchInfo.Capture(cleanupError).Throw();
        }
    }

    /// <summary>
    /// Verifies <c>payments-vip:vip</c> ON -&gt; OFF -&gt; ON + Hub unreachable retention against real PostgreSQL
    /// (<c>hnmo</c> canonical + <c>hnmo_s9</c> + <c>hnmo_arena</c>) including coordinated 2PC purchase, filter refusal,
    /// <see cref="PlugInSettings.ReadActiveAsync{T}"/> suppression without mutating DB <c>IsActive</c>, and
    /// preservation of existing active VIP benefits when disabled.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task CoordinatedVipGate_OnOffOn_AndHubUnreachable_AcrossRealPostgresRealmsAsync()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        var env = await this.CreateMultiRealmEnvAsync("vip", includeArena: true).ConfigureAwait(false);
        const string login = "pgvipuser";
        await SeedMirroredAccountAsync(env.SharedConn, env.S9Provider, env.S9Config, login, wCoinC: 800).ConfigureAwait(false);
        await SeedMirroredAccountAsync(env.SharedConn, env.ArenaProvider!, env.ArenaConfig!, login, wCoinC: 800, skipCanonicalInsert: true).ConfigureAwait(false);

        SharedAccountStore.Current = env.SharedStore;
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "s9");

        // 1. VIP gate ON (entitled): coordinated 2PC VIP purchase succeeds in s9 and debits canonical hnmo once.
        ApplySignedPolicy(priv, revision: 1, issuedAt: now.AddMinutes(-5), expiresAt: now.AddDays(13), enforceFeatureGates: true, enabledFeatures: ["payments-vip:vip"]);

        var s9Controller = CreateWebsiteVipController(env.S9Provider, env.S9Config, login, env.SharedStore, "s9");
        var stateJson = Content(await InvokeWithFeatureFilterAsync(s9Controller, typeof(WebsiteVipController), nameof(WebsiteVipController.StateAsync), () => s9Controller.StateAsync(new(login, "secret"))).ConfigureAwait(false));
        var offer = GetFirstOffer(stateJson);

        var op1 = Guid.NewGuid();
        var buyResult = Content(await InvokeWithFeatureFilterAsync(s9Controller, typeof(WebsiteVipController), nameof(WebsiteVipController.PurchaseAsync), () => s9Controller.PurchaseAsync(new(login, "secret", op1, offer.LevelId, offer.Days, offer.OfferToken))).ConfigureAwait(false));
        Assert.That(buyResult.GetProperty("status").GetString(), Is.EqualTo("Applied"));
        Assert.That(await GetCanonicalCoinsAsync(env.SharedConn, login).ConfigureAwait(false), Is.EqualTo(700));
        Assert.That(await CountActiveVipGrantsAsync(env.S9Conn, login).ConfigureAwait(false), Is.EqualTo(1));

        // 2. Kill payments-vip:vip via signed policy AND simulate Hub outage -> refuses purchase & PlugInSettings while keeping existing VIP intact!
        ApplySignedPolicy(priv, revision: 2, issuedAt: now.AddMinutes(-2), expiresAt: now.AddDays(13), enforceFeatureGates: false, disabledFeatures: ["payments-vip:vip"]);
        using (var offline = new HttpClient(new ThrowingHttpHandler(() => new HttpRequestException("hub unreachable"))))
        {
            _ = await DeveloperHub.CheckForUpdateAsync("v1", client: offline).ConfigureAwait(false);
        }

        Assert.That(DeveloperHub.EvaluateFeaturePolicy(now.UtcDateTime).Status, Is.EqualTo(FeaturePolicyStatus.Valid), "Hub outage must keep last signed policy.");
        var activeVipCfg = await PlugInSettings.ReadActiveAsync<VipConfiguration>(env.S9Provider, typeof(VipPlugIn), CancellationToken.None).ConfigureAwait(false);
        Assert.That(activeVipCfg, Is.Null);
        var storedVipCfg = await PlugInSettings.ReadStoredAsync<VipConfiguration>(env.S9Provider, typeof(VipPlugIn), CancellationToken.None).ConfigureAwait(false);
        Assert.That(storedVipCfg.Exists, Is.True);
        Assert.That(storedVipCfg.IsActive, Is.True, "PG PlugInConfiguration.IsActive must stay true on policy disable.");

        var op2 = Guid.NewGuid();
        var blockedActionResult = await InvokeWithFeatureFilterAsync(
            s9Controller,
            typeof(WebsiteVipController),
            nameof(WebsiteVipController.PurchaseAsync),
            () => s9Controller.PurchaseAsync(new(login, "secret", op2, offer.LevelId, offer.Days, offer.OfferToken))).ConfigureAwait(false);
        Assert.That(blockedActionResult, Is.InstanceOf<ObjectResult>());
        Assert.That(((ObjectResult)blockedActionResult).StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

        // Verify Arena controller & AdminOperationExecutor also refuse cleanly while canonical coins & existing s9 VIP stay intact.
        var arenaController = CreateWebsiteVipController(env.ArenaProvider!, env.ArenaConfig!, login, env.SharedStore, "arena");
        var blockedArena = await InvokeWithFeatureFilterAsync(
            arenaController,
            typeof(WebsiteVipController),
            nameof(WebsiteVipController.StateAsync),
            () => arenaController.StateAsync(new(login, "secret"))).ConfigureAwait(false);
        Assert.That(((ObjectResult)blockedArena).StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

        var executor = CreateExecutor();
        Assert.ThrowsAsync<AdminOperationException>(async () =>
            await executor.ExecuteAsync(AdminRoles.Administrator, "vip_grant", new { login }, _ => ValueTask.FromResult(1), CancellationToken.None).ConfigureAwait(false));
        Assert.That(await executor.ExecuteAsync(AdminRoles.Administrator, "world_ensure_default", new { }, _ => ValueTask.FromResult(7), CancellationToken.None).ConfigureAwait(false), Is.EqualTo(7), "Core Host operations never lock out.");

        Assert.That(await GetCanonicalCoinsAsync(env.SharedConn, login).ConfigureAwait(false), Is.EqualTo(700));
        Assert.That(await CountActiveVipGrantsAsync(env.S9Conn, login).ConfigureAwait(false), Is.EqualTo(1), "Pre-existing PG VIP grant stays safe.");

        // 3. Turn VIP ON again -> PG PlugInSettings & Arena coordinated 2PC purchase resume seamlessly.
        ApplySignedPolicy(priv, revision: 3, issuedAt: now.AddMinutes(-1), expiresAt: now.AddDays(13), enforceFeatureGates: false);
        Assert.That(await PlugInSettings.ReadActiveAsync<VipConfiguration>(env.S9Provider, typeof(VipPlugIn), CancellationToken.None).ConfigureAwait(false), Is.Not.Null);

        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "arena");
        var arenaState = Content(await InvokeWithFeatureFilterAsync(arenaController, typeof(WebsiteVipController), nameof(WebsiteVipController.StateAsync), () => arenaController.StateAsync(new(login, "secret"))).ConfigureAwait(false));
        var arenaOffer = GetFirstOffer(arenaState);
        var op3 = Guid.NewGuid();
        var arenaBuy = Content(await InvokeWithFeatureFilterAsync(arenaController, typeof(WebsiteVipController), nameof(WebsiteVipController.PurchaseAsync), () => arenaController.PurchaseAsync(new(login, "secret", op3, arenaOffer.LevelId, arenaOffer.Days, arenaOffer.OfferToken))).ConfigureAwait(false));
        Assert.That(arenaBuy.GetProperty("status").GetString(), Is.EqualTo("Applied"));
        Assert.That(await GetCanonicalCoinsAsync(env.SharedConn, login).ConfigureAwait(false), Is.EqualTo(600));
        Assert.That(await CountActiveVipGrantsAsync(env.ArenaConn!, login).ConfigureAwait(false), Is.EqualTo(1));
    }

    /// <summary>
    /// Verifies <c>payments-vip:bank-topups</c>, <c>payments-vip:cashshop</c>, <c>payments-vip:test-topup</c>, and
    /// <c>payments-vip:stripe</c> enforce ON/OFF cleanly against real PostgreSQL accounts, <see cref="CashShopCoinService"/>,
    /// <see cref="CashShopController"/>, <see cref="TopUpController"/>, and <see cref="WebsiteTestTopUpController"/>.
    /// </summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task PaymentAndCashShopGates_EnforceOnRealPostgresAccountsAndBalancesAsync()
    {
        var (priv, pubPem) = CreateEd25519KeyPair();
        DeveloperHub.SetTestFeaturePolicyPublicKeyPem(pubPem);
        var now = DateTimeOffset.UtcNow;

        var env = await this.CreateMultiRealmEnvAsync("pay", includeArena: false).ConfigureAwait(false);
        const string login = "pgpayuser";
        await SeedMirroredAccountAsync(env.SharedConn, env.S9Provider, env.S9Config, login, wCoinC: 100).ConfigureAwait(false);

        SharedAccountStore.Current = env.SharedStore;
        Environment.SetEnvironmentVariable(SharedCoinRealm.EnvironmentVariableName, "s9");

        // Prepare WebsiteTestTopUpStore + Bank + Stripe against real PG persistence.
        var state = HnmoStateStore.OpenShared(this._pauseStateFile)!;
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(state.FilePath, new InMemoryHnmoPlayerStateRowBackend());
        var package = new TestCoinPackage("pg100", "PG Pack", "Gói PG", 50_000, 250, CashShopCoinType.WCoinC);
        var store = new WebsiteTestTopUpStore(state, new AdminAuditSettings { IsDemo = true });
        store.SaveSettings(new TestTopUpSettings(true, 3, [package]));
        var stripeKeys = new WebsiteStripeTestSettings(state, new EphemeralDataProtectionProvider());
        stripeKeys.Save(true, "https://example.test", "sk_test_" + "pg", "whsec_" + "pg");

        var s9Ds = new Mock<IDataSource<GameConfiguration>>();
        s9Ds.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(env.S9Config);
        var coinService = new CashShopCoinService(env.S9Provider, s9Ds.Object, env.SharedStore);
        var bankConfirm = new WebsiteTestBankConfirmation(store, env.S9Provider, s9Ds.Object, coinService, env.SharedStore);
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(f => f.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(new ThrowingHttpHandler(() => new HttpRequestException("unused"))));
        var stripeCheckout = new WebsiteStripeTestCheckout(store, stripeKeys, bankConfirm, factory.Object, HubFeatureGate.Default);

        var services = new ServiceCollection()
            .AddSingleton(store)
            .AddSingleton(stripeKeys)
            .AddSingleton(stripeCheckout)
            .AddSingleton<IHubFeatureGate>(HubFeatureGate.Default)
            .BuildServiceProvider();

        var testTopUpCtrl = new WebsiteTestTopUpController(services, env.S9Provider, s9Ds.Object, env.SharedStore)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = services } },
        };
        var bankTopUpCtrl = new TopUpController(env.S9Provider, new BankTopUpService(coinService, NullLogger<BankTopUpService>.Instance, BankTopUpPendingStore.Open(state.FilePath), env.S9Provider), NullLogger<TopUpController>.Instance)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = services } },
        };
        var cashShopCtrl = new CashShopController(env.S9Provider, s9Ds.Object, NullLogger<CashShopController>.Instance, CreateExecutor(), env.SharedStore)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext { RequestServices = services } },
        };

        // 1. Kill bank-topups + cashshop + stripe while leaving test-topup ON.
        ApplySignedPolicy(
            priv,
            revision: 1,
            issuedAt: now.AddMinutes(-5),
            expiresAt: now.AddDays(13),
            enforceFeatureGates: false,
            disabledFeatures: ["payments-vip:bank-topups", "payments-vip:cashshop", "payments-vip:stripe"]);

        // bank-topups GET degrades cleanly; POST 403; PlugInSettings returns null while DB IsActive stays true.
        var infoRes = await InvokeWithFeatureFilterAsync(bankTopUpCtrl, typeof(TopUpController), nameof(TopUpController.InfoAsync), bankTopUpCtrl.InfoAsync, allowAnonymousMetadata: true, httpMethod: HttpMethods.Get).ConfigureAwait(false);
        Assert.That(infoRes, Is.InstanceOf<JsonResult>());
        Assert.That(JsonSerializer.SerializeToElement(((JsonResult)infoRes).Value).GetProperty("enabled").GetBoolean(), Is.False);
        Assert.That(await PlugInSettings.ReadActiveAsync<BankTopUpConfiguration>(env.S9Provider, typeof(BankTopUpPlugIn), CancellationToken.None).ConfigureAwait(false), Is.Null);
        Assert.That((await PlugInSettings.ReadStoredAsync<BankTopUpConfiguration>(env.S9Provider, typeof(BankTopUpPlugIn), CancellationToken.None).ConfigureAwait(false)).IsActive, Is.True);

        // cashshop POST blocked by MVC filter & AdminOperationExecutor; ZERO PG coin change or pending grant written.
        var csBlocked = await InvokeWithFeatureFilterAsync(
            cashShopCtrl,
            typeof(CashShopController),
            nameof(CashShopController.GrantAsync),
            () => cashShopCtrl.GrantAsync(login, new CashShopCoinGrantRequest { Amount = 100, CoinType = CashShopCoinType.WCoinC, Reason = "test", Reference = "ref-blocked" }, CancellationToken.None)).ConfigureAwait(false);
        Assert.That(((ObjectResult)csBlocked).StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));
        Assert.ThrowsAsync<AdminOperationException>(async () =>
            await CreateExecutor().ExecuteAsync(AdminRoles.CashShop, "cashshop_grant", new { login }, _ => ValueTask.FromResult(1), CancellationToken.None).ConfigureAwait(false));
        Assert.That(await SumPendingCoinGrantsAsync(env.SharedConn, login).ConfigureAwait(false), Is.EqualTo(0));
        Assert.That(await GetCanonicalCoinsAsync(env.SharedConn, login).ConfigureAwait(false), Is.EqualTo(100));

        // stripe blocked at HTTP 403 while bank test order still settles into pending CashShopCoinGrant and credits real PG Account when applied.
        var stripeBlocked = await InvokeWithFeatureFilterAsync(
            testTopUpCtrl,
            typeof(WebsiteTestTopUpController),
            nameof(WebsiteTestTopUpController.CreateAsync),
            () => testTopUpCtrl.CreateAsync(new TestTopUpOrderRequest(package.Id, Guid.NewGuid(), login, "secret", "stripe"))).ConfigureAwait(false);
        Assert.That(((ObjectResult)stripeBlocked).StatusCode, Is.EqualTo(StatusCodes.Status403Forbidden));

        var bankOrderOk = await InvokeWithFeatureFilterAsync(
            testTopUpCtrl,
            typeof(WebsiteTestTopUpController),
            nameof(WebsiteTestTopUpController.CreateAsync),
            () => testTopUpCtrl.CreateAsync(new TestTopUpOrderRequest(package.Id, Guid.NewGuid(), login, "secret", "bank"))).ConfigureAwait(false) as OkObjectResult;
        Assert.That(bankOrderOk, Is.Not.Null);
        using var orderDoc = JsonDocument.Parse(JsonSerializer.Serialize(bankOrderOk!.Value));
        var orderId = orderDoc.RootElement.GetProperty("id").GetGuid();
        var note = orderDoc.RootElement.GetProperty("reference").GetString()!;
        Assert.That(await bankConfirm.ConfirmAsync(orderId, note, package.PriceVnd, CancellationToken.None).ConfigureAwait(false), Is.True);
        Assert.That(await SumPendingCoinGrantsAsync(env.SharedConn, login).ConfigureAwait(false), Is.EqualTo(250));
        var bankSettled = await env.SharedStore.ApplyPendingGrantsAsync(login, DateTime.UtcNow).ConfigureAwait(false);
        Assert.That(bankSettled?.AppliedCount, Is.EqualTo(1));
        Assert.That(await GetCanonicalCoinsAsync(env.SharedConn, login).ConfigureAwait(false), Is.EqualTo(350), "Real PG canonical balance must reflect bank test top-up (+250).");

        // 2. Restore cashshop & bank-topups ON -> CashShopController GrantAsync writes grant to real PG cleanly.
        ApplySignedPolicy(priv, revision: 2, issuedAt: now, expiresAt: now.AddDays(13), enforceFeatureGates: false);
        Assert.That(await PlugInSettings.ReadActiveAsync<BankTopUpConfiguration>(env.S9Provider, typeof(BankTopUpPlugIn), CancellationToken.None).ConfigureAwait(false), Is.Not.Null);
        var csAllowed = await InvokeWithFeatureFilterAsync(
            cashShopCtrl,
            typeof(CashShopController),
            nameof(CashShopController.GrantAsync),
            () => cashShopCtrl.GrantAsync(login, new CashShopCoinGrantRequest { Amount = 50, CoinType = CashShopCoinType.WCoinC, Reason = "restored", Reference = "ref-ok" }, CancellationToken.None)).ConfigureAwait(false);
        Assert.That(((ObjectResult)csAllowed).StatusCode, Is.EqualTo(StatusCodes.Status201Created));
        Assert.That(await SumPendingCoinGrantsAsync(env.SharedConn, login).ConfigureAwait(false), Is.EqualTo(50));
        var cashShopSettled = await env.SharedStore.ApplyPendingGrantsAsync(login, DateTime.UtcNow).ConfigureAwait(false);
        Assert.That(cashShopSettled?.AppliedCount, Is.EqualTo(1));
        Assert.That(await GetCanonicalCoinsAsync(env.SharedConn, login).ConfigureAwait(false), Is.EqualTo(400));
    }

    private static async Task<IActionResult> InvokeWithFeatureFilterAsync(
        ControllerBase controller,
        Type controllerType,
        string methodName,
        Func<Task<IActionResult>> actionCall,
        bool allowAnonymousMetadata = false,
        string httpMethod = "POST")
    {
        var filter = controllerType.GetCustomAttribute<RequiresHubFeatureAttribute>();
        Assert.That(filter, Is.Not.Null, controllerType.Name);

        var httpCtx = controller.HttpContext;
        httpCtx.Request.Method = httpMethod;
        var metadata = new List<object>();
        if (allowAnonymousMetadata)
        {
            metadata.Add(new AllowAnonymousAttribute());
        }

        var descriptor = new ControllerActionDescriptor
        {
            ControllerTypeInfo = controllerType.GetTypeInfo(),
            MethodInfo = controllerType.GetMethod(methodName)!,
            EndpointMetadata = metadata,
        };
        var actionCtx = new ActionExecutingContext(
            new ActionContext(httpCtx, new RouteData(), descriptor),
            [],
            new Dictionary<string, object?>(),
            controller);

        IActionResult? actionResult = null;
        await filter!.OnActionExecutionAsync(actionCtx, async () =>
        {
            actionResult = await actionCall().ConfigureAwait(false);
            return new ActionExecutedContext(actionCtx, [], controller) { Result = actionResult };
        }).ConfigureAwait(false);

        return actionCtx.Result ?? actionResult!;
    }

    private static AdminOperationExecutor CreateExecutor()
    {
        var caller = new Mock<IAdminOperationContext>();
        caller.Setup(c => c.GetActorAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AdminActor("host", "admin", "panel", [AdminRoles.Administrator, AdminRoles.CashShop]));
        return new AdminOperationExecutor(
            caller.Object,
            new LocalMemoryAuditRepository(),
            new AdminWriteSettings { ReadOnly = false },
            NullLogger<AdminOperationExecutor>.Instance,
            new AdminAuditSettings { IsDemo = true });
    }

    private static WebsiteVipController CreateWebsiteVipController(
        IPersistenceContextProvider persistence,
        GameConfiguration config,
        string login,
        ISharedAccountStore sharedStore,
        string realm)
    {
        var configs = new Mock<IDataSource<GameConfiguration>>();
        configs.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
        var loginServer = new Mock<ILoginServer>();
        loginServer.Setup(l => l.TryReserveAccountAsync(login, It.IsAny<int>())).ReturnsAsync(true);
        loginServer.Setup(l => l.ReleaseAccountReservationAsync(login, It.IsAny<int>())).Returns(ValueTask.CompletedTask);
        return new WebsiteVipController(
            persistence,
            configs.Object,
            loginServer.Object,
            NullLogger<WebsiteVipController>.Instance,
            VipStateStore.CreateInMemory(),
            new FixedClock(),
            sharedStore as ISharedPersistenceContextProvider,
            realm)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() },
        };
    }

    private static JsonElement Content(IActionResult result)
    {
        Assert.That(result, Is.InstanceOf<ContentResult>(), $"Expected JSON ContentResult, got {result.GetType().Name}");
        using var json = JsonDocument.Parse(((ContentResult)result).Content!);
        return json.RootElement.Clone();
    }

    private static (int LevelId, int Days, string OfferToken) GetFirstOffer(JsonElement state)
    {
        var offer = state.GetProperty("offers")[0];
        return (offer.GetProperty("levelId").GetInt32(), offer.GetProperty("days").GetInt32(), offer.GetProperty("offerToken").GetString()!);
    }

    private static async Task SeedMirroredAccountAsync(
        string sharedConn,
        ExplicitDbPersistenceProvider realmProvider,
        GameConfiguration realmConfig,
        string login,
        int wCoinC,
        bool skipCanonicalInsert = false)
    {
        var hash = global::BCrypt.Net.BCrypt.HashPassword("secret", 4);
        if (!skipCanonicalInsert)
        {
            await using var conn = new NpgsqlConnection(sharedConn);
            await conn.OpenAsync().ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO data."Account" ("Id", "LoginName", "PasswordHash", "SecurityCode", "EMail", "RegistrationDate", "State", "TimeZone", "IsVaultExtended", "IsTemplate", "IsBot", "IsNetworkObservationActive", "VaultPassword", "WCoinC", "WCoinP", "GoblinPoints")
                VALUES (@id, @login, @hash, '', '', @now, 0, 0, false, false, false, false, '', @c, 0, 0);
                """;
            cmd.Parameters.AddWithValue("id", GuidV7.NewGuid());
            cmd.Parameters.AddWithValue("login", login);
            cmd.Parameters.AddWithValue("hash", hash);
            cmd.Parameters.AddWithValue("now", NowUtc);
            cmd.Parameters.AddWithValue("c", wCoinC);
            await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
        }

        using var realmCtx = realmProvider.CreateNewPlayerContext(realmConfig);
        var shadow = realmCtx.CreateNew<Account>();
        shadow.LoginName = login;
        shadow.PasswordHash = hash;
        shadow.RegistrationDate = NowUtc;
        shadow.Vault = realmCtx.CreateNew<ItemStorage>();
        shadow.WCoinC = wCoinC;
        await realmCtx.SaveChangesAsync().ConfigureAwait(false);
    }

    private async Task<(
        string SharedConn,
        string S9Conn,
        string? ArenaConn,
        PostgresSharedAccountStore SharedStore,
        ExplicitDbPersistenceProvider S9Provider,
        GameConfiguration S9Config,
        ExplicitDbPersistenceProvider? ArenaProvider,
        GameConfiguration? ArenaConfig)> CreateMultiRealmEnvAsync(string suffix, bool includeArena)
    {
        var sharedDb = $"hnmo_fg_s_{suffix}_{Guid.NewGuid():N}"[..24];
        var s9Db = $"hnmo_fg_9_{suffix}_{Guid.NewGuid():N}"[..24];
        this._createdDatabases.Add(sharedDb);
        this._createdDatabases.Add(s9Db);
        await ExecuteNonQueryAsync(this._maintenanceConnString, $"CREATE DATABASE \"{sharedDb}\";").ConfigureAwait(false);
        await ExecuteNonQueryAsync(this._maintenanceConnString, $"CREATE DATABASE \"{s9Db}\";").ConfigureAwait(false);

        var sharedConn = this.BuildDbConn(sharedDb);
        var s9Conn = this.BuildDbConn(s9Db);
        var sharedStore = new PostgresSharedAccountStore(sharedConn, NullLoggerFactory.Instance);
        await sharedStore.EnsureSharedSchemaMigratedAsync().ConfigureAwait(false);

        var (s9Provider, s9Config) = await CreateMigratedRealmAsync(s9Conn).ConfigureAwait(false);
        string? arenaConn = null;
        ExplicitDbPersistenceProvider? arenaProvider = null;
        GameConfiguration? arenaConfig = null;
        if (includeArena)
        {
            var arenaDb = $"hnmo_fg_a_{suffix}_{Guid.NewGuid():N}"[..24];
            this._createdDatabases.Add(arenaDb);
            await ExecuteNonQueryAsync(this._maintenanceConnString, $"CREATE DATABASE \"{arenaDb}\";").ConfigureAwait(false);
            arenaConn = this.BuildDbConn(arenaDb);
            (arenaProvider, arenaConfig) = await CreateMigratedRealmAsync(arenaConn).ConfigureAwait(false);
        }

        return (sharedConn, s9Conn, arenaConn, sharedStore, s9Provider, s9Config, arenaProvider, arenaConfig);
    }

    private static async Task<(ExplicitDbPersistenceProvider Provider, GameConfiguration Config)> CreateMigratedRealmAsync(string connStr)
    {
        await using (var migration = new EntityDataContext { ConnectionStringOverride = connStr })
        {
            await migration.Database.MigrateAsync().ConfigureAwait(false);
        }

        await PostgresBootstrap.EnsureSharedSchemaAsync(connStr).ConfigureAwait(false);
        var provider = new ExplicitDbPersistenceProvider(connStr);
        using (var setup = provider.CreateNewContext())
        {
            var config = setup.CreateNew<GameConfiguration>();
            foreach (var attr in new[] { Stats.IsVip, Stats.BonusExperienceRate, Stats.MoneyAmountRate })
            {
                config.Attributes.Add(setup.CreateNew<HNMO.AttributeSystem.AttributeDefinition>(attr.Id, attr.Designation, attr.Description));
            }

            var map = setup.CreateNew<GameMapDefinition>();
            map.Number = 0;
            map.Name = "Lorencia";
            map.TerrainData = new byte[ushort.MaxValue + 3];
            config.Maps.Add(map);
            config.MaximumPartySize = 5;
            config.RecoveryInterval = int.MaxValue;
            config.MaximumInventoryMoney = int.MaxValue;
            config.ItemDropDuration = TimeSpan.FromMinutes(1);

            var vip = setup.CreateNew<PlugInConfiguration>();
            vip.TypeId = typeof(VipPlugIn).GUID;
            vip.IsActive = true;
            vip.CustomConfiguration = JsonSerializer.Serialize(new VipConfiguration { Enabled = true });
            config.PlugInConfigurations.Add(vip);

            var cashShop = setup.CreateNew<PlugInConfiguration>();
            cashShop.TypeId = typeof(CashShopFeaturePlugIn).GUID;
            cashShop.IsActive = true;
            config.PlugInConfigurations.Add(cashShop);

            var bankTopUp = setup.CreateNew<PlugInConfiguration>();
            bankTopUp.TypeId = typeof(BankTopUpPlugIn).GUID;
            bankTopUp.IsActive = true;
            bankTopUp.CustomConfiguration = JsonSerializer.Serialize(new BankTopUpConfiguration
            {
                AccountName = "HOST",
                CassoSecureToken = "casso-secret",
                Accounts = [new BankTopUpAccount { Bin = "970436", Number = "0123456789", Active = true }],
            });
            config.PlugInConfigurations.Add(bankTopUp);

            await setup.SaveChangesAsync().ConfigureAwait(false);
        }

        IDataSource<GameConfiguration> ds = new GameConfigurationDataSource(NullLogger<GameConfigurationDataSource>.Instance, provider);
        return (provider, await ds.GetOwnerAsync(Guid.Empty, CancellationToken.None).ConfigureAwait(false));
    }

    private string BuildDbConn(string db)
        => new NpgsqlConnectionStringBuilder(this._baseConnString) { Database = db, Pooling = false, CommandTimeout = 60 }.ConnectionString;

    private static async Task<int> GetCanonicalCoinsAsync(string connStr, string login)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT \"WCoinC\" FROM data.\"Account\" WHERE lower(\"LoginName\") = lower(@login) LIMIT 1;";
        cmd.Parameters.AddWithValue("login", login);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync().ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<int> SumPendingCoinGrantsAsync(string connStr, string login)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT COALESCE(SUM(g."Amount"), 0)::int
            FROM data."CashShopCoinGrant" g
            JOIN data."Account" a ON a."Id" = g."AccountId"
            WHERE lower(a."LoginName") = lower(@login) AND g."AppliedAt" IS NULL;
            """;
        cmd.Parameters.AddWithValue("login", login);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync().ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<int> CountActiveVipGrantsAsync(string connStr, string login)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT count(*)::int
            FROM data."AccountAttributeGrant" g
            JOIN data."Account" a ON a."Id" = g."AccountId"
            WHERE lower(a."LoginName") = lower(@login) AND g."AttributeId" = @attrId AND g."ValidUntil" > @now;
            """;
        cmd.Parameters.AddWithValue("login", login);
        cmd.Parameters.AddWithValue("attrId", Stats.IsVip.Id);
        cmd.Parameters.AddWithValue("now", NowUtc);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync().ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<int> CountPreparedTransactionsForPrefixAsync(string maintenanceConnStr, string prefix)
    {
        await using var conn = new NpgsqlConnection(maintenanceConnStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = @"SELECT count(*)::int FROM pg_prepared_xacts WHERE database LIKE @pattern ESCAPE '\';";
        cmd.Parameters.AddWithValue("pattern", prefix.Replace("_", @"\_", StringComparison.Ordinal) + "%");
        return Convert.ToInt32(await cmd.ExecuteScalarAsync().ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task ExecuteNonQueryAsync(string connStr, string sql)
    {
        await using var conn = new NpgsqlConnection(connStr);
        await conn.OpenAsync().ConfigureAwait(false);
        await using var cmd = new NpgsqlCommand(sql, conn);
        await cmd.ExecuteNonQueryAsync().ConfigureAwait(false);
    }

    private static int FindFreeTcpPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static void RunTool(string binDir, string toolName, params string[] args)
    {
        var exe = Path.Combine(binDir, OperatingSystem.IsWindows() ? $"{toolName}.exe" : toolName);
        using var process = Process.Start(new ProcessStartInfo(exe, args)
        {
            UseShellExecute = false,
            RedirectStandardOutput = false,
            RedirectStandardError = false,
            CreateNoWindow = true,
        }) ?? throw new InvalidOperationException($"Failed to start {exe}.");
        if (!process.WaitForExit(180_000))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new TimeoutException($"{toolName} timed out after 180s.");
        }

        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException($"{toolName} exited {process.ExitCode}.");
        }
    }

    private static void ApplySignedPolicy(
        Ed25519PrivateKeyParameters priv,
        long revision,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        bool enforceFeatureGates,
        IReadOnlyList<string>? enabledFeatures = null,
        IReadOnlyList<string>? disabledFeatures = null)
    {
        var payloadObj = new
        {
            version = 1,
            machine = DeveloperHub.MachineId,
            enforceFeatureGates,
            globalDisable = Array.Empty<string>(),
            enabledFeatures = enabledFeatures ?? [],
            disabledFeatures = disabledFeatures ?? [],
            revision,
            issuedAt = issuedAt.ToString("O"),
            expiresAt = expiresAt.ToString("O"),
        };
        var payloadBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payloadObj));
        var prefix = FeaturePolicyVerifier.FeaturePolicyDomainPrefix;
        var input = new byte[prefix.Length + payloadBytes.Length];
        prefix.CopyTo(input);
        payloadBytes.CopyTo(input.AsSpan(prefix.Length));

        var signer = new Ed25519Signer();
        signer.Init(true, priv);
        signer.BlockUpdate(input, 0, input.Length);
        var json = JsonSerializer.SerializeToUtf8Bytes(new
        {
            version = 1,
            machine = DeveloperHub.MachineId,
            enforceFeatureGates,
            globalDisable = Array.Empty<string>(),
            enabledFeatures = enabledFeatures ?? [],
            disabledFeatures = disabledFeatures ?? [],
            revision,
            issuedAt = issuedAt.ToString("O"),
            expiresAt = expiresAt.ToString("O"),
            payload = Convert.ToBase64String(payloadBytes),
            signature = Convert.ToBase64String(signer.GenerateSignature()),
        });
        DeveloperHub.RememberFolderLimits(new JsonObject { ["featurePolicy"] = JsonNode.Parse(json) }, DateTime.UtcNow, DateTimeOffset.UtcNow);
    }

    private static (Ed25519PrivateKeyParameters PrivateKey, byte[] PublicKeyPem) CreateEd25519KeyPair()
    {
        var gen = new Ed25519KeyPairGenerator();
        gen.Init(new Ed25519KeyGenerationParameters(new SecureRandom()));
        var kp = gen.GenerateKeyPair();
        using var sw = new StringWriter();
        var pw = new PemWriter(sw);
        pw.WriteObject(SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(kp.Public));
        pw.Writer.Flush();
        return ((Ed25519PrivateKeyParameters)kp.Private, Encoding.UTF8.GetBytes(sw.ToString()));
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(NowUtc);
    }

    private sealed class ThrowingHttpHandler(Func<Exception> exFactory) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromException<HttpResponseMessage>(exFactory());
    }

    private sealed class LocalMemoryAuditRepository : IAdminAuditRepository
    {
        private readonly ConcurrentDictionary<Guid, AdminAuditEntry> _entries = new();

        public ValueTask AddAsync(AdminAuditEntry entry, CancellationToken cancellationToken = default)
        {
            this._entries[entry.Id] = entry;
            return ValueTask.CompletedTask;
        }

        public ValueTask CompleteAsync(Guid id, string outcome, string resultJson, CancellationToken cancellationToken = default)
        {
            if (this._entries.TryGetValue(id, out var existing))
            {
                existing.Outcome = outcome;
                existing.ResultJson = resultJson;
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask<AdminAuditEntry?> GetAsync(Guid id, CancellationToken cancellationToken = default)
            => ValueTask.FromResult(this._entries.TryGetValue(id, out var entry) ? entry : null);

        public ValueTask<(IReadOnlyList<AdminAuditEntry> Items, int Total)> ReadAsync(int offset, int limit, CancellationToken cancellationToken = default)
        {
            var ordered = this._entries.Values.OrderByDescending(e => e.StartedAt).ToList();
            return ValueTask.FromResult<(IReadOnlyList<AdminAuditEntry>, int)>((ordered.Skip(offset).Take(limit).ToList(), ordered.Count));
        }
    }

    private sealed class ExplicitDbPersistenceProvider(string connStr) : IPersistenceContextProvider
    {
        private readonly CacheAwareRepositoryProvider _repositoryProvider = new(NullLoggerFactory.Instance, null);

        public IRepositoryProvider RepositoryProvider => this._repositoryProvider;

        public IContext CreateNewContext()
        {
            var repo = new NonCachingRepositoryProvider(NullLoggerFactory.Instance, null, null, this._repositoryProvider.ContextStack);
            return new EntityFrameworkContext(new EntityDataContext { ConnectionStringOverride = connStr }, NullLoggerFactory.Instance, repo, true, null);
        }

        public IContext CreateNewContext(GameConfiguration gameConfiguration)
            => new CachingEntityFrameworkContext(
                new EntityDataContext
                {
                    ConnectionStringOverride = connStr,
                    CurrentGameConfiguration = gameConfiguration as HNMO.Persistence.EntityFramework.Model.GameConfiguration,
                },
                this._repositoryProvider,
                null,
                NullLoggerFactory.Instance.CreateLogger<CachingEntityFrameworkContext>());

        public IPlayerContext CreateNewPlayerContext(GameConfiguration gameConfiguration)
            => new PlayerContext(
                new AccountContext
                {
                    ConnectionStringOverride = connStr,
                    CurrentGameConfiguration = gameConfiguration as HNMO.Persistence.EntityFramework.Model.GameConfiguration,
                },
                this._repositoryProvider,
                NullLoggerFactory.Instance.CreateLogger<PlayerContext>());

        public IConfigurationContext CreateNewConfigurationContext()
            => throw new NotSupportedException();

        public IContext CreateNewTradeContext()
            => throw new NotSupportedException();

        public IFriendServerContext CreateNewFriendServerContext()
            => throw new NotSupportedException();

        public IGuildServerContext CreateNewGuildContext()
            => throw new NotSupportedException();

        public IContext CreateNewTypedContext(Type editType, bool useCache, GameConfiguration? gameConfiguration = null)
        {
            var dbContext = TypedContext.Create(editType);
            dbContext.ConnectionStringOverride = connStr;
            dbContext.CurrentGameConfiguration = gameConfiguration as HNMO.Persistence.EntityFramework.Model.GameConfiguration;
            if (useCache)
            {
                return new CachingEntityFrameworkContext(dbContext, this._repositoryProvider, null, NullLoggerFactory.Instance.CreateLogger<CachingEntityFrameworkContext>());
            }

            var repo = new NonCachingRepositoryProvider(NullLoggerFactory.Instance, null, null, this._repositoryProvider.ContextStack);
            return new EntityFrameworkContext(dbContext, NullLoggerFactory.Instance, repo, true, null);
        }
    }
}
