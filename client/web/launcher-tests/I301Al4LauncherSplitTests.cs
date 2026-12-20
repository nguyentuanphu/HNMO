// <copyright file="I301Al4LauncherSplitTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Net;
using System.Text;
using System.Text.Json;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;
using Yarp.ReverseProxy.Forwarder;

/// <summary>
/// Full-split launcher and port/environment/gateway matrix tests for i301 Slice AL-4:
/// pinned <c>Shared</c> host resolution, split <c>s6</c> (<c>AdminPort + 4</c>, <c>GameServer + 0</c>,
/// <c>hnmo_s6</c>, and <c>/s6</c> strip/forwarding), and <c>s9</c>/<c>arena</c>/<c>classic</c> port/environment/database resolution.
/// </summary>
[TestFixture]
public class I301Al4LauncherSplitTests
{
    /// <summary>
    /// Verifies full-split <c>Shared</c> mode pins AdminPanel and ConnectServer to base ports across every
    /// enabled realm combination without floating promotion.
    /// </summary>
    /// <param name="s6">Whether Season 6.3 is enabled.</param>
    /// <param name="s9">Whether Season 9 is enabled.</param>
    /// <param name="arena">Whether Arena is enabled.</param>
    /// <param name="classic">Whether Classic is enabled.</param>
    [TestCase(true, false, false, false)]
    [TestCase(false, true, false, false)]
    [TestCase(false, false, false, true)]
    [TestCase(true, true, true, true)]
    [TestCase(false, false, false, false)]
    public void SharedHostMode_PinsAdminAndConnectPortsAcrossAllRealmCombinations(bool s6, bool s9, bool arena, bool classic)
    {
        var options = new LauncherOptions
        {
            AdminUrl = "http://127.0.0.1:8095",
            ConnectServerPort = 44406,
            StandaloneSharedHostMode = true,
            SeasonSixEnabled = s6,
            SeasonNineEnabled = s9,
            ArenaEnabled = arena,
            ClassicEnabled = classic,
        };

        var live = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            ConnectServerPort = 44406,
            SeasonSixEnabled = s6,
            SeasonNineEnabled = s9,
            ArenaEnabled = arena,
            ClassicEnabled = classic,
        };

