// <copyright file="ControlBridgeClientTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using HNMO.Web.AdminPanel.Services;

/// <summary>
/// Security and resilience unit tests for <see cref="ControlBridgeClient"/>.
/// </summary>
[TestFixture]
public sealed class ControlBridgeClientTests
{
    /// <summary>Gets runtime-constructed dummy path cases so no literal local path appears in source.</summary>
    private static IEnumerable<TestCaseData> PathRedactionCases()
    {
        yield return new TestCaseData(
            "Failed reading " + string.Join('\\', "C:", "Program Files", "HNMO", "save", "client-update", "files"),
            "Program Files");
        yield return new TestCaseData(
            "Failed reading " + string.Join('\\', "C:", "Users", "John Doe", "HNMO", "save"),
            "John Doe");
        yield return new TestCaseData(
            "Failed reading " + string.Join('/', "C:", "Users", "alice", "HNMO", "save"),
            "alice");
        yield return new TestCaseData(
            "Failed reading /" + string.Join('/', "Users", "John Doe", "Library", "HNMO", "save"),
            "John Doe");
        yield return new TestCaseData(
            "Failed reading " + "\\\\" + string.Join('\\', "fileserver", "share", "HNMO", "save"),
            "fileserver");
        yield return new TestCaseData(
            "Failed reading /" + string.Join('/', "Volumes", "Data Drive", "HNMO", "save"),
            "Data Drive");
        yield return new TestCaseData(
            "Failed reading /" + string.Join('/', "app", "save", "data"),
            "/" + string.Join('/', "app", "save"));
    }

    /// <summary>Redacts Windows paths with spaces/forward slashes, UNC paths, and expanded Unix roots for remote admins.</summary>
    /// <param name="input">Raw error text.</param>
    /// <param name="forbiddenFragment">Substring that must not remain in sanitized output.</param>
    [TestCaseSource(nameof(PathRedactionCases))]
    public void RedactsFullPathsWithSpacesForRemoteAdmins(string input, string forbiddenFragment)
    {
        var sanitized = ControlBridgeClient.SanitizeErrorText(input, secretToScrub: null, isHostComputer: false, hostToken: null);
        Assert.That(sanitized, Is.Not.Null);
        Assert.That(sanitized, Does.Contain("[path]"));
        Assert.That(sanitized, Does.Not.Contain(forbiddenFragment));
    }

    /// <summary>Preserves trailing error explanation after a path.</summary>
    [Test]
    public void PreservesTrailingClauseAfterRedactedPath()
    {
        var samplePath = string.Join('/', "C:", "Users", "alice", "HNMO", "save");
        var sanitized = ControlBridgeClient.SanitizeErrorText(
            $"Error at {samplePath} because denied",
            secretToScrub: null,
            isHostComputer: false,
            hostToken: null);
        Assert.That(sanitized, Is.EqualTo("Error at [path] because denied"));
    }

    /// <summary>Redacts Bearer, JWT-like tokens, token key/value fields, and host token headers even without secretToScrub.</summary>
    /// <param name="input">Raw error text.</param>
    /// <param name="secretFragment">Secret fragment that must not leak.</param>
    [TestCase("Upstream failed: Authorization: Bearer abcdef1234567890", "abcdef1234567890")]
    [TestCase("Rejected Bearer my-bearer-secret-token", "my-bearer-secret-token")]
    [TestCase("Invalid eyJhbGciOiJIUzI1NiIsInR5cCI6IkpXVCJ9.eyJhIjoxfQ.sig12345", "sig12345")]
    [TestCase("Bad token=super-secret-value", "super-secret-value")]
    [TestCase("{\"token\":\"json-secret-value\"}", "json-secret-value")]
    [TestCase("Header X-HNMO-Host-Token: header-secret-value rejected", "header-secret-value")]
    public void RedactsCommonSecretPatterns(string input, string secretFragment)
    {
        var sanitized = ControlBridgeClient.SanitizeErrorText(input, secretToScrub: null, isHostComputer: true, hostToken: null);
        Assert.That(sanitized, Is.Not.Null);
        Assert.That(sanitized, Does.Contain("[redacted]"));
        Assert.That(sanitized, Does.Not.Contain(secretFragment));
    }

