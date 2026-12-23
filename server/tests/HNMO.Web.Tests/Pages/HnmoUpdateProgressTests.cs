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

    /// <summary>Keeps the culture and the launcher address hook of the other tests.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        this._previousUrl = HnmoUpdate.LauncherUrlForTests;
    }

    /// <summary>Puts them back.</summary>
    [TearDown]
    public void TearDown()
    {
        CultureInfo.CurrentUICulture = this._previousCulture;
        HnmoUpdate.LauncherUrlForTests = this._previousUrl;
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

    /// <summary>A tester (i366) sees that an offered or running version is a test version; nobody else sees the words.</summary>
    /// <param name="culture">The page's language.</param>
    /// <param name="expected">The words.</param>
    [TestCase("en", "test version")]
    [TestCase("vi", "bản thử nghiệm")]
    public void ATestVersionIsNamedAsOne(string culture, string expected)
    {
        CultureInfo.CurrentUICulture = new CultureInfo(culture);
        const string Offered = """{"current":"1.0.9","latest":"1.0.10","available":true,"state":"idle","testVersion":TEST}""";
        Assert.That(RenderState(Offered.Replace("TEST", "true", StringComparison.Ordinal), "#hnmo-update-test"), Is.EqualTo(expected));
        Assert.That(RenderState(Offered.Replace("TEST", "false", StringComparison.Ordinal), "#hnmo-update-card"), Does.Not.Contain(expected));
        Assert.That(RenderState("""{"current":"1.0.10","latest":null,"available":false,"state":"idle","currentIsTest":true}""", "#hnmo-update-current-test"), Is.EqualTo(expected));
    }

    private static string RenderState(string json, string element = "#hnmo-update-state")
    {
        HnmoUpdate.LauncherUrlForTests = () => "http://127.0.0.1:18481";
        HnmoUpdate.HttpForTests = new HttpClient(new OneAnswerLauncher(json));
        try
        {
            using var context = new BunitContext();
            var page = context.Render<HnmoUpdate>();
            page.WaitForAssertion(() => Assert.That(page.FindAll(element), Is.Not.Empty, page.Markup), TimeSpan.FromSeconds(10));
            return page.Find(element).TextContent;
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
}
