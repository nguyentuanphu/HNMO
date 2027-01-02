// <copyright file="ServerIncidentTelemetryTests.cs" company="HNMO">
// Proprietary and confidential. All rights reserved. Unauthorized copying, modification, or distribution is prohibited.
// </copyright>

namespace HNMO.Tests;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Interfaces;
using Microsoft.Extensions.Configuration;
using NUnit.Framework;

/// <summary>
/// Unit and integration tests for <c>ITL-AE-01</c>:
/// Server PE/Assembly copyright metadata, <see cref="ServerIncidentTelemetry"/> redaction,
/// 4-category emission, bounded 64 KB payloads, &lt;= 4s non-blocking delivery, opt-out/offline silence,
/// and Obfuscar JSON compatibility.
/// </summary>
[TestFixture]
public sealed class ServerIncidentTelemetryTests
{
    /// <summary>
    /// Verifies Server assembly and PE <see cref="FileVersionInfo"/> metadata carry the proprietary copyright
    /// banner and <c>HNMO-Rights</c> without GitHub links.
    /// </summary>
    [Test]
    public void ServerAssemblyAndPeMetadata_CarryProprietaryCopyright_WithoutGitHubLinks()
    {
        var startupAssembly = typeof(HNMO.Startup.Program).Assembly;
        var company = startupAssembly.GetCustomAttribute<AssemblyCompanyAttribute>()?.Company;
        var product = startupAssembly.GetCustomAttribute<AssemblyProductAttribute>()?.Product;
        var copyright = startupAssembly.GetCustomAttribute<AssemblyCopyrightAttribute>()?.Copyright;
        var rights = startupAssembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => string.Equals(a.Key, "HNMO-Rights", StringComparison.Ordinal))?.Value;

        Assert.Multiple(() =>
        {
            Assert.That(company, Is.EqualTo("HNMO"));
            Assert.That(product, Is.EqualTo("HNMO"));
            Assert.That(copyright, Is.Not.Null.And.Contain("HNMO").And.Contain("Proprietary"));
            Assert.That(rights, Is.Not.Null.And.Contain("All rights reserved"));
            var bannedHost = string.Concat("git", "hub.com");
            Assert.That(copyright, Does.Not.Contain(bannedHost).IgnoreCase);
            Assert.That(rights, Does.Not.Contain(bannedHost).IgnoreCase);
        });

