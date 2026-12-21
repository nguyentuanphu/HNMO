using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Threading.RateLimiting;
using HNMO.Integrity;
using HNMO.Interfaces;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NUnit.Framework;

/// <summary>
/// Failing-first tests for Bridge brand endpoints (<c>/website/brand-logo</c> headers, shared
/// <c>HostSettings.Brand</c> read in <c>/game-name.json</c>, <c>/website/settings</c>,
/// <c>/api/control/host-window/summary</c>, and Setup Wizard brand persistence).
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class BrandBridgeTests
{
    private static readonly string Secret = string.Concat(Enumerable.Repeat("0123456789abcdef", 4));
    private static readonly string SampleSignInToken = string.Concat("one-time-", "signin-token-", "123");

    [Test]
    public async Task WebsiteBrandLogoAndSummaryUseUnifiedHostBrandAndSecurityHeadersAsync()
    {
        var webRoot = Path.Combine(Path.GetTempPath(), "hnmo-bridge-brand-" + Guid.NewGuid().ToString("N"));
        var saveDir = Path.Combine(webRoot, "save");
        Directory.CreateDirectory(saveDir);
        try
        {
            var settingsPath = Path.Combine(saveDir, "hnmo-settings.json");
            var png = BuildMinimalPng();
            var savedLogoName = HostBrandLogoProcessor.SaveProcessedLogo(settingsPath, "host-logo.png", png);
            var settings = new HostSettings
            {
                WebPort = 8080,
                AdminPort = 8095,
                ConnectServerPort = 44406,
                DatabasePort = 5432,
                ClassicEnabled = true,
                Brand = new HostBrandSettings
                {
                    Name = "Emerald MU",
                    ShortDescription = "Unified emerald realm.",
                    LogoFileName = savedLogoName,
                    LogoVersion = "1",
                    AccentColor = "#2aa876",
                },
            };
            HostSettingsStore.Save(settingsPath, settings);

            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            builder.Services.AddRateLimiter(o => o.AddPolicy("per-visitor", _ => RateLimitPartition.GetNoLimiter("test")));
            await using var app = builder.Build();
            app.UseRateLimiter();
            using var http = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient();
            var options = new LauncherOptions
            {
                HostSetupToken = Secret,
                SavePath = saveDir,
                SettingsFilePath = settingsPath,
                AdminUrl = "http://127.0.0.1:1",
            };
            var portalOptions = new PortalOptions
            {
                ApiBaseUrl = "http://127.0.0.1:1",
                SettingsFilePath = settingsPath,
            };
            var clients = app.Services.GetRequiredService<IHttpClientFactory>();
            var portal = new Portal(portalOptions, webRoot, http, Microsoft.Extensions.Logging.Abstractions.NullLogger<Portal>.Instance);
            Portal.Map(app, portal);
            Website.Map(app, portalOptions, clients);
            ControlEndpoints.Map(app, null, null, options, webRoot, webRoot, http, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, portalOptions);

            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            var logoResp = await client.GetAsync("/website/brand-logo");
            Assert.That(logoResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(logoResp.Content.Headers.ContentType?.MediaType, Is.EqualTo("image/png"));
            Assert.That(logoResp.Headers.TryGetValues("X-Content-Type-Options", out var nosniff) ? nosniff : [], Does.Contain("nosniff"));
            Assert.That(await logoResp.Content.ReadAsByteArrayAsync(), Is.EqualTo(png));

            var launcherInfoResp = await client.GetAsync("/api/website/launcher-info");
            Assert.That(launcherInfoResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using var infoJson = JsonDocument.Parse(await launcherInfoResp.Content.ReadAsStringAsync());
            Assert.That(infoJson.RootElement.GetProperty("name").GetString(), Is.EqualTo("Emerald MU"));
            Assert.That(infoJson.RootElement.GetProperty("logoUrl").GetString(), Is.EqualTo("/website/brand-logo?v=1"));
            var classicSeason = infoJson.RootElement.GetProperty("seasons").EnumerateArray().Single(s => s.GetProperty("id").GetString() == "classic");
            Assert.That(classicSeason.GetProperty("port").GetInt32(), Is.EqualTo(44706));
            Assert.That(classicSeason.GetProperty("online").GetBoolean(), Is.False);

            using var summaryReq = new HttpRequestMessage(HttpMethod.Get, "/api/control/host-window/summary");
            summaryReq.Headers.Add(HostSetupSecret.HeaderName, Secret);
            var summaryResp = await client.SendAsync(summaryReq);
            Assert.That(summaryResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            using var summaryJson = JsonDocument.Parse(await summaryResp.Content.ReadAsStringAsync());
            Assert.That(summaryJson.RootElement.GetProperty("gameName").GetString(), Is.EqualTo("Emerald MU"));

            using var setupReq = new HttpRequestMessage(HttpMethod.Post, "/api/control/setup");
            setupReq.Headers.Add(HostSetupSecret.HeaderName, Secret);
            setupReq.Content = JsonContent.Create(new
            {
                webPort = 8080,
                adminPort = 8095,
                connectServerPort = 44406,
                databasePort = 5432,
                publicAddress = "play.emerald.example",
                gameName = "Wizard Updated MU",
                shortDescription = "Configured from setup wizard.",
                accentColor = "#3388ff",
                language = "en",
            });
            var setupResp = await client.SendAsync(setupReq);
            Assert.That(setupResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            var updated = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.That(updated.Brand.Name, Is.EqualTo("Wizard Updated MU"));
            Assert.That(updated.Brand.ShortDescription, Is.EqualTo("Configured from setup wizard."));
            Assert.That(updated.Brand.AccentColor, Is.EqualTo("#3388ff"));

            // Must-Fix #1: Invalid brand characters in setup wizard must fail ValidateBrand cleanly and not overwrite settings.
            foreach (var badPayload in new object[]
            {
                new { webPort = 8080, adminPort = 8095, connectServerPort = 44406, databasePort = 5432, publicAddress = "play.emerald.example", gameName = "<script>evil</script>", shortDescription = "Clean desc", accentColor = "#3388ff", language = "en" },
                new { webPort = 8080, adminPort = 8095, connectServerPort = 44406, databasePort = 5432, publicAddress = "play.emerald.example", gameName = "Bad\\Name\u202E", shortDescription = "Clean desc", accentColor = "#3388ff", language = "en" },
                new { webPort = 8080, adminPort = 8095, connectServerPort = 44406, databasePort = 5432, publicAddress = "play.emerald.example", gameName = "Valid MU", shortDescription = "<b>bad</b>", accentColor = "#3388ff", language = "en" },
                new { webPort = 8080, adminPort = 8095, connectServerPort = 44406, databasePort = 5432, publicAddress = "play.emerald.example", gameName = "Valid MU", shortDescription = "Clean desc", accentColor = "gold", language = "en" },
            })
            {
                using var badReq = new HttpRequestMessage(HttpMethod.Post, "/api/control/setup");
                badReq.Headers.Add(HostSetupSecret.HeaderName, Secret);
                badReq.Content = JsonContent.Create(badPayload);
                var badResp = await client.SendAsync(badReq);
                Assert.That(badResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            }

            var stillGood = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.That(stillGood.Brand.Name, Is.EqualTo("Wizard Updated MU"));
            Assert.That(stillGood.Brand.ShortDescription, Is.EqualTo("Configured from setup wizard."));
            Assert.That(stillGood.Brand.AccentColor, Is.EqualTo("#3388ff"));
        }
        finally
        {
            if (Directory.Exists(webRoot))
            {
                Directory.Delete(webRoot, recursive: true);
            }
        }
    }

    [Test]
    public async Task HostAccountEndpoint_RejectsInvalidWizardBrandAndSurfacesValidationErrorAsync()
    {
        var webRoot = Path.Combine(Path.GetTempPath(), "hnmo-bridge-ha-brand-" + Guid.NewGuid().ToString("N"));
        var saveDir = Path.Combine(webRoot, "save");
        Directory.CreateDirectory(saveDir);
        try
        {
            var settingsPath = Path.Combine(saveDir, "hnmo-settings.json");
            HostSettingsStore.Save(settingsPath, new HostSettings
            {
                Brand = new HostBrandSettings { Name = "Initial MU", AccentColor = "#2aa876" },
            });

            var adminPostCalls = 0;
            var adminBuilder = WebApplication.CreateBuilder();
            adminBuilder.Logging.ClearProviders();
            adminBuilder.WebHost.UseUrls("http://127.0.0.1:0");
            await using var admin = adminBuilder.Build();
            admin.MapPost("/api/host-setup/first-account", () =>
            {
                Interlocked.Increment(ref adminPostCalls);
                return Results.Json(new { created = true });
            });
            await admin.StartAsync();
            var adminUrl = admin.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();

            var bridgeBuilder = WebApplication.CreateBuilder();
            bridgeBuilder.Logging.ClearProviders();
            bridgeBuilder.WebHost.UseUrls("http://127.0.0.1:0");
            bridgeBuilder.Services.AddHttpClient();
            await using var bridge = bridgeBuilder.Build();
            using var http = bridge.Services.GetRequiredService<IHttpClientFactory>().CreateClient();
            var options = new LauncherOptions
            {
                HostSetupToken = Secret,
                SavePath = saveDir,
                SettingsFilePath = settingsPath,
                AdminUrl = adminUrl,
            };
            HostAccountEndpoints.Map(bridge, options, http, Path.Combine(webRoot, "website.key"), saveDir);
            await bridge.StartAsync();
            var bridgeUrl = bridge.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();

            using var client = new HttpClient { BaseAddress = new Uri(bridgeUrl) };
            client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, Secret);

            using var badResp = await client.PostAsJsonAsync("/api/control/host-account", new
            {
                name = "hostadmin",
                brandName = "<script>evil</script>",
                brandAccent = "gold",
                language = "en",
            });
            Assert.That(badResp.StatusCode, Is.EqualTo(HttpStatusCode.BadRequest));
            using var badJson = JsonDocument.Parse(await badResp.Content.ReadAsStringAsync());
            Assert.That(badJson.RootElement.GetProperty("status").GetString(), Is.EqualTo("InvalidBrand"));
            Assert.That(badJson.RootElement.GetProperty("message").GetString(), Is.Not.Empty);
            Assert.That(badJson.RootElement.GetProperty("errors").GetArrayLength(), Is.GreaterThanOrEqualTo(2));
            Assert.That(adminPostCalls, Is.Zero, "Invalid brand must fail before creating the first host account.");
            Assert.That(HostSettingsStore.TryLoad(settingsPath)!.Brand.Name, Is.EqualTo("Initial MU"));

            using var okResp = await client.PostAsJsonAsync("/api/control/host-account", new
            {
                name = "hostadmin",
                brandName = "Wizard Host MU",
                brandDescription = "Clean wizard description.",
                brandAccent = "#1188ff",
                language = "en",
            });
            Assert.That(okResp.StatusCode, Is.EqualTo(HttpStatusCode.OK));
            Assert.That(adminPostCalls, Is.EqualTo(1));
            var saved = HostSettingsStore.TryLoad(settingsPath)!;
            Assert.That(saved.Brand.Name, Is.EqualTo("Wizard Host MU"));
            Assert.That(saved.Brand.ShortDescription, Is.EqualTo("Clean wizard description."));
            Assert.That(saved.Brand.AccentColor, Is.EqualTo("#1188ff"));
        }
        finally
        {
            if (Directory.Exists(webRoot))
            {
                Directory.Delete(webRoot, recursive: true);
            }
        }
    }

    [Test]
    public async Task HostAccountEndpoint_CatchesSettingsSaveIoError_ReportsWarningWritesReadyMarkerAndRemainsIdempotentAsync()
    {
        var webRoot = Path.Combine(Path.GetTempPath(), "hnmo-bridge-ha-io-" + Guid.NewGuid().ToString("N"));
        var saveDir = Path.Combine(webRoot, "save");
        Directory.CreateDirectory(saveDir);
        try
        {
            // A regular file standing in the parent path causes HostSettingsStore.Save's Directory.CreateDirectory to throw IOException cleanly.
            var blockingParentFile = Path.Combine(webRoot, "settings-lock");
            await File.WriteAllTextAsync(blockingParentFile, "lock");
            var settingsPath = Path.Combine(blockingParentFile, "hnmo-settings.json");
            var websiteKeyPath = Path.Combine(webRoot, "website.key");
            var readyPath = Path.Combine(saveDir, HostAccountEndpoints.HostAccountReadyFileName);

            var accountCreated = 0;
            var adminBuilder = WebApplication.CreateBuilder();
            adminBuilder.Logging.ClearProviders();
            adminBuilder.WebHost.UseUrls("http://127.0.0.1:0");
            await using var admin = adminBuilder.Build();
            admin.MapGet("/api/status", () => Results.Ok(new { ok = true }));
            admin.MapGet("/api/host-setup/first-account", () =>
                Results.Json(new { databaseReady = true, needsFirstAccount = Volatile.Read(ref accountCreated) == 0 }));
            admin.MapPost("/api/host-setup/first-account", () =>
            {
                if (Interlocked.Exchange(ref accountCreated, 1) == 0)
                {
                    return Results.Json(new
                    {
                        status = "Done",
                        websiteKey = "bridge-test-api-key-1234",
                        signInToken = SampleSignInToken,
                    });
                }

                return Results.Json(new { status = "NotAllowed" }, statusCode: 409);
            });
            await admin.StartAsync();
            var adminUrl = admin.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();

            var bridgeBuilder = WebApplication.CreateBuilder();
            bridgeBuilder.Logging.ClearProviders();
            bridgeBuilder.WebHost.UseUrls("http://127.0.0.1:0");
            bridgeBuilder.Services.AddHttpClient();
            await using var bridge = bridgeBuilder.Build();
            using var http = bridge.Services.GetRequiredService<IHttpClientFactory>().CreateClient();
            var options = new LauncherOptions
            {
                HostSetupToken = Secret,
                SavePath = saveDir,
                SettingsFilePath = settingsPath,
                AdminUrl = adminUrl,
            };
            HostAccountEndpoints.Map(bridge, options, http, websiteKeyPath, saveDir);
            await bridge.StartAsync();
            var bridgeUrl = bridge.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();

            using var client = new HttpClient { BaseAddress = new Uri(bridgeUrl) };
            client.DefaultRequestHeaders.Add(HostSetupSecret.HeaderName, Secret);

            var payload = new
            {
                name = "hostadmin",
                brandName = "Wizard IO Test MU",
                brandDescription = "Resilient setup test.",
                brandAccent = "#1188ff",
                language = "en",
            };

            using var firstResp = await client.PostAsJsonAsync("/api/control/host-account", payload);
            Assert.That(firstResp.StatusCode, Is.EqualTo(HttpStatusCode.OK), "Account step must still succeed even if HostSettingsStore.Save throws IOException.");
            Assert.That(File.Exists(readyPath), Is.True, "host-account-ready.json must still be written when brand settings fail to save.");
            Assert.That(File.Exists(websiteKeyPath), Is.True, "website.key must still be saved when brand settings fail to save.");

            using var firstJson = JsonDocument.Parse(await firstResp.Content.ReadAsStringAsync());
            Assert.That(firstJson.RootElement.GetProperty("status").GetString(), Is.EqualTo("Done"));
            Assert.That(firstJson.RootElement.GetProperty("signInToken").GetString(), Is.EqualTo(SampleSignInToken));
            Assert.That(firstJson.RootElement.GetProperty("brandSaved").GetBoolean(), Is.False);
            var saveError = firstJson.RootElement.GetProperty("brandSaveError").GetString();
            Assert.That(saveError, Is.Not.Null.And.Not.Empty);
            Assert.That(saveError, Does.Not.Contain(webRoot));

            // Clear the I/O block and retry: existing account stays idempotent, ready marker persists/recreates, and brand saves cleanly.
            File.Delete(blockingParentFile);
            File.Delete(readyPath);

            using var retryResp = await client.PostAsJsonAsync("/api/control/host-account", payload);
            Assert.That(retryResp.StatusCode, Is.EqualTo(HttpStatusCode.Conflict));
            Assert.That(File.Exists(readyPath), Is.True, "Retry after NotAllowed must keep host-account-ready.json present.");
            using var retryJson = JsonDocument.Parse(await retryResp.Content.ReadAsStringAsync());
            Assert.That(retryJson.RootElement.GetProperty("status").GetString(), Is.EqualTo("NotAllowed"));
            Assert.That(retryJson.RootElement.GetProperty("brandSaved").GetBoolean(), Is.True);
            Assert.That(HostSettingsStore.TryLoad(settingsPath)!.Brand.Name, Is.EqualTo("Wizard IO Test MU"));

            var statusJson = await client.GetFromJsonAsync<JsonElement>("/api/control/host-account");
            Assert.That(statusJson.GetProperty("hostAccountReady").GetBoolean(), Is.True);
        }
        finally
        {
            if (Directory.Exists(webRoot))
            {
                Directory.Delete(webRoot, recursive: true);
            }
        }
    }

    [Test]
    public async Task WebsiteBrandEndpointsHonorWhiteLabelKillSwitchAcrossBrandLogoSettingsInfoAndSummaryAsync()
    {
        var webRoot = Path.Combine(Path.GetTempPath(), "hnmo-bridge-wl-" + Guid.NewGuid().ToString("N"));
        var saveDir = Path.Combine(webRoot, "save");
        Directory.CreateDirectory(saveDir);
        var whiteLabelAllowed = false;
        BridgeRuntimeFeaturePolicy.OverrideIsFeatureAllowedForTests = featureId =>
            whiteLabelAllowed || !string.Equals(featureId, "whitelabel-classic:whitelabel-client", StringComparison.OrdinalIgnoreCase);

        try
        {
            var settingsPath = Path.Combine(saveDir, "hnmo-settings.json");
            var png = BuildMinimalPng();
            var savedLogoName = HostBrandLogoProcessor.SaveProcessedLogo(settingsPath, "host-logo.png", png);
            var settings = new HostSettings
            {
                WebPort = 8080,
                AdminPort = 8095,
                ConnectServerPort = 44406,
                DatabasePort = 5432,
                ClassicEnabled = true,
                Brand = new HostBrandSettings
                {
                    Name = "Emerald MU",
                    ShortDescription = "Unified emerald realm.",
                    LogoFileName = savedLogoName,
                    LogoVersion = "1",
                    AccentColor = "#2aa876",
                },
            };
            HostSettingsStore.Save(settingsPath, settings);

            var builder = WebApplication.CreateBuilder();
            builder.Logging.ClearProviders();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Services.AddHttpClient();
            builder.Services.AddRateLimiter(o => o.AddPolicy("per-visitor", _ => RateLimitPartition.GetNoLimiter("test")));
            await using var app = builder.Build();
            app.UseRateLimiter();
            using var http = app.Services.GetRequiredService<IHttpClientFactory>().CreateClient();
            var options = new LauncherOptions
            {
                HostSetupToken = Secret,
                SavePath = saveDir,
                SettingsFilePath = settingsPath,
                AdminUrl = "http://127.0.0.1:1",
            };
            var portalOptions = new PortalOptions
            {
                ApiBaseUrl = "http://127.0.0.1:1",
                SettingsFilePath = settingsPath,
            };
            var clients = app.Services.GetRequiredService<IHttpClientFactory>();
            var portal = new Portal(portalOptions, webRoot, http, Microsoft.Extensions.Logging.Abstractions.NullLogger<Portal>.Instance);
            Portal.Map(app, portal);
            Website.Map(app, portalOptions, clients);
            ControlEndpoints.Map(app, null, null, options, webRoot, webRoot, http, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance, portalOptions);

            await app.StartAsync();
            var address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single();
            using var client = new HttpClient { BaseAddress = new Uri(address) };

            // 1. White-label gate OFF: local logo returns 404 and fallback endpoints serve neutral HNMO defaults.
            Assert.That((await client.GetAsync("/website/brand-logo")).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

            using var infoOff = JsonDocument.Parse(await client.GetStringAsync("/api/website/launcher-info"));
            Assert.That(infoOff.RootElement.GetProperty("name").GetString(), Is.EqualTo(HostBrandSettings.DefaultName));
            Assert.That(infoOff.RootElement.GetProperty("logoUrl").GetString(), Is.Empty);
            Assert.That(infoOff.RootElement.GetProperty("accentColor").GetString(), Is.Empty);

            using var settingsOff = JsonDocument.Parse(await client.GetStringAsync("/website/settings"));
            Assert.That(settingsOff.RootElement.GetProperty("brand").EnumerateObject().Count(), Is.EqualTo(0));

            using var summaryReqOff = new HttpRequestMessage(HttpMethod.Get, "/api/control/host-window/summary");
            summaryReqOff.Headers.Add(HostSetupSecret.HeaderName, Secret);
            using var summaryOff = JsonDocument.Parse(await (await client.SendAsync(summaryReqOff)).Content.ReadAsStringAsync());
            Assert.That(summaryOff.RootElement.GetProperty("gameName").GetString(), Is.EqualTo(HostBrandSettings.DefaultName));
            Assert.That(summaryOff.RootElement.GetProperty("logoUrl").GetString(), Is.Empty);
            Assert.That(summaryOff.RootElement.GetProperty("accentColor").GetString(), Is.Empty);

            // 2. White-label gate ON (negative control): logo serves 200 PNG and custom brand surfaces restore cleanly.
            whiteLabelAllowed = true;
            Assert.That((await client.GetAsync("/website/brand-logo")).StatusCode, Is.EqualTo(HttpStatusCode.OK));

            using var infoOn = JsonDocument.Parse(await client.GetStringAsync("/api/website/launcher-info"));
            Assert.That(infoOn.RootElement.GetProperty("name").GetString(), Is.EqualTo("Emerald MU"));
            Assert.That(infoOn.RootElement.GetProperty("logoUrl").GetString(), Is.EqualTo("/website/brand-logo?v=1"));
            Assert.That(infoOn.RootElement.GetProperty("accentColor").GetString(), Is.EqualTo("#2aa876"));

            using var settingsOn = JsonDocument.Parse(await client.GetStringAsync("/website/settings"));
            Assert.That(settingsOn.RootElement.GetProperty("brand").GetProperty("logoUrl").GetString(), Is.EqualTo("/website/brand-logo?v=1"));
        }
        finally
        {
            BridgeRuntimeFeaturePolicy.OverrideIsFeatureAllowedForTests = null;
            if (Directory.Exists(webRoot))
            {
                Directory.Delete(webRoot, recursive: true);
            }
        }
    }

    [TestCase(false, false, true, true, true, Description = "Classic + Arena satisfies Arena dependencies")]
    [TestCase(true, true, false, true, true, Description = "S6.3 + S9 + Arena satisfies Arena dependencies")]
    [TestCase(true, false, true, true, true, Description = "S6.3 + Classic + Arena satisfies Arena dependencies")]
    [TestCase(true, false, false, true, false, Description = "S6.3 + Arena without S9 or Classic returns null")]
    [TestCase(false, true, false, true, false, Description = "S9 + Arena without S6.3 or Classic returns null")]
    [TestCase(false, false, false, true, false, Description = "Arena-only without Classic or S6.3+S9 returns null")]
    [TestCase(false, false, true, false, false, Description = "Classic + Arena disabled returns null")]
    public void ResolveArenaAdminUrl_MatchesHasArenaDependenciesAndSecondaryResolver(
        bool s6Enabled,
        bool s9Enabled,
        bool classicEnabled,
        bool arenaEnabled,
        bool expectReachable)
    {
        var live = new HostSettings
        {
            AdminPort = 8095,
            SeasonSixEnabled = s6Enabled,
            SeasonNineEnabled = s9Enabled,
            ClassicEnabled = classicEnabled,
            ArenaEnabled = arenaEnabled,
        };
        var options = new LauncherOptions
        {
            AdminUrl = "http://127.0.0.1:8095",
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ClassicEnabled = false,
            ArenaEnabled = false,
        };

        var expectedUrl = expectReachable ? "http://127.0.0.1:8097" : null;
        var actual = Program.ResolveArenaAdminUrl(() => live, options);
        var secondary = Program.BuildSecondaryApiBaseUrlResolver(
            () => live,
            options,
            (offset, port) => $"http://127.0.0.1:{(port ?? 8095) + offset}")(HnmoSeasonInstance.Arena);

        Assert.That(actual, Is.EqualTo(expectedUrl));
        Assert.That(secondary, Is.EqualTo(expectedUrl));

        // When live settings are absent, fallback options govern reachability and ArenaAdminUrl.
        var fallbackOptions = new LauncherOptions
        {
            AdminUrl = "http://127.0.0.1:8095",
            SeasonSixEnabled = s6Enabled,
            SeasonNineEnabled = s9Enabled,
            ClassicEnabled = classicEnabled,
            ArenaEnabled = arenaEnabled,
        };
        var fallbackActual = Program.ResolveArenaAdminUrl(() => null, fallbackOptions);
        Assert.That(fallbackActual, Is.EqualTo(expectReachable ? fallbackOptions.ArenaAdminUrl : null));
    }

    private static byte[] BuildMinimalPng()
    {
        using var ms = new MemoryStream();
        ms.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), 2);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), 2);
        ihdr[8] = 8;
        ihdr[9] = 6;
        WriteChunk(ms, "IHDR", ihdr);
        using var zms = new MemoryStream();
        using (var zlib = new ZLibStream(zms, CompressionLevel.Fastest, leaveOpen: true))
        {
            var raw = new byte[(1 + 8) * 2];
            zlib.Write(raw, 0, raw.Length);
        }

        WriteChunk(ms, "IDAT", zms.ToArray());
        WriteChunk(ms, "IEND", []);
        return ms.ToArray();
    }

    private static void WriteChunk(Stream ms, string type, byte[] data)
    {
        Span<byte> b = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(b, data.Length);
        ms.Write(b);
        var tb = Encoding.ASCII.GetBytes(type);
        ms.Write(tb);
        ms.Write(data);
        ms.Write([0, 0, 0, 0]);
    }
}
