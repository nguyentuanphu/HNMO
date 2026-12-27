// <copyright file="HnmoUpdateProgressTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using Bunit;
using HNMO.Web.AdminPanel.Pages;

/// <summary>
/// i295: while the launcher still checks the installed files against the release, the HNMO version tab says it is
/// preparing the update; it never shows "Downloading 0 changed files (0 MB)" with an empty bar, which looked stuck to the
/// owner on 19 Dec. Once the files are known it shows how many MB of the total are downloaded.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HnmoUpdateProgressTests
{
    private CultureInfo _previousCulture = null!;
    private Func<string>? _previousUrl;
    private TimeSpan? _previousPollInterval;

    /// <summary>Keeps the culture and the launcher address hook of the other tests.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        this._previousUrl = HnmoUpdate.LauncherUrlForTests;
        this._previousPollInterval = GetPollIntervalForTests();
    }

    /// <summary>Puts them back.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
        HnmoUpdate.LauncherUrlForTests = this._previousUrl;
        if (this._previousPollInterval is { } previous)
        {
            SetPollIntervalForTests(previous);
        }
    }

    /// <summary>Before the plan is known: "Preparing the update", in English and Vietnamese, no file count.</summary>
    /// <param name="culture">The page's language.</param>
    /// <param name="expected">The text it shows.</param>
    [TestCase("en", "Preparing the update")]
    [TestCase("vi", "Đang chuẩn bị bản cập nhật")]
    public void BeforeTheFilesAreKnownThePageSaysItIsPreparing(string culture, string expected)
    {
        CultureInfo.CurrentUICulture = new CultureInfo(culture);
        var text = RenderState("""{"current":"1.0.6","latest":"1.0.7","available":true,"state":"downloading","percent":0,"downloadBytes":0,"changedFiles":0,"offerSigned":true,"planned":false,"downloadedBytes":0}""");
        Assert.That(text, Does.Contain(expected));
        Assert.That(text, Does.Not.Contain("0 changed files").And.Not.Contain("0 file đã đổi"));
    }

    /// <summary>Once the files are known: how many change and the MB downloaded of the total.</summary>
    [Test]
    public void OnceTheFilesAreKnownThePageShowsMegabytesDoneOfTotal()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("en");
        var text = RenderState("""{"current":"1.0.6","latest":"1.0.7","available":true,"state":"downloading","percent":20,"downloadBytes":498073600,"changedFiles":478,"offerSigned":true,"planned":true,"downloadedBytes":104857600}""");
        Assert.That(text, Does.Contain("478 changed files"));
        Assert.That(text, Does.Contain("100 of 475 MB"));
    }

    /// <summary>A launcher of an older version sends no "planned": with known files the page still shows them.</summary>
    [Test]
    public void AnOlderLauncherWithoutPlannedStillShowsTheFiles()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("en");
        var text = RenderState("""{"current":"1.0.6","latest":"1.0.7","available":true,"state":"installing","percent":95,"downloadBytes":498073600,"changedFiles":478}""");
        Assert.That(text, Does.Contain("Installing"));
    }

    /// <summary>Owner 23 Dec: the newest version says so, without an error; after a check without an answer the page claims nothing.</summary>
    /// <param name="culture">The page's language.</param>
    /// <param name="isCheckFailed">Whether the check got no answer.</param>
    /// <param name="expected">The text it shows.</param>
    [TestCase("en", false, "This is the latest version.")]
    [TestCase("vi", false, "Đây là bản mới nhất.")]
    [TestCase("en", true, "Couldn't check for a newer version.")]
    [TestCase("vi", true, "Chưa kiểm tra được bản mới.")]
    public void WithoutANewerVersionThePageSaysWhatIsKnown(string culture, bool isCheckFailed, string expected)
    {
        CultureInfo.CurrentUICulture = new CultureInfo(culture);
        var text = RenderState($$"""{"current":"1.0.7","latest":null,"available":false,"state":"idle","percent":0,"checkFailed":{{(isCheckFailed ? "true" : "false")}}}""", isCheckFailed ? "#hnmo-update-unknown" : "#hnmo-update-uptodate");
        Assert.That(text, Does.Contain(expected));
        Assert.That(text, Does.Not.Contain("refused").And.Not.Contain("từ chối"));
        Assert.That(text.Contains("latest version", StringComparison.Ordinal) || text.Contains("Đây là bản mới nhất", StringComparison.Ordinal), Is.EqualTo(!isCheckFailed));
    }

    /// <summary>Done update result messages localize into EN and VI including when Season 6.3 data is still being moved.</summary>
    /// <param name="culture">The page's language.</param>
    /// <param name="messageKey">The update result message key.</param>
    /// <param name="expected">The expected substring.</param>
    /// <param name="expectedAlertClass">Expected Bootstrap alert class.</param>
    [TestCase("en", "updated", "Updated to HNMO 1.0.9.", "alert-success")]
    [TestCase("vi", "updated", "Đã cập nhật lên HNMO 1.0.9.", "alert-success")]
    [TestCase("en", "updatedMovingWorldData", "Season 6.3 data is still being moved into its own database.", "alert-success")]
    [TestCase("vi", "updatedMovingWorldData", "Dữ liệu Season 6.3 vẫn đang được chuyển sang cơ sở dữ liệu riêng.", "alert-success")]
    [TestCase("en", "updatedMoveFailed", "wasn't moved into its own database; see the Seasons page.", "alert-warning")]
    [TestCase("vi", "updatedMoveFailed", "chưa chuyển được sang cơ sở dữ liệu riêng; hãy xem trang Seasons.", "alert-warning")]
    public void DoneResultLocalizesWorldDataMoveStatus(string culture, string messageKey, string expected, string expectedAlertClass)
    {
        CultureInfo.CurrentUICulture = new CultureInfo(culture);
        var (text, className) = RenderElement($$"""{"current":"1.0.9","latest":null,"available":false,"state":"done","percent":100,"message":"raw fallback","messageKey":"{{messageKey}}"}""", "#hnmo-update-last");
        Assert.That(text, Does.Contain(expected));
        Assert.That(text, Does.Not.Contain("raw fallback"));
        Assert.That(className, Does.Contain(expectedAlertClass));
        if (expectedAlertClass == "alert-warning")
        {
            Assert.That(className, Does.Not.Contain("alert-success"));
        }

        if (culture == "vi")
        {
            Assert.That(text, Does.Not.Contain("Updated to").And.Not.Contain("still being moved").And.Not.Contain("wasn't moved"));
        }
    }

    /// <summary>When <c>MessageKey</c> is <c>updatedMovingWorldData</c>, <see cref="HnmoUpdate"/> keeps polling until the move finishes.</summary>
    [Test]
    public void MovingWorldDataResultPollsUntilFinished()
    {
        CultureInfo.CurrentUICulture = new CultureInfo("en");
        SetPollIntervalForTests(TimeSpan.FromMilliseconds(30));
        HnmoUpdate.LauncherUrlForTests = () => "http://127.0.0.1:18481";
        var calls = 0;
        HnmoUpdate.HttpForTests = new HttpClient(new SequenceLauncher(_ =>
        {
            var index = Interlocked.Increment(ref calls);
            return index == 1
                ? """{"current":"1.0.9","latest":null,"available":false,"state":"done","percent":100,"message":"moving","messageKey":"updatedMovingWorldData"}"""
                : """{"current":"1.0.9","latest":null,"available":false,"state":"done","percent":100,"message":"done","messageKey":"updated"}""";
        }));
        try
        {
            using var context = new BunitContext();
            context.Renderer.SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", true));
            var page = context.Render<HnmoUpdate>();
            page.WaitForState(
                () => page.FindAll("#hnmo-update-last").Any(e =>
                    e.TextContent.Contains("Updated to HNMO 1.0.9.", StringComparison.Ordinal)
                    && !e.TextContent.Contains("still being moved", StringComparison.Ordinal)),
                TimeSpan.FromSeconds(5));
            Assert.That(page.Find("#hnmo-update-last").TextContent, Does.Contain("Updated to HNMO 1.0.9.").And.Not.Contain("still being moved"));
            Assert.That(Volatile.Read(ref calls), Is.GreaterThanOrEqualTo(2));
        }
        finally
        {
            HnmoUpdate.HttpForTests = null;
        }
    }

    private static TimeSpan? GetPollIntervalForTests() =>
        typeof(HnmoUpdate).GetProperty("PollIntervalForTests", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)?.GetValue(null) as TimeSpan?;

    private static void SetPollIntervalForTests(TimeSpan value) =>
        typeof(HnmoUpdate).GetProperty("PollIntervalForTests", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic)?.SetValue(null, value);

    private static string RenderState(string json, string element = "#hnmo-update-state")
        => RenderElement(json, element).Text;

    private static (string Text, string ClassName) RenderElement(string json, string element)
    {
        HnmoUpdate.LauncherUrlForTests = () => "http://127.0.0.1:18481";
        HnmoUpdate.HttpForTests = new HttpClient(new OneAnswerLauncher(json));
        try
        {
            using var context = new BunitContext();
            context.Renderer.SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", true));
            var page = context.Render<HnmoUpdate>();
            page.WaitForAssertion(() => Assert.That(page.FindAll(element), Is.Not.Empty, page.Markup), TimeSpan.FromSeconds(10));
            var found = page.Find(element);
            return (found.TextContent, found.ClassName ?? string.Empty);
        }
        finally
        {
            HnmoUpdate.HttpForTests = null;
        }
    }

    /// <summary>A launcher that answers every request with the same JSON.</summary>
    private sealed class OneAnswerLauncher(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/json") });
    }

    /// <summary>A launcher that answers requests sequentially.</summary>
    private sealed class SequenceLauncher(Func<HttpRequestMessage, string> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(respond(request), Encoding.UTF8, "application/json") });
    }
}
