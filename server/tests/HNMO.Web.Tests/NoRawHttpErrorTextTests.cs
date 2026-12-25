// <copyright file="NoRawHttpErrorTextTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Bunit;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

/// <summary>
/// Regression tests verifying that raw HTTP status codes (401/403/500/etc.) never leak into user-facing Admin Panel
/// UI or source text, and that 401/403 launcher responses show plain EN/VI tray-icon guidance.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed partial class NoRawHttpErrorTextTests
{
    private const string TrayGuidanceEn = "Open HNMO from the HNMO icon next to the clock → Open admin panel.";
    private const string TrayGuidanceVi = "Mở HNMO từ biểu tượng HNMO cạnh đồng hồ → Mở trang quản trị.";

    private CultureInfo _previousCulture = null!;
    private Func<string?>? _previousServerControlUrl;
    private Func<string?>? _previousServerControlToken;
    private Func<string>? _previousBannerUrl;
    private HttpClient? _previousBannerHttp;
    private Func<string>? _previousUpdateUrl;
    private HttpClient? _previousUpdateHttp;

    /// <summary>Saves process-wide culture and static test hooks.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        this._previousServerControlUrl = ServerControl.LauncherUrlForTests;
        this._previousServerControlToken = ServerControl.HostTokenForTests;
        this._previousBannerUrl = HostUpdateBanner.LauncherUrlForTests;
        this._previousBannerHttp = HostUpdateBanner.HttpForTests;
        this._previousUpdateUrl = HnmoUpdate.LauncherUrlForTests;
        this._previousUpdateHttp = HnmoUpdate.HttpForTests;
    }

    /// <summary>Restores process-wide culture and static test hooks.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
        CultureInfo.CurrentCulture = this._previousCulture;
        ServerControl.LauncherUrlForTests = this._previousServerControlUrl;
        ServerControl.HostTokenForTests = this._previousServerControlToken;
        HostUpdateBanner.LauncherUrlForTests = this._previousBannerUrl;
        HostUpdateBanner.HttpForTests = this._previousBannerHttp;
        HnmoUpdate.LauncherUrlForTests = this._previousUpdateUrl;
        HnmoUpdate.HttpForTests = this._previousUpdateHttp;
    }

    /// <summary>
    /// Verifies <see cref="ServerControl"/> shows only the untrusted-browser card on 401/403 and plain text on 500.
    /// </summary>
    /// <param name="cultureName">UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <param name="statusCode">HTTP status returned by the launcher.</param>
    [TestCase("en", HttpStatusCode.Unauthorized)]
    [TestCase("en", HttpStatusCode.Forbidden)]
    [TestCase("en", HttpStatusCode.InternalServerError)]
    [TestCase("vi", HttpStatusCode.Unauthorized)]
    [TestCase("vi", HttpStatusCode.Forbidden)]
    [TestCase("vi", HttpStatusCode.InternalServerError)]
    public void ServerControlSanitizesLauncherErrorResponses(string cultureName, HttpStatusCode statusCode)
    {
        SetCulture(cultureName);
        ServerControl.LauncherUrlForTests = () => "http://127.0.0.1:18080";
        ServerControl.HostTokenForTests = () => "test-token";

        using var http = new HttpClient(new StaticHandler(_ =>
            new HttpResponseMessage(statusCode)
            {
                Content = new StringContent($$"""{"error":"HTTP {{(int)statusCode}} denied"}""", Encoding.UTF8, "application/json"),
            }));
        using var ctx = new BunitContext();
        ctx.Services.AddLogging();
        ctx.Services.AddSingleton(Mock.Of<IToastService>());
        ctx.ComponentFactories.AddStub<Breadcrumb>();
        ctx.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

        var cut = ctx.Render<ServerControl>(p => p.Add(c => c.Client, http));
        var text = cut.Markup;
        AssertNoForbiddenHttpText(text);

        if (statusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            var card = cut.Find("#server-control-untrusted");
            Assert.That(card.TextContent, Does.Contain(cultureName == "vi" ? TrayGuidanceVi : TrayGuidanceEn));
            Assert.That(cut.FindAll("#server-control-launcher-unavailable"), Is.Empty);
            Assert.That(cut.FindAll("#server-control-error"), Is.Empty);
            Assert.That(cut.FindAll("#server-control-empty"), Is.Empty);
            Assert.That(cut.FindAll("#server-control-stop"), Is.Empty);
        }
        else
        {
            Assert.That(cut.FindAll("#server-control-untrusted"), Is.Empty);
            var error = cut.Find("#server-control-error");
            Assert.That(error.TextContent.Trim(), Is.Not.Empty);
            AssertNoForbiddenHttpText(error.TextContent);
        }
    }

    /// <summary>
    /// Verifies <see cref="StopHnmoPanel"/> shows tray-icon guidance on 401/403 and no raw HTTP codes on 500.
    /// </summary>
    /// <param name="cultureName">UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <param name="statusCode">HTTP status returned by the launcher.</param>
    /// <returns>Async test task.</returns>
    [TestCase("en", HttpStatusCode.Unauthorized)]
    [TestCase("en", HttpStatusCode.Forbidden)]
    [TestCase("en", HttpStatusCode.InternalServerError)]
    [TestCase("vi", HttpStatusCode.Unauthorized)]
    [TestCase("vi", HttpStatusCode.Forbidden)]
    [TestCase("vi", HttpStatusCode.InternalServerError)]
    public async Task StopHnmoPanelSanitizesLauncherErrorResponsesAsync(string cultureName, HttpStatusCode statusCode)
    {
        SetCulture(cultureName);
        var errors = new List<string>();
        var toast = new Mock<IToastService>();
        toast.Setup(t => t.ShowError(It.IsAny<string>(), It.IsAny<string?>()))
            .Callback<string, string?>((msg, _) => errors.Add(msg));

        using var http = new HttpClient(new StaticHandler(_ =>
            new HttpResponseMessage(statusCode)
            {
                Content = new StringContent($$"""{"summaryEn":"Failure (HTTP {{(int)statusCode}}).","summaryVi":"Lỗi (HTTP {{(int)statusCode}})."}""", Encoding.UTF8, "application/json"),
            }));
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(toast.Object);

        var cut = ctx.Render<StopHnmoPanel>(p => p
            .Add(c => c.ShutdownAddress, new Uri("http://127.0.0.1:18080/api/control/shutdown"))
            .Add(c => c.Client, http));

        cut.Find("#server-control-stop-button").Click();
        await cut.InvokeAsync(() => cut.Find("#server-control-stop-yes").Click());

        Assert.That(errors, Has.Count.EqualTo(1));
        AssertNoForbiddenHttpText(errors[0]);
        if (statusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
        {
            Assert.That(errors[0], Is.EqualTo(cultureName == "vi" ? TrayGuidanceVi : TrayGuidanceEn));
        }
        else
        {
            Assert.That(errors[0], Is.Not.Empty);
        }
    }

    /// <summary>
    /// Verifies <see cref="HostUpdateBanner"/> strips raw HTTP status codes from <c>lastError</c> and translates
    /// <c>licence_withdrawn</c> in English and Vietnamese.
    /// </summary>
    /// <param name="cultureName">UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <param name="lastError">Raw error string from launcher state.</param>
    /// <param name="expectedSubstring">Expected plain localized text.</param>
    [TestCase("en", "HTTP 403 licence_withdrawn", "licence was withdrawn")]
    [TestCase("vi", "HTTP 403 licence_withdrawn", "giấy phép máy chủ này đã bị thu hồi")]
    [TestCase("en", "HTTP 401 unauthorized", "update service could not complete this request")]
    [TestCase("vi", "HTTP 401 unauthorized", "dịch vụ cập nhật không hoàn tất được yêu cầu")]
    [TestCase("en", "HTTP 500 internal server error", "update service could not complete this request")]
    [TestCase("vi", "HTTP 500 internal server error", "dịch vụ cập nhật không hoàn tất được yêu cầu")]
    public void HostUpdateBannerSanitizesLastError(string cultureName, string lastError, string expectedSubstring)
    {
        SetCulture(cultureName);
        var json = $$"""{"current":"1.0.5","latest":"1.0.6","releaseDate":"2026-12-14","notesEn":"Fixes.","notesVi":"Sửa lỗi.","phase":"refused","banner":true,"popup":false,"scheduledLocal":"2026-12-14 04:00","deadlineLocal":"2026-12-16 21:00","timeZone":"Australia/Sydney","quietTime":"04:00","attempts":1,"lastError":"{{lastError}}"}""";
        HostUpdateBanner.LauncherUrlForTests = () => "http://127.0.0.1:18480";
        HostUpdateBanner.HttpForTests = new HttpClient(new StaticHandler(_ =>
            new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json"),
            }));

        using var ctx = new BunitContext();
        ctx.AddAuthorization().SetAuthorized("admin").SetPolicies(AdminPolicies.Administrator);
        var banner = ctx.Render<HostUpdateBanner>();
        banner.WaitForAssertion(() => Assert.That(banner.FindAll("#host-update-banner-text"), Has.Count.EqualTo(1)));
        var text = banner.Find("#host-update-banner-text").TextContent;
        Assert.That(text, Does.Contain(expectedSubstring));
        AssertNoForbiddenHttpText(text);
    }

    /// <summary>
    /// Verifies <see cref="HnmoUpdate"/> shows tray-icon guidance on 401/403 instead of a generic failure or raw body.
    /// </summary>
    /// <param name="cultureName">UI culture (<c>en</c> or <c>vi</c>).</param>
    /// <param name="statusCode">HTTP status returned by the launcher.</param>
    [TestCase("en", HttpStatusCode.Unauthorized)]
    [TestCase("en", HttpStatusCode.Forbidden)]
    [TestCase("vi", HttpStatusCode.Unauthorized)]
    [TestCase("vi", HttpStatusCode.Forbidden)]
    public void HnmoUpdateShowsTrayGuidanceOn401And403(string cultureName, HttpStatusCode statusCode)
    {
        SetCulture(cultureName);
        HnmoUpdate.LauncherUrlForTests = () => "http://127.0.0.1:18481";
        HnmoUpdate.HttpForTests = new HttpClient(new StaticHandler(_ =>
            new HttpResponseMessage(statusCode)
            {
                Content = new StringContent($$"""{"error":"HTTP {{(int)statusCode}} denied"}""", Encoding.UTF8, "application/json"),
            }));

        using var ctx = new BunitContext();
        ctx.Renderer.SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", true));
        var cut = ctx.Render<HnmoUpdate>();
        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#hnmo-update-error"), Has.Count.EqualTo(1)));
        var text = cut.Find("#hnmo-update-error").TextContent;
        Assert.That(text, Is.EqualTo(cultureName == "vi" ? TrayGuidanceVi : TrayGuidanceEn));
        AssertNoForbiddenHttpText(text);
    }

    /// <summary>
    /// Static source guard ensuring no user-facing Admin Panel Razor, C#, or resource file formats raw HTTP 4xx/5xx text
    /// outside comments and log calls.
    /// </summary>
    [Test]
    public void AdminPanelSourcesContainNoUserFacingRawHttpErrorStrings()
    {
        var adminPanelRoot = FindRepositoryDirectory("server/src/Web/AdminPanel");
        var repoRoot = FindRepositoryDirectory("server");
        var violations = new List<string>();
        var forbidden = ForbiddenSourcePattern();

        foreach (var file in Directory.EnumerateFiles(adminPanelRoot, "*.*", SearchOption.AllDirectories))
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext is not (".razor" or ".cs" or ".resx"))
            {
                continue;
            }

            if (file.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase)
                || file.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var cleaned = StripCommentsAndLogCalls(File.ReadAllText(file), ext);
            var lines = cleaned.ReplaceLineEndings("\n").Split('\n');
            for (var i = 0; i < lines.Length; i++)
            {
                if (forbidden.IsMatch(lines[i]))
                {
                    var rel = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
                    violations.Add($"{rel}:{i + 1}: {lines[i].Trim()}");
                }
            }
        }

        Assert.That(violations, Is.Empty, "Found raw HTTP status text in Admin Panel:\n" + string.Join('\n', violations));
    }

    private static void SetCulture(string cultureName)
    {
        var culture = CultureInfo.GetCultureInfo(cultureName);
        CultureInfo.CurrentUICulture = culture;
        CultureInfo.CurrentCulture = culture;
    }

    private static void AssertNoForbiddenHttpText(string text)
    {
        Assert.That(ForbiddenRenderedPattern().IsMatch(text), Is.False, $"Forbidden raw HTTP text leaked into UI: {text}");
    }

    private static string StripCommentsAndLogCalls(string source, string ext)
    {
        if (ext == ".resx")
        {
            return XmlCommentPattern().Replace(source, m => BlankKeepingNewlines(m.Value));
        }

        var text = source;
        if (ext == ".razor")
        {
            text = RazorCommentPattern().Replace(text, m => BlankKeepingNewlines(m.Value));
            text = XmlCommentPattern().Replace(text, m => BlankKeepingNewlines(m.Value));
        }

        text = StripSlashCommentsPreservingStrings(text);
        return BlankLogCalls(text);
    }

    private static string BlankKeepingNewlines(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            sb.Append(ch == '\n' ? '\n' : ' ');
        }

        return sb.ToString();
    }

    private static string StripSlashCommentsPreservingStrings(string text)
    {
        var sb = new StringBuilder(text.Length);
        var i = 0;
        while (i < text.Length)
        {
            var c = text[i];
            if (c == '"' || c == '\'')
            {
                var quote = c;
                sb.Append(c);
                i++;
                while (i < text.Length)
                {
                    sb.Append(text[i]);
                    if (text[i] == '\\' && i + 1 < text.Length)
                    {
                        i++;
                        sb.Append(text[i]);
                    }
                    else if (text[i] == quote)
                    {
                        i++;
                        break;
                    }

                    i++;
                }

                continue;
            }

            if (c == '/' && i + 1 < text.Length && text[i + 1] == '/')
            {
                while (i < text.Length && text[i] != '\n')
                {
                    sb.Append(' ');
                    i++;
                }

                continue;
            }

            if (c == '/' && i + 1 < text.Length && text[i + 1] == '*')
            {
                while (i < text.Length && !(text[i] == '*' && i + 1 < text.Length && text[i + 1] == '/'))
                {
                    sb.Append(text[i] == '\n' ? '\n' : ' ');
                    i++;
                }

                if (i + 1 < text.Length)
                {
                    sb.Append("  ");
                    i += 2;
                }

                continue;
            }

            sb.Append(c);
            i++;
        }

        return sb.ToString();
    }

    private static string BlankLogCalls(string text)
    {
        var sb = new StringBuilder(text);
        foreach (System.Text.RegularExpressions.Match match in LogCallStartPattern().Matches(text))
        {
            var depth = 0;
            var i = match.Index + match.Length - 1;
            while (i < text.Length)
            {
                var c = text[i];
                if (c == '"')
                {
                    i++;
                    while (i < text.Length)
                    {
                        if (text[i] == '\\' && i + 1 < text.Length)
                        {
                            i += 2;
                            continue;
                        }

                        if (text[i] == '"')
                        {
                            i++;
                            break;
                        }

                        i++;
                    }

                    continue;
                }

                if (c == '(')
                {
                    depth++;
                }
                else if (c == ')')
                {
                    depth--;
                    if (depth == 0)
                    {
                        i++;
                        break;
                    }
                }

                i++;
            }

            for (var k = match.Index; k < i && k < sb.Length; k++)
            {
                if (sb[k] != '\n')
                {
                    sb[k] = ' ';
                }
            }
        }

        return sb.ToString();
    }

    private static string FindRepositoryDirectory(string relativePath)
    {
        for (var directory = new DirectoryInfo(NUnit.Framework.TestContext.CurrentContext.TestDirectory); directory is not null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, relativePath);
            if (Directory.Exists(candidate) && File.Exists(Path.Combine(directory.FullName, "server", "src", "HNMO.sln")))
            {
                return candidate;
            }
        }

        throw new DirectoryNotFoundException(relativePath);
    }

    [GeneratedRegex(@"\bHTTP\s+[45]\d{2}\b|\b(?:status|code|returned|answered|trả\s+về|trả\s+lời)\s+[45]\d{2}\b", RegexOptions.IgnoreCase)]
    private static partial Regex ForbiddenRenderedPattern();

    [GeneratedRegex(@"\bHTTP\s+[45]\d{2}\b|Launcher\s+returned\s+\{\(int\)|launcher\s+answered\s+\{\(int\)|trả\s+về\s+\{\(int\)|trả\s+lời\s+\{\(int\)", RegexOptions.IgnoreCase)]
    private static partial Regex ForbiddenSourcePattern();

    [GeneratedRegex(@"@\*.*?\*@", RegexOptions.Singleline)]
    private static partial Regex RazorCommentPattern();

    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex XmlCommentPattern();

    [GeneratedRegex(@"\b(?:Log(?:Trace|Debug|Information|Warning|Error|Critical|LauncherUnreachable))\s*\(")]
    private static partial Regex LogCallStartPattern();

    private sealed class StaticHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond(request));
    }
}