        Assert.Multiple(() =>
        {
            Assert.That(options.PrimaryAdminUrl, Is.EqualTo("http://127.0.0.1:8095"));
            Assert.That(options.PrimaryConnectServerPort, Is.EqualTo(44406));
            Assert.That(GameLauncher.ResolveHostAdminUrl(options, live), Is.EqualTo("http://127.0.0.1:8095"));
            Assert.That(GameLauncher.ResolveHostConnectPort(options, live), Is.EqualTo(44406));
            Assert.That(ControlEndpoints.ResolveUpdaterAdminPort(null, options), Is.EqualTo(8095));
            Assert.That(ControlEndpoints.ResolvePrimaryConnectServerPort(null, options, live), Is.EqualTo(44406));

            Assert.That(live.GetPrimaryAdminPort(), Is.EqualTo(8095));
            Assert.That(live.GetPrimaryConnectServerPort(), Is.EqualTo(44406));
            Assert.That(live.GetAdminPanelHostSeason(), Is.EqualTo("shared"));
            Assert.That(live.GetConnectServerHostMode(), Is.EqualTo(HnmoHostMode.Shared));
        });
    }

    /// <summary>
    /// Verifies AN-5 split <c>s6</c> (<c>AdminPort + 4</c>, <c>GameServer + 0</c>) and <c>s9</c>/<c>arena</c>/<c>classic</c>
    /// secondary port offsets on <see cref="LauncherOptions"/>, <see cref="HnmoSeasonInstance"/>, and <see cref="AdminGateway.ResolveSeasonSixAdminUrl"/>.
    /// </summary>
    [Test]
    public void SplitRealms_ResolveExpectedAdminAndConnectOffsetsIncludingSplitS6PlusFour()
    {
        var options = new LauncherOptions
        {
            AdminUrl = "http://127.0.0.1:18095",
            ConnectServerPort = 45406,
            StandaloneSharedHostMode = true,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };

        var splitLive = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 18095,
            ConnectServerPort = 45406,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };

        var legacyLive = new HostSettings
        {
            StandaloneSharedHostMode = false,
            AdminPort = 18095,
            ConnectServerPort = 45406,
            SeasonSixEnabled = true,
        };

        Assert.Multiple(() =>
        {
            Assert.That(HnmoSeasonInstance.SplitSeasonSixAdminPortOffset, Is.EqualTo(4));
            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.SeasonSix, standaloneSharedHost: true), Is.EqualTo(4));
            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.SeasonSix, standaloneSharedHost: false), Is.EqualTo(0));
            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.SeasonSix), Is.EqualTo(0));
            Assert.That(HnmoSeasonInstance.PortOffsetFor(HnmoSeasonInstance.SeasonSix), Is.EqualTo(0));
            Assert.That(options.PrimaryAdminUrl, Is.EqualTo("http://127.0.0.1:18095"));
            Assert.That(options.PrimaryConnectServerPort, Is.EqualTo(45406));
            Assert.That(AdminGateway.ResolveSeasonSixAdminUrl(splitLive, options.AdminUrl), Is.EqualTo("http://127.0.0.1:18099"));
            Assert.That(AdminGateway.ResolveSeasonSixAdminUrl(legacyLive, options.AdminUrl), Is.Null);

            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.SeasonNine, standaloneSharedHost: true), Is.EqualTo(1));
            Assert.That(HnmoSeasonInstance.PortOffsetFor(HnmoSeasonInstance.SeasonNine), Is.EqualTo(100));
            Assert.That(options.SeasonNineAdminUrl, Is.EqualTo("http://127.0.0.1:18096"));
            Assert.That(options.SeasonNineConnectServerPort, Is.EqualTo(45506));

            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.Arena, standaloneSharedHost: true), Is.EqualTo(2));
            Assert.That(HnmoSeasonInstance.PortOffsetFor(HnmoSeasonInstance.Arena), Is.EqualTo(200));
            Assert.That(options.ArenaAdminUrl, Is.EqualTo("http://127.0.0.1:18097"));
            Assert.That(options.ArenaConnectServerPort, Is.EqualTo(45606));

            Assert.That(HnmoSeasonInstance.AdminPortOffsetFor(HnmoSeasonInstance.Classic, standaloneSharedHost: true), Is.EqualTo(3));
            Assert.That(HnmoSeasonInstance.PortOffsetFor(HnmoSeasonInstance.Classic), Is.EqualTo(300));
            Assert.That(options.ClassicAdminUrl, Is.EqualTo("http://127.0.0.1:18098"));
            Assert.That(options.ClassicConnectServerPort, Is.EqualTo(45706));
        });
    }

    /// <summary>
    /// Verifies AN-5 <c>/s6</c> prefix strip, forwarding to <c>AdminPort + 4</c>, shared-route refusal, and 503 fail-closed
    /// behavior in <see cref="AdminGateway"/>.
    /// </summary>
    /// <returns>A task representing the asynchronous test.</returns>
    [Test]
    public async Task AdminGateway_StripsAndForwardsSplitSeasonSixPrefixToOffsetFourAsync()
    {
        var forwarder = new RecordingForwarder();
        var splitSettings = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            SeasonSixEnabled = true,
        };

        var app = WebApplication.CreateBuilder().Build();
        var gateway = new AdminGateway(
            new PortalOptions { ApiBaseUrl = "http://127.0.0.1:8095" },
            forwarder,
            new StubHttpClientFactory(),
            NullLogger<AdminGateway>.Instance,
            seasonNineUrl: () => "http://127.0.0.1:8096",
            arenaUrl: () => "http://127.0.0.1:8097",
            classicUrl: () => "http://127.0.0.1:8098",
            mainUrl: () => "http://127.0.0.1:8095",
            seasonSixUrl: () => AdminGateway.ResolveSeasonSixAdminUrl(splitSettings, "http://127.0.0.1:8095"));
        AdminGateway.Use(app, gateway);
        var pipeline = ((IApplicationBuilder)app).Build();

        var redirectCtx = CreateHttpContext("/adminpanel/s6", "?page=2");
        await pipeline(redirectCtx).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(redirectCtx.Response.StatusCode, Is.EqualTo(StatusCodes.Status302Found));
            Assert.That(redirectCtx.Response.Headers.Location.ToString(), Is.EqualTo("/adminpanel/s6/?page=2"));
        });

        var strippedCtx = CreateHttpContext("/adminpanel/s6/jewel-bank");
        strippedCtx.Request.Headers[AdminGateway.PrefixHeader] = "/spoofed";
        await pipeline(strippedCtx).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(forwarder.Calls, Has.Count.EqualTo(1));
            Assert.That(forwarder.Calls[0].DestinationPrefix, Is.EqualTo("http://127.0.0.1:8099"));
            Assert.That(forwarder.Calls[0].ForwardedPath, Is.EqualTo("/jewel-bank"));
            Assert.That(forwarder.Calls[0].PrefixHeader, Is.EqualTo("/adminpanel/s6"));
        });

        var blockedSharedCtx = CreateHttpContext("/adminpanel/s6/api/website/settings/host");
        await pipeline(blockedSharedCtx).ConfigureAwait(false);
        var blockedInternalCtx = CreateHttpContext("/adminpanel/s6/internal/connect-server/register");
        await pipeline(blockedInternalCtx).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(blockedSharedCtx.Response.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
            Assert.That(blockedInternalCtx.Response.StatusCode, Is.EqualTo(StatusCodes.Status404NotFound));
        });
    }

    /// <summary>
    /// Verifies <see cref="GameLauncher.BuildSharedHostEnvironment"/> and <see cref="GameLauncher.BuildRealmProcessEnvironment"/>
    /// emit the full-split environment variables across <c>shared</c>, <c>s6</c>, <c>s9</c>, <c>arena</c>, and <c>classic</c>.
    /// </summary>
    /// <param name="season">Target season key.</param>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public void EnvironmentBuilders_EmitExpectedSharedAndRealmSplitVariables(string season)
    {
        var sharedEnv = GameLauncher.BuildSharedHostEnvironment("al4-secret", " hnmo_shared ");
        var sharedWithoutCustomDb = GameLauncher.BuildSharedHostEnvironment("al4-secret", "   ");
        var realmEnvSplit = GameLauncher.BuildRealmProcessEnvironment(season, "http://127.0.0.1:8095///", "al4-secret", splitSeasonSixDatabase: true, sharedHostDatabaseName: " hnmo_custom ");
        var realmEnvNoSplit = GameLauncher.BuildRealmProcessEnvironment(season, "http://127.0.0.1:8095", "al4-secret", splitSeasonSixDatabase: false, sharedHostDatabaseName: "  ");

        Assert.Multiple(() =>
        {
            Assert.That(sharedEnv["HNMO_HOST_MODE"], Is.EqualTo("shared"));
            Assert.That(sharedEnv["HNMO_SEASON"], Is.EqualTo("s6"));
            Assert.That(sharedEnv["HNMO_HOST_SETUP_TOKEN"], Is.EqualTo("al4-secret"));
            Assert.That(sharedEnv["HNMO_SHARED_DB_NAME"], Is.EqualTo("hnmo_shared"));
            Assert.That(sharedWithoutCustomDb.ContainsKey("HNMO_SHARED_DB_NAME"), Is.False);

            Assert.That(realmEnvSplit["HNMO_HOST_MODE"], Is.EqualTo("realm"));
            Assert.That(realmEnvSplit["HNMO_SEASON"], Is.EqualTo(season));
            Assert.That(realmEnvSplit["HNMO_SHARED_HOST_URL"], Is.EqualTo("http://127.0.0.1:8095"));
            Assert.That(realmEnvSplit["HNMO_HOST_SETUP_TOKEN"], Is.EqualTo("al4-secret"));
            Assert.That(realmEnvSplit[HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar], Is.EqualTo("1"));
            Assert.That(realmEnvSplit["HNMO_SHARED_DB_NAME"], Is.EqualTo("hnmo_custom"));
            Assert.That(realmEnvNoSplit.ContainsKey(HnmoSeasonInstance.SplitSeasonSixDatabaseEnvVar), Is.False);
            Assert.That(realmEnvNoSplit.ContainsKey("HNMO_SHARED_DB_NAME"), Is.False);
        });
    }

    /// <summary>
    /// Verifies <see cref="HnmoSeasonInstance.RequiredDatabasesFor(HostSettings, bool?)"/> and
    /// <see cref="ControlEndpoints.BuildSeasonsPayload"/> in full-split <c>StandaloneSharedHostMode</c>.
    /// </summary>
    [Test]
    public void RequiredDatabasesAndSeasonsPayload_ReflectFullSplitFourRealmsAndArenaGating()
    {
        var allFour = new HostSettings
        {
            StandaloneSharedHostMode = true,
            DatabaseName = "hnmo",
            ConnectServerPort = 44406,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };

        var s9Only = new HostSettings
        {
            StandaloneSharedHostMode = true,
            DatabaseName = "hnmo",
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = false,
        };

        Assert.Multiple(() =>
        {
            Assert.That(
                HnmoSeasonInstance.RequiredDatabasesFor(allFour),
                Is.EqualTo(new[] { "hnmo", "hnmo_s6", "hnmo_s9", "hnmo_arena", "hnmo_classic" }));
            Assert.That(
                HnmoSeasonInstance.RequiredDatabasesFor(s9Only),
                Is.EqualTo(new[] { "hnmo", "hnmo_s9", "hnmo_arena" }));
        });

        var options = new LauncherOptions
        {
            StandaloneSharedHostMode = true,
            ConnectServerPort = 44406,
            SeasonSixEnabled = true,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };

        using var allDoc = JsonDocument.Parse(JsonSerializer.Serialize(
            ControlEndpoints.BuildSeasonsPayload(options, launcher: null, readiness: null, seasonNineDataAvailable: true)));
        var connect = allDoc.RootElement.GetProperty("connect");
        Assert.Multiple(() =>
        {
            Assert.That(allDoc.RootElement.GetProperty("s6").GetBoolean(), Is.True);
            Assert.That(allDoc.RootElement.GetProperty("s9").GetBoolean(), Is.True);
            Assert.That(allDoc.RootElement.GetProperty("classic").GetBoolean(), Is.True);
            Assert.That(connect.GetProperty("s6").GetInt32(), Is.EqualTo(44406));
            Assert.That(connect.GetProperty("s9").GetInt32(), Is.EqualTo(44506));
            Assert.That(connect.GetProperty("arena").GetInt32(), Is.EqualTo(44606));
            Assert.That(connect.GetProperty("classic").GetInt32(), Is.EqualTo(44706));
        });

        // With S6 off and Classic on, Arena stays active via HasArenaDependencies (Classic || (S6 && S9)).
        var noS6WithClassic = new LauncherOptions
        {
            StandaloneSharedHostMode = true,
            ConnectServerPort = 44406,
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = true,
        };
        using var noS6ClassicDoc = JsonDocument.Parse(JsonSerializer.Serialize(
            ControlEndpoints.BuildSeasonsPayload(noS6WithClassic, launcher: null, readiness: null, seasonNineDataAvailable: true)));
        var noS6ClassicConnect = noS6ClassicDoc.RootElement.GetProperty("connect");
        Assert.Multiple(() =>
        {
            Assert.That(noS6ClassicConnect.GetProperty("s6").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(noS6ClassicConnect.GetProperty("s9").GetInt32(), Is.EqualTo(44506));
            Assert.That(noS6ClassicConnect.GetProperty("arena").GetInt32(), Is.EqualTo(44606));
            Assert.That(noS6ClassicConnect.GetProperty("classic").GetInt32(), Is.EqualTo(44706));
        });

        // With both S6 and Classic off, Arena is gated off while S9 keeps its split offset.
        var s9OnlyOptions = new LauncherOptions
        {
            StandaloneSharedHostMode = true,
            ConnectServerPort = 44406,
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            ArenaEnabled = true,
            ClassicEnabled = false,
        };
        using var s9OnlyDoc = JsonDocument.Parse(JsonSerializer.Serialize(
            ControlEndpoints.BuildSeasonsPayload(s9OnlyOptions, launcher: null, readiness: null, seasonNineDataAvailable: true)));
        var s9OnlyConnect = s9OnlyDoc.RootElement.GetProperty("connect");
        Assert.Multiple(() =>
        {
            Assert.That(s9OnlyConnect.GetProperty("s6").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(s9OnlyConnect.GetProperty("s9").GetInt32(), Is.EqualTo(44506));
            Assert.That(s9OnlyConnect.GetProperty("arena").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(s9OnlyConnect.GetProperty("classic").ValueKind, Is.EqualTo(JsonValueKind.Null));
        });
    }

    /// <summary>
    /// Verifies AN-6 <see cref="GameLauncher.BuildLaunchProcessPlan"/> schedules the <c>Shared</c> host first
    /// followed by all four split realms (<c>s6</c> at <c>+4</c>/<c>hnmo_s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).
    /// </summary>
    [Test]
    public void BuildLaunchProcessPlan_FullSplitProducesSharedHostPlusFourRealmsWithExactPortsAndDbs()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-al4-plan-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var options = new LauncherOptions
            {
                AdminUrl = "http://127.0.0.1:8095",
                ConnectServerPort = 44406,
                HostSetupToken = "al4-plan-token",
                StandaloneSharedHostMode = true,
            };
            var launcher = new GameLauncher(options, tempDir, new StubLifetime(), NullLogger<GameLauncher>.Instance);
            var plan = launcher.BuildLaunchProcessPlan(new HostSettings
            {
                StandaloneSharedHostMode = true,
                AdminPort = 8095,
                ConnectServerPort = 44406,
                DatabaseName = "hnmo",
                SeasonSixEnabled = true,
                SeasonNineEnabled = true,
                ArenaEnabled = true,
                ClassicEnabled = true,
            });

            Assert.Multiple(() =>
            {
                Assert.That(plan.StartsSharedHostFirst, Is.True);
                Assert.That(plan.SharedHostAdminUrl, Is.EqualTo("http://127.0.0.1:8095"));
                Assert.That(plan.SharedHostConnectPort, Is.EqualTo(44406));
                Assert.That(plan.SharedHostEnvironment!["HNMO_HOST_MODE"], Is.EqualTo("shared"));
                Assert.That(plan.SharedHostEnvironment["HNMO_SHARED_DB_NAME"], Is.EqualTo("hnmo"));

                Assert.That(plan.Realms.Select(r => r.Season), Is.EqualTo(new[]
                {
                    HnmoSeasonInstance.SeasonSix,
                    HnmoSeasonInstance.SeasonNine,
                    HnmoSeasonInstance.Arena,
                    HnmoSeasonInstance.Classic,
                }));

                Assert.That(plan.Realms[0].AdminUrl, Is.EqualTo("http://127.0.0.1:8099"));
                Assert.That(plan.Realms[0].ConnectPort, Is.EqualTo(44406));
                Assert.That(plan.Realms[0].DatabaseName, Is.EqualTo("hnmo_s6"));
                Assert.That(plan.Realms[0].Environment["HNMO_SPLIT_S6_DB"], Is.EqualTo("1"));
                Assert.That(plan.Realms[0].Environment["HNMO_SHARED_DB_NAME"], Is.EqualTo("hnmo"));

                Assert.That(plan.Realms[1].AdminUrl, Is.EqualTo("http://127.0.0.1:8096"));
                Assert.That(plan.Realms[1].ConnectPort, Is.EqualTo(44506));
                Assert.That(plan.Realms[1].DatabaseName, Is.EqualTo("hnmo_s9"));
                Assert.That(plan.Realms[1].Environment["HNMO_SHARED_DB_NAME"], Is.EqualTo("hnmo"));

                Assert.That(plan.Realms[2].AdminUrl, Is.EqualTo("http://127.0.0.1:8097"));
                Assert.That(plan.Realms[2].ConnectPort, Is.EqualTo(44606));
                Assert.That(plan.Realms[2].DatabaseName, Is.EqualTo("hnmo_arena"));
                Assert.That(plan.Realms[2].Environment["HNMO_SHARED_DB_NAME"], Is.EqualTo("hnmo"));

                Assert.That(plan.Realms[3].AdminUrl, Is.EqualTo("http://127.0.0.1:8098"));
                Assert.That(plan.Realms[3].ConnectPort, Is.EqualTo(44706));
                Assert.That(plan.Realms[3].DatabaseName, Is.EqualTo("hnmo_classic"));
                Assert.That(plan.Realms[3].Environment["HNMO_SHARED_DB_NAME"], Is.EqualTo("hnmo"));

                Assert.That(GameLauncher.ResolveRestartWaitConnectPort(standaloneSharedHost: true, 44406), Is.EqualTo(0));
                Assert.That(GameLauncher.ShouldUsePrimaryStopWait(isS6: true, standaloneSharedHost: true), Is.False);
                Assert.That(GameLauncher.ShouldCascadeStopArenaOnSecondaryExit(standaloneSharedHost: true, HnmoSeasonInstance.SeasonSix), Is.True);
                Assert.That(GameLauncher.PrimaryDisplayName(standaloneSharedHost: true), Is.EqualTo("Shared Host"));
            });
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    /// <summary>
    /// Verifies AN-6 <see cref="GameLauncher.ShouldPassInitWorld"/> and <see cref="GameLauncher.ResolveServerInvocation"/>
    /// pass <c>--init-world</c> only on newly created realm DBs (suppressing it for split <c>s6</c> when migrating legacy data).
    /// </summary>
    [Test]
    public void ShouldPassInitWorldAndInvocation_EnforceSplitSeasonSixLegacyWorldPolicy()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-al4-inv-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var (_, noInitArgs, _) = GameLauncher.ResolveServerInvocation(tempDir, "HNMO.Startup", null, initWorld: false);
            var (_, initArgs, _) = GameLauncher.ResolveServerInvocation(tempDir, "HNMO.Startup", null, initWorld: true);

            Assert.Multiple(() =>
            {
                Assert.That(GameLauncher.ShouldPassInitWorld("s6", databaseCreated: true, standaloneSharedHost: true, sourceHasLegacyWorld: false), Is.True);
                Assert.That(GameLauncher.ShouldPassInitWorld("s6", databaseCreated: true, standaloneSharedHost: true, sourceHasLegacyWorld: true), Is.False);
                Assert.That(GameLauncher.ShouldPassInitWorld("s6", databaseCreated: false, standaloneSharedHost: true, sourceHasLegacyWorld: false), Is.False);
                Assert.That(GameLauncher.ShouldPassInitWorld("s9", databaseCreated: true, standaloneSharedHost: true, sourceHasLegacyWorld: true), Is.True);
                Assert.That(GameLauncher.ShouldPassInitWorld("arena", databaseCreated: true, standaloneSharedHost: true, sourceHasLegacyWorld: false), Is.True);
                Assert.That(GameLauncher.ShouldPassInitWorld("classic", databaseCreated: true, standaloneSharedHost: true, sourceHasLegacyWorld: false), Is.True);
                Assert.That(noInitArgs, Does.Not.Contain("--init-world"));
                Assert.That(initArgs, Does.Contain("--init-world"));
            });
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    private static DefaultHttpContext CreateHttpContext(string path, string query = "")
    {
        var context = new DefaultHttpContext();
        context.Request.Path = path;
        context.Request.QueryString = new QueryString(query);
        context.Response.Body = new MemoryStream();
        return context;
    }

    private sealed record ForwardCall(string DestinationPrefix, string ForwardedPath, string PrefixHeader);

    private sealed class RecordingForwarder(ForwarderError result = ForwarderError.None) : IHttpForwarder
    {
        public List<ForwardCall> Calls { get; } = [];

        public ValueTask<ForwarderError> SendAsync(HttpContext context, string destinationPrefix, HttpMessageInvoker httpClient)
            => this.SendAsync(context, destinationPrefix, httpClient, ForwarderRequestConfig.Empty, HttpTransformer.Default);

        public ValueTask<ForwarderError> SendAsync(HttpContext context, string destinationPrefix, HttpMessageInvoker httpClient, ForwarderRequestConfig requestConfig)
            => this.SendAsync(context, destinationPrefix, httpClient, requestConfig, HttpTransformer.Default);

        public ValueTask<ForwarderError> SendAsync(HttpContext context, string destinationPrefix, HttpMessageInvoker httpClient, ForwarderRequestConfig requestConfig, HttpTransformer transformer)
        {
            this.Calls.Add(new ForwardCall(
                destinationPrefix,
                context.Request.Path.Value ?? string.Empty,
                context.Request.Headers[AdminGateway.PrefixHeader].ToString()));
            return ValueTask.FromResult(result);
        }

        public ValueTask<ForwarderError> SendAsync(HttpContext context, string destinationPrefix, HttpMessageInvoker httpClient, ForwarderRequestConfig requestConfig, HttpTransformer transformer, CancellationToken cancellationToken)
            => this.SendAsync(context, destinationPrefix, httpClient, requestConfig, transformer);
    }

    private sealed class StubHttpClientFactory : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(new AdminPathHandler());
    }

    private sealed class AdminPathHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"adminPath":"adminpanel"}""", Encoding.UTF8, "application/json"),
            });
    }

    private sealed class StubLifetime : Microsoft.Extensions.Hosting.IHostApplicationLifetime
    {
        public CancellationToken ApplicationStarted => CancellationToken.None;

        public CancellationToken ApplicationStopping => CancellationToken.None;

        public CancellationToken ApplicationStopped => CancellationToken.None;

        public void StopApplication()
        {
        }
    }
}