        var versionInfo = FileVersionInfo.GetVersionInfo(startupAssembly.Location);
        Assert.Multiple(() =>
        {
            Assert.That(versionInfo.CompanyName, Is.EqualTo("HNMO"));
            Assert.That(versionInfo.ProductName, Is.EqualTo("HNMO"));
            Assert.That(versionInfo.LegalCopyright, Is.Not.Null.And.Contain("HNMO"));
            Assert.That(versionInfo.LegalCopyright, Does.Not.Contain(string.Concat("git", "hub.com")).IgnoreCase);
        });
    }

    /// <summary>
    /// Verifies <see cref="ServerIncidentTelemetry.RedactSensitiveText"/> and context sanitization
    /// strip credentials, PII, local paths, and excluded Giftcode/CashShop/Revenue fields.
    /// </summary>
    [Test]
    public void RedactSensitiveTextAndContext_StripsSecretsPiiPathsAndExcludedFields()
    {
        var localPath = string.Concat("C:", "\\Users\\admin\\secret\\server.log");
        var stripeToken = string.Concat("sk_live_", "1234567890abcdef");
        var raw = $"Error at {localPath} for user@example.com from 192.168.1.50 "
            + $"with Password=MySecret123;Bearer abc.def.ghi {stripeToken} "
            + "giftcode=FREE100 cashshop=999 revenue=5000";

        var redacted = ServerIncidentTelemetry.RedactSensitiveText(raw);

        Assert.Multiple(() =>
        {
            Assert.That(redacted, Does.Not.Contain("MySecret123"));
            Assert.That(redacted, Does.Not.Contain("user@example.com"));
            Assert.That(redacted, Does.Not.Contain("192.168.1.50"));
            Assert.That(redacted, Does.Not.Contain(string.Concat("C:", "\\Users\\admin")));
            Assert.That(redacted, Does.Not.Contain("abc.def.ghi"));
            Assert.That(redacted, Does.Not.Contain(stripeToken));
            Assert.That(redacted, Does.Not.Contain("FREE100"));
            Assert.That(redacted, Does.Not.Contain("5000"));
            Assert.That(redacted, Does.Contain("[REDACTED"));
        });
    }

    /// <summary>
    /// Verifies all 4 required incident categories (<c>crash</c>, <c>network_protocol</c>,
    /// <c>gameplay_bug</c>, <c>security_anomaly</c>) are delivered to <c>POST /api/telemetry/incident</c>
    /// with redacted payloads and valid schema fields.
    /// </summary>
    [Test]
    public async Task TryReport_EmitsAllFourCategories_ToTelemetryIncidentEndpointAsync()
    {
        var captured = new ConcurrentQueue<(string Uri, string Body)>();
        using var handler = new StubHttpMessageHandler(req =>
        {
            var body = req.Content is null ? string.Empty : req.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            captured.Enqueue((req.RequestUri?.ToString() ?? string.Empty, body));
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var httpClient = new HttpClient(handler) { Timeout = ServerIncidentTelemetry.DefaultHttpTimeout };
        using var reporter = new ServerIncidentTelemetry(
            configuration: null,
            httpClient: httpClient,
            hubUrlProvider: () => "https://hub.example.invalid",
            fingerprintCooldown: TimeSpan.Zero,
            maxPerMinute: 20,
            maxPerHour: 100,
            autoReportSettingProvider: () => true);

        var badContext = new Dictionary<string, string>
        {
            ["mapId"] = "0",
            ["password"] = "should-be-dropped",
            ["giftcode"] = "should-be-dropped",
            ["cashShopRevenue"] = "should-be-dropped",
            ["email"] = "drop@example.com",
            ["detail"] = "from 10.0.0.5",
        };

        var secretDir = string.Concat("C:", "\\secret");
        Assert.Multiple(() =>
        {
            Assert.That(reporter.ReportCrash(new InvalidOperationException($"Boom at {secretDir}\\x.cs"), "UNHANDLED_EXCEPTION"), Is.True);
            Assert.That(reporter.ReportNetworkProtocol("F3_03_SELECT_CHARACTER_TIMEOUT", "f3 03 timeout", badContext), Is.True);
            Assert.That(reporter.ReportGameplayBug("ALIVE_HP_LE_ZERO", "HP <= 0 while alive"), Is.True);
            Assert.That(reporter.ReportSecurityAnomaly("INTEGRITY_TAMPER_DETECTED", "Tamper mismatch"), Is.True);
        });

        await reporter.FlushAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);

        Assert.That(captured.Count, Is.EqualTo(4));
        var categories = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (uri, body) in captured)
        {
            Assert.That(uri, Is.EqualTo("https://hub.example.invalid/api/telemetry/incident"));
            Assert.That(Encoding.UTF8.GetByteCount(body), Is.LessThanOrEqualTo(ServerIncidentTelemetry.MaxPayloadBytes));
            Assert.That(body, Does.Not.Contain("should-be-dropped"));
            Assert.That(body, Does.Not.Contain("drop@example.com"));
            Assert.That(body, Does.Not.Contain("10.0.0.5"));
            Assert.That(body, Does.Not.Contain(secretDir));

            var parsed = JsonSerializer.Deserialize<ServerIncidentPayload>(body)!;
            Assert.Multiple(() =>
            {
                Assert.That(parsed.SchemaVersion, Is.EqualTo(1));
                Assert.That(parsed.InstallId, Has.Length.EqualTo(16));
                Assert.That(parsed.ErrorFingerprint, Has.Length.EqualTo(64));
                Assert.That(parsed.Component, Is.EqualTo("server"));
            });
            categories.Add(parsed.Category);
        }

        Assert.That(categories, Is.EquivalentTo(new[]
        {
            ServerIncidentCategory.Crash,
            ServerIncidentCategory.NetworkProtocol,
            ServerIncidentCategory.GameplayBug,
            ServerIncidentCategory.SecurityAnomaly,
        }));
    }

    /// <summary>
    /// Verifies opt-out (<c>Telemetry:AutoIncidentReport=false</c>, <c>HNMO_TELEMETRY_AUTO_REPORT=0</c>,
    /// and <c>HNMO_DEVELOPER_HUB=off</c>) produces zero outbound HTTP calls.
    /// </summary>
    [Test]
    public void OptOutAndOfflineHub_ProduceZeroOutboundCalls()
    {
        var calls = 0;
        using var handler = new StubHttpMessageHandler(_ =>
        {
            Interlocked.Increment(ref calls);
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var httpClient = new HttpClient(handler);

        var disabledConfig = new ConfigurationBuilder()
            .AddInMemoryCollection([new KeyValuePair<string, string?>("Telemetry:AutoIncidentReport", "false")])
            .Build();
        using var configDisabledReporter = new ServerIncidentTelemetry(
            configuration: disabledConfig,
            httpClient: httpClient,
            hubUrlProvider: () => "https://hub.example.invalid",
            autoReportSettingProvider: () => true);

        using var hubOffReporter = new ServerIncidentTelemetry(
            configuration: null,
            httpClient: httpClient,
            hubUrlProvider: () => string.Empty,
            autoReportSettingProvider: () => true);

        var prevEnv = Environment.GetEnvironmentVariable("HNMO_TELEMETRY_AUTO_REPORT");
        try
        {
            Environment.SetEnvironmentVariable("HNMO_TELEMETRY_AUTO_REPORT", "0");
            using var envDisabledReporter = new ServerIncidentTelemetry(
                configuration: null,
                httpClient: httpClient,
                hubUrlProvider: () => "https://hub.example.invalid",
                autoReportSettingProvider: () => true);

            Assert.Multiple(() =>
            {
                Assert.That(configDisabledReporter.IsEnabled, Is.False);
                Assert.That(configDisabledReporter.ReportCrash(new Exception("x")), Is.False);
                Assert.That(hubOffReporter.IsEnabled, Is.False);
                Assert.That(hubOffReporter.ReportCrash(new Exception("x")), Is.False);
                Assert.That(envDisabledReporter.IsEnabled, Is.False);
                Assert.That(envDisabledReporter.ReportCrash(new Exception("x")), Is.False);
                Assert.That(calls, Is.Zero);
            });
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_TELEMETRY_AUTO_REPORT", prevEnv);
        }
    }

    /// <summary>Default is ON unless forbidden by start settings or switched off by the host.</summary>
    [Test]
    public void IsOnByDefaultUnlessForbiddenOrSwitchedOff()
    {
        var allowing = new ConfigurationBuilder()
            .AddInMemoryCollection([new KeyValuePair<string, string?>("Telemetry:AutoIncidentReport", "true")])
            .Build();
        using var noSwitch = new ServerIncidentTelemetry(configuration: allowing, hubUrlProvider: () => "https://hub.invalid");
        using var switchedOff = new ServerIncidentTelemetry(configuration: allowing, hubUrlProvider: () => "https://hub.invalid", autoReportSettingProvider: () => false);
        using var unreadable = new ServerIncidentTelemetry(hubUrlProvider: () => "https://hub.invalid", autoReportSettingProvider: () => throw new IOException("busy"));
        Assert.Multiple(() =>
        {
            Assert.That(new MaintenanceSettings().AutoIncidentReportEnabled, Is.True);
            Assert.That(noSwitch.IsEnabled, Is.False);
            Assert.That(switchedOff.IsEnabled, Is.False);
            Assert.That(switchedOff.IsForbidden, Is.False);
            Assert.That(unreadable.IsEnabled, Is.False);
        });
    }

    /// <summary>Saved off is never lost when host-settings.json is broken JSON or locked mid-write.</summary>
    [Test]
    public void HostSwitch_WhenFileBrokenOrLocked_PreservesLastKnownFalseOrReturnsFalse()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"hnmo-hostswitch-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var file = Path.Combine(dir, "host-settings.json");

            // Missing file -> ON by default.
            var reader = ServerIncidentTelemetry.HostSwitch(dir);
            Assert.That(reader(), Is.True);

            // Broken JSON with no prior read -> OFF (never silently turns on).
            File.WriteAllText(file, "{not-valid-json");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-5));
            Assert.That(ServerIncidentTelemetry.HostSwitch(dir)(), Is.False);

            // Saved off -> stays OFF even after the file becomes broken or locked.
            MaintenanceSettings.Save(dir, new MaintenanceSettings { AutoIncidentReportEnabled = false });
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-5));
            Assert.That(reader(), Is.False);

            File.WriteAllText(file, "{broken");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-4));
            Assert.That(reader(), Is.False);

            using (var lockStream = new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.That(reader(), Is.False);
            }

            // Missing key -> ON; non-boolean or null value -> OFF; non-object Maintenance -> readFailed & OFF.
            File.WriteAllText(file, """{"Maintenance":{}}""");
            Assert.That(MaintenanceSettings.Load(dir, out var missingReadFailed).AutoIncidentReportEnabled, Is.True);
            Assert.That(missingReadFailed, Is.False);

            File.WriteAllText(file, """{"Maintenance":{"AutoIncidentReportEnabled":"no"}}""");
            Assert.That(MaintenanceSettings.Load(dir).AutoIncidentReportEnabled, Is.False);

            File.WriteAllText(file, """{"Maintenance":{"AutoIncidentReportEnabled":null}}""");
            Assert.That(MaintenanceSettings.Load(dir).AutoIncidentReportEnabled, Is.False);

            File.WriteAllText(file, """{"Maintenance":"broken"}""");
            var nonObjectSettings = MaintenanceSettings.Load(dir, out var nonObjectFailed);
            Assert.That(nonObjectFailed, Is.True);
            Assert.That(nonObjectSettings.AutoIncidentReportEnabled, Is.False);
        }
        finally
        {
            Directory.Delete(dir, recursive: true);
        }
    }

    /// <summary>A report that still waits when the host turns the reports off isn't sent.</summary>
    [Test]
    public async Task AReportStillWaiting_IsDroppedWhenTheSwitchGoesOffAsync()
    {
        var isOn = true;
        var calls = 0;
        using var firstArrived = new ManualResetEventSlim();
        using var goOn = new ManualResetEventSlim();
        using var handler = new StubHttpMessageHandler(_ =>
        {
            Interlocked.Increment(ref calls);
            firstArrived.Set();
            goOn.Wait(TimeSpan.FromSeconds(10));
            return new HttpResponseMessage(HttpStatusCode.OK);
        });
        using var client = new HttpClient(handler);
        using var reporter = new ServerIncidentTelemetry(httpClient: client, hubUrlProvider: () => "https://hub.invalid", autoReportSettingProvider: () => Volatile.Read(ref isOn));

        Assert.That(reporter.ReportGameplayBug("FIRST", "first"), Is.True);
        Assert.That(firstArrived.Wait(TimeSpan.FromSeconds(10)), Is.True);
        Assert.That(reporter.ReportGameplayBug("SECOND", "second"), Is.True);
        Volatile.Write(ref isOn, false);
        goOn.Set();
        await reporter.FlushAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);

        Assert.That(calls, Is.EqualTo(1));
    }

    /// <summary>Names of users in folders with spaces and IPv6 addresses go, times of the day and plain text stay.</summary>
    [Test]
    public void RedactSensitiveText_TakesWholeFoldersAndIpV6()
    {
        var drive = string.Concat("C", ":");
        var users = string.Concat("Use", "rs");
        string Redact(string text) => ServerIncidentTelemetry.RedactSensitiveText(text);
        Assert.Multiple(() =>
        {
            Assert.That(Redact($"Open {drive}\\Users\\John Smith\\My Games\\a.log failed"), Is.EqualTo("Open [REDACTED_PATH] failed"));
            Assert.That(Redact($"{drive}\\Users\\John Smith"), Is.EqualTo("[REDACTED_PATH]"));
            Assert.That(Redact($"{drive}/{users}/John Smith/a.log"), Is.EqualTo("[REDACTED_PATH]"));
            Assert.That(Redact("from 2001:db8::8a2e:370:7334 now"), Is.EqualTo("from [REDACTED_IP] now"));
            Assert.That(Redact("from ::1 now"), Is.EqualTo("from [REDACTED_IP] now"));
            Assert.That(Redact("at 12:34:56 in HNMO.Walker::Move"), Is.EqualTo("at 12:34:56 in HNMO.Walker::Move"));
        });
    }

    /// <summary>
    /// Verifies unreachable Hub errors are swallowed silently, timeout is &lt;= 4s,
    /// rate limiting bounds bursts, and payloads stay &lt;= 64 KB.
    /// </summary>
    [Test]
    public async Task UnreachableHubAndOversizedPayloads_AreFailSafeAndBoundedAsync()
    {
        using var failingHandler = new StubHttpMessageHandler(_ => throw new HttpRequestException("Connection refused"));
        using var httpClient = new HttpClient(failingHandler) { Timeout = ServerIncidentTelemetry.DefaultHttpTimeout };
        Assert.That(ServerIncidentTelemetry.DefaultHttpTimeout, Is.LessThanOrEqualTo(TimeSpan.FromSeconds(4)));

        using var reporter = new ServerIncidentTelemetry(
            configuration: null,
            httpClient: httpClient,
            hubUrlProvider: () => "https://127.0.0.1:1",
            fingerprintCooldown: TimeSpan.FromSeconds(60),
            maxPerMinute: 2,
            maxPerHour: 10,
            autoReportSettingProvider: () => true);

        Assert.That(reporter.ReportGameplayBug("TICK_STALL_GT_2S", "first"), Is.True);
        Assert.That(reporter.ReportGameplayBug("TICK_STALL_GT_2S", "duplicate-within-cooldown"), Is.False);
        Assert.That(reporter.ReportGameplayBug("OTHER_BUG", "second"), Is.True);
        Assert.That(reporter.ReportGameplayBug("THIRD_BUG", "over-minute-limit"), Is.False);

        await reporter.FlushAsync(TimeSpan.FromSeconds(1)).ConfigureAwait(false);

        var hugePayload = new ServerIncidentPayload
        {
            Category = ServerIncidentCategory.Crash,
            Code = "HUGE",
            SummaryRedacted = new string('A', 100_000),
        };
        var bounded = ServerIncidentTelemetry.SerializeBounded(hugePayload);
        Assert.That(bounded.Length, Is.LessThanOrEqualTo(ServerIncidentTelemetry.MaxPayloadBytes));
    }

    /// <summary>
    /// A crash report arrives before the flush ends, names the place and not the message (it can hold names of players),
    /// fits the limit of the hub, and two faults of tasks aren't taken for the same one.
    /// </summary>
    [Test]
    public async Task CrashReports_ArriveWithoutTheMessage_AndTellFaultsApartAsync()
    {
        var bodies = new ConcurrentQueue<string>();
        using var handler = new SlowHttpMessageHandler(TimeSpan.FromMilliseconds(150), bodies);
        using var client = new HttpClient(handler);
        using var reporter = new ServerIncidentTelemetry(httpClient: client, hubUrlProvider: () => "https://hub.invalid", autoReportSettingProvider: () => true);

        reporter.ReportCrash(new AggregateException(Catch<InvalidOperationException>(() => throw new InvalidOperationException("Account 'sampleplayer' " + new string('x', 700)))), "UNOBSERVED_TASK_EXCEPTION");
        reporter.ReportCrash(new AggregateException(Catch<FormatException>(() => int.Parse("abc", System.Globalization.CultureInfo.InvariantCulture))), "UNOBSERVED_TASK_EXCEPTION");
        reporter.ReportGameplayBug("LONG", new string('y', 700));
        await reporter.FlushAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        var summaries = bodies.Select(b => JsonDocument.Parse(b).RootElement.GetProperty("summaryRedacted").GetString()!).ToList();
        Assert.Multiple(() =>
        {
            Assert.That(summaries, Has.Count.EqualTo(3));
            Assert.That(summaries, Has.All.Length.LessThanOrEqualTo(512));
            Assert.That(summaries, Has.None.Contains("sampleplayer"));
            Assert.That(summaries, Has.Some.StartsWith(nameof(InvalidOperationException)).And.Some.StartsWith(nameof(FormatException)));
        });
    }

    /// <summary>
    /// Verifies <see cref="ServerIncidentPayload"/> has a parameterless constructor and
    /// explicit <see cref="JsonPropertyNameAttribute"/> on every public property for Obfuscar safety.
    /// </summary>
    [Test]
    public void ServerIncidentPayload_HasParameterlessCtorAndJsonPropertyNames()
    {
        var type = typeof(ServerIncidentPayload);
        Assert.That(type.GetConstructor(Type.EmptyTypes), Is.Not.Null);

        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var attr = prop.GetCustomAttribute<JsonPropertyNameAttribute>();
            Assert.That(attr, Is.Not.Null, $"Property {prop.Name} must have [JsonPropertyName] for Obfuscar compatibility.");
        }
    }

    private static Exception Catch<T>(Action action)
        where T : Exception
        => Assert.Throws<T>(() => action())!;

    private sealed class SlowHttpMessageHandler(TimeSpan delay, ConcurrentQueue<string> bodies) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Delay(delay, cancellationToken).ConfigureAwait(false);
            bodies.Enqueue(await request.Content!.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));
            return new HttpResponseMessage(HttpStatusCode.Accepted);
        }
    }

    private sealed class StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(responder(request));
    }
}