    /// <summary>Scrubs the instance host token on both 2xx status.Error and non-2xx error responses.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task ScrubsInstanceHostTokenOn2xxStatusErrorAndNon2xxErrorAsync()
    {
        const string instanceToken = "custom-instance-host-token";
        var returnOk = true;
        using var http = new HttpClient(new StubHandler(_ =>
        {
            var body = returnOk
                ? JsonSerializer.Serialize(new { installed = true, running = false, mode = "quick", error = $"boom {instanceToken}" })
                : JsonSerializer.Serialize(new { error = $"denied {instanceToken}" });
            return new HttpResponseMessage(returnOk ? HttpStatusCode.OK : HttpStatusCode.Forbidden)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
        }));

        var client = new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => instanceToken);
        var okResult = await client.GetTunnelStatusAsync();
        Assert.That(okResult.Ok, Is.True);
        Assert.That(okResult.Value?.Error, Does.Contain("[redacted]").And.Not.Contain(instanceToken));

        returnOk = false;
        var errResult = await client.GetTunnelStatusAsync();
        Assert.That(errResult.Ok, Is.False);
        Assert.That(errResult.Error, Does.Contain("[redacted]").And.Not.Contain(instanceToken));
    }

    /// <summary>Rejects oversized responses cleanly without buffering unbounded bodies.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task RejectsOversizedResponseBodyAsync()
    {
        var oversized = new byte[(512 * 1024) + 64];
        Array.Fill(oversized, (byte)'a');
        using var http = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StreamContent(new MemoryStream(oversized)),
        }));

        var client = new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "tok");
        var result = await client.GetClientUpdateStatusAsync();
        Assert.That(result.Reachable, Is.True);
        Assert.That(result.Ok, Is.False);
        Assert.That(result.MessageKey, Is.EqualTo("responseTooLarge"));
    }

    /// <summary>Returns Reachable=true when a 2xx response contains malformed JSON so callers do not spuriously fall back locally.</summary>
    /// <returns>Async test task.</returns>
    [Test]
    public async Task Malformed2xxJsonReturnsReachableTrueAsync()
    {
        using var http = new HttpClient(new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("{not-json", Encoding.UTF8, "application/json"),
        }));

        var client = new ControlBridgeClient(http, () => "http://127.0.0.1:18480", () => "tok");
        var result = await client.GetMaintenanceSettingsAsync();
        Assert.That(result.Reachable, Is.True);
        Assert.That(result.Ok, Is.False);
        Assert.That(result.StatusCode, Is.EqualTo(200));
        Assert.That(result.MessageKey, Is.EqualTo("invalidResponse"));
    }

    /// <summary>Rejects non-loopback, HTTPS, or userinfo-bearing Bridge base URLs before sending any request.</summary>
    /// <param name="baseUrl">Candidate Bridge base URL.</param>
    /// <returns>Async test task.</returns>
    [TestCase("http://evil.example.com:18480")]
    [TestCase("https://127.0.0.1:18480")]
    [TestCase("http://user@127.0.0.1:18480")]
    public async Task RejectsNonLoopbackOrUnsafeBaseUrlAsync(string baseUrl)
    {
        var sent = 0;
        using var http = new HttpClient(new StubHandler(_ =>
        {
            sent++;
            return new HttpResponseMessage(HttpStatusCode.OK);
        }));

        var client = new ControlBridgeClient(http, () => baseUrl, () => "tok");
        var result = await client.GetTunnelStatusAsync();
        Assert.That(result.Reachable, Is.False);
        Assert.That(sent, Is.EqualTo(0));
    }

    /// <summary>Rejects named-mode public URLs exceeding 256 characters.</summary>
    [Test]
    public void RejectsPublicUrlLongerThan256Characters()
    {
        var longUrl = "https://" + new string('a', 250) + ".example.com";
        var error = ControlBridgeClient.ValidateTunnelStart("named", "valid-token", longUrl, out _, out _);
        Assert.That(error, Is.EqualTo(TunnelValidationError.InvalidPublicUrl));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
