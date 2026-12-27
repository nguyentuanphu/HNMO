// <copyright file="LoggingConfigurationPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Threading;
using Bunit;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.Mcp;

/// <summary>
/// Tests for the <see cref="LoggingConfiguration"/> page.
/// </summary>
/// <remarks>
/// The page loads the configuration file asynchronously. When the tests interact with it right after
/// the content appeared, the page may still finish its initialization, and the event is handled after
/// <c>Click</c> or <c>Change</c> returned. So the tests wait for the result of each interaction.
/// </remarks>
[TestFixture]
[NonParallelizable]
public class LoggingConfigurationPageTests
{
    private BunitContext _context = null!;
    private Mock<IToastService> _toastService = null!;
    private CultureInfo _previousUiCulture = null!;
    private bool _previousIsHostingEmbedded;
    private string _filePath = string.Empty;

    /// <summary>
    /// Sets up the test context with a configuration file.
    /// </summary>
    [SetUp]
    public void SetUp()
    {
        this._previousUiCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._previousIsHostingEmbedded = AdminPanelEnvironment.IsHostingEmbedded;
        AdminPanelEnvironment.IsHostingEmbedded = true;

        this._filePath = Path.GetTempFileName();
        File.WriteAllText(this._filePath, """{ "Serilog": { "MinimumLevel": { "Default": "Information", "Override": { "Microsoft": "Fatal" } } } }""");

        this._toastService = new Mock<IToastService>();
        this._context = new BunitContext();
        this._context.Services.AddSingleton(AdminOperationTestServices.CreateExecutor());
        this._context.Services.AddSingleton(new LoggingConfigurationService(this._filePath));
        this._context.Services.AddSingleton(this._toastService.Object);
        this._context.Services.AddSingleton(Mock.Of<ILogger<LoggingConfiguration>>());
        this._context.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
    }

    /// <summary>
    /// Restores the environment and deletes the configuration file.
    /// </summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        File.Delete(this._filePath);
        AdminPanelEnvironment.IsHostingEmbedded = this._previousIsHostingEmbedded;
        CultureInfo.CurrentUICulture = this._previousUiCulture;
    }

    /// <summary>
    /// The levels which are changed in the page are saved to the file.
    /// </summary>
    [Test]
    public void SavesChangedLevels()
    {
        var cut = this._context.Render<LoggingConfiguration>();
        cut.WaitForState(() => cut.FindAll("#defaultLogLevel").Count > 0);
        Assert.That(cut.Find("#defaultLogLevel").GetAttribute("value"), Is.EqualTo("Information"));

        cut.Find("#defaultLogLevel").Change("Debug");
        cut.WaitForState(() => cut.Find("#defaultLogLevel").GetAttribute("value") == "Debug");
        cut.Find("#logging-add").Click();
        cut.WaitForState(() => cut.FindAll(".part-source").Count == 2);
        cut.FindAll(".part-source")[1].Change("HNMO.GameLogic");
        cut.WaitForState(() => cut.FindAll(".part-source")[1].GetAttribute("value") == "HNMO.GameLogic");
        cut.FindAll(".part-level")[1].Change("Verbose");
        cut.WaitForState(() => cut.FindAll(".part-level")[1].GetAttribute("value") == "Verbose");
        cut.Find("#logging-save").Click();

        cut.WaitForAssertion(() => this._toastService.Verify(t => t.ShowSuccess(Resources.LoggingConfigurationSaved, null)));
        var minimumLevel = JsonNode.Parse(File.ReadAllText(this._filePath))!["Serilog"]!["MinimumLevel"]!;
        Assert.That(minimumLevel["Default"]?.ToString(), Is.EqualTo("Debug"));
        Assert.That(minimumLevel["Override"]?["Microsoft"]?.ToString(), Is.EqualTo("Fatal"));
        Assert.That(minimumLevel["Override"]?["HNMO.GameLogic"]?.ToString(), Is.EqualTo("Verbose"));
    }

    /// <summary>
    /// The page names the parts and levels in plain words, and says which parts write a lot.
    /// </summary>
    /// <param name="language">The language.</param>
    /// <param name="row">The expected line.</param>
    /// <param name="normal">A part of the expected sentence at normal levels.</param>
    /// <param name="detailed">A part of the expected sentence with extra details.</param>
    [TestCase("en", "The web server below the admin panel: Only what stops the server", "normal size", "fill the disk: The web server below the admin panel.")]
    [TestCase("vi", "Máy chủ web của trang quản trị: Chỉ lỗi làm dừng máy chủ", "mức bình thường", "đầy ổ đĩa: Máy chủ web của trang quản trị.")]
    public void SaysInPlainWordsWhatIsWritten(string language, string row, string normal, string detailed)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var cut = this._context.Render<LoggingConfiguration>();
        cut.WaitForState(() => cut.FindAll(".part-level").Count == 1);
        Assert.That(cut.Find(".edit-row__text strong").TextContent, Is.EqualTo(row));
        Assert.That(cut.Find("#logging-summary").TextContent, Does.Contain(normal));

        cut.Find(".part-level").Change("Debug");
        cut.WaitForAssertion(() => Assert.That(cut.Find("#logging-summary").TextContent, Does.Contain(detailed)));
    }

    /// <summary>
    /// An override without a source is not saved.
    /// </summary>
    [Test]
    public void DoesNotSaveOverrideWithoutSource()
    {
        var content = File.ReadAllText(this._filePath);
        var cut = this._context.Render<LoggingConfiguration>();
        cut.WaitForState(() => cut.FindAll(".part-source").Count == 1);

        cut.Find("#logging-add").Click();
        cut.WaitForState(() => cut.FindAll(".part-source").Count == 2);
        cut.Find("#logging-save").Click();

        cut.WaitForAssertion(() => this._toastService.Verify(t => t.ShowError(Resources.LogLevelOverridesInvalid, null)));
        Assert.That(File.ReadAllText(this._filePath), Is.EqualTo(content));
    }

    /// <summary>
    /// Invalid JSON in the advanced editor is not saved.
    /// </summary>
    [Test]
    public void DoesNotSaveInvalidJson()
    {
        var content = File.ReadAllText(this._filePath);
        var cut = this._context.Render<LoggingConfiguration>();
        cut.WaitForState(() => cut.FindAll("#defaultLogLevel").Count > 0);
        cut.Find("#logging-as-text").Click();
        cut.WaitForState(() => cut.FindAll("textarea").Count > 0 && !cut.Find("#logging-save").HasAttribute("disabled"));
        cut.Find("textarea").Change("{ \"MinimumLevel\": ");
        cut.WaitForState(() => cut.Find("textarea").GetAttribute("value") == "{ \"MinimumLevel\": ");
        cut.Find("#logging-save").Click();

        cut.WaitForAssertion(() => this._toastService.Verify(t => t.ShowError(It.Is<string>(m => m.StartsWith("The JSON is invalid")), null)));
        Assert.That(File.ReadAllText(this._filePath), Is.EqualTo(content));
    }

    /// <summary>i326: remote admins see only the logging config file name, while host computer sees full path only in <c>&lt;details&gt;</c>.</summary>
    /// <param name="isHost">Whether the request originates from the host computer.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void ConfigurationFilePathIsHiddenFromRemoteAdminsAndBehindDetailsOnHost(bool isHost)
    {
        var parentDir = Path.Combine(Path.GetTempPath(), $"hnmo-logging-secret-{Guid.NewGuid():N}");
        Directory.CreateDirectory(parentDir);
        var configPath = Path.Combine(parentDir, "appsettings.log.json");
        File.WriteAllText(configPath, """{ "Serilog": { "MinimumLevel": { "Default": "Information" } } }""");
        try
        {
            var http = new Microsoft.AspNetCore.Http.DefaultHttpContext();
            http.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
            http.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost", 8095);
            if (!isHost)
            {
                http.Request.Headers["X-Forwarded-For"] = "203.0.113.10";
            }

            using var ctx = new BunitContext();
            ctx.Services.AddSingleton(AdminOperationTestServices.CreateExecutor());
            ctx.Services.AddSingleton(new LoggingConfigurationService(configPath));
            ctx.Services.AddSingleton(Mock.Of<IToastService>());
            ctx.Services.AddSingleton(Mock.Of<ILogger<LoggingConfiguration>>());
            ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(new Microsoft.AspNetCore.Http.HttpContextAccessor { HttpContext = http });
            ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

            var cut = ctx.Render<LoggingConfiguration>();
            cut.WaitForState(() => cut.FindAll("#logging-config-description").Count > 0);

            Assert.That(cut.Find("#logging-config-description").TextContent, Does.Contain("appsettings.log.json").And.Not.Contain(parentDir));
            if (isHost)
            {
                var details = cut.Find("#logging-config-path-details");
                Assert.That(details.QuerySelector("summary")!.TextContent, Is.EqualTo("Show details"));
                Assert.That(details.QuerySelector("code")!.TextContent, Is.EqualTo(configPath));
            }
            else
            {
                Assert.Multiple(() =>
                {
                    Assert.That(cut.Markup, Does.Not.Contain(parentDir));
                    Assert.That(cut.Markup, Does.Not.Contain(configPath));
                    Assert.That(cut.FindAll("#logging-config-path-details"), Is.Empty);
                });
            }
        }
        finally
        {
            if (Directory.Exists(parentDir))
            {
                Directory.Delete(parentDir, recursive: true);
            }
        }
    }

    /// <summary>i326: remote admins do not see parent directory segments in <c>IOException</c> load errors.</summary>
    [Test]
    public void RemoteLoadIoErrorScrubsFullPathFromAlert()
    {
        var parentDir = Path.Combine(Path.GetTempPath(), $"hnmo-logging-io-{Guid.NewGuid():N}");
        var lockedPath = Path.Combine(parentDir, "appsettings.log.json");
        Directory.CreateDirectory(parentDir);
        File.WriteAllText(lockedPath, """{ "Serilog": { "MinimumLevel": { "Default": "Information" } } }""");
        try
        {
            using var fileLock = new FileStream(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var http = new Microsoft.AspNetCore.Http.DefaultHttpContext();
            http.Connection.RemoteIpAddress = System.Net.IPAddress.Loopback;
            http.Request.Host = new Microsoft.AspNetCore.Http.HostString("localhost", 8095);
            http.Request.Headers["X-Forwarded-For"] = "203.0.113.10";

            using var ctx = new BunitContext();
            ctx.Services.AddSingleton(AdminOperationTestServices.CreateExecutor());
            ctx.Services.AddSingleton(new LoggingConfigurationService(lockedPath));
            ctx.Services.AddSingleton(Mock.Of<IToastService>());
            ctx.Services.AddSingleton(Mock.Of<ILogger<LoggingConfiguration>>());
            ctx.Services.AddSingleton<Microsoft.AspNetCore.Http.IHttpContextAccessor>(new Microsoft.AspNetCore.Http.HttpContextAccessor { HttpContext = http });
            ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

            var cut = ctx.Render<LoggingConfiguration>();
            cut.WaitForState(() => cut.FindAll("#logging-load-error").Count > 0);
            Assert.Multiple(() =>
            {
                Assert.That(cut.Find("#logging-load-error").TextContent, Does.Contain("appsettings.log.json"));
                Assert.That(cut.Markup, Does.Not.Contain(parentDir));
                Assert.That(cut.Markup, Does.Not.Contain(lockedPath));
                Assert.That(cut.FindAll("#logging-load-error-details"), Is.Empty);
            });
        }
        finally
        {
            if (Directory.Exists(parentDir))
            {
                Directory.Delete(parentDir, recursive: true);
            }
        }
    }

    /// <summary>Switching to JSON text view waits until reload finishes before rendering the textarea so in-flight loads cannot overwrite edits.</summary>
    /// <returns>The async test task.</returns>
    [Test]
    public async Task SwitchViewToJson_WaitsForLoadBeforeRenderingTextareaSoEditsAreNotOverwrittenAsync()
    {
        var secondLoadEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var allowSecondLoadToFinish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var loadCount = 0;
        var delayedService = new DelayedLoadLoggingConfigurationService(
            this._filePath,
            async ct =>
            {
                if (Interlocked.Increment(ref loadCount) == 2)
                {
                    secondLoadEntered.TrySetResult();
                    await allowSecondLoadToFinish.Task.WaitAsync(ct).ConfigureAwait(false);
                }
            });

        var toastService = new Mock<IToastService>();
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(AdminOperationTestServices.CreateExecutor());
        ctx.Services.AddSingleton<LoggingConfigurationService>(delayedService);
        ctx.Services.AddSingleton(toastService.Object);
        ctx.Services.AddSingleton(Mock.Of<ILogger<LoggingConfiguration>>());
        ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

        var cut = ctx.Render<LoggingConfiguration>();
        cut.WaitForState(() => cut.FindAll("#defaultLogLevel").Count > 0);

        cut.Find("#logging-as-text").Click();
        await secondLoadEntered.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);

        Assert.That(cut.FindAll("textarea"), Is.Empty, "Textarea must not render before SwitchViewAsync's LoadAsync completes.");
        Assert.That(cut.Find("#logging-as-text").HasAttribute("disabled"), Is.True);
        Assert.That(cut.Find("#logging-save").HasAttribute("disabled"), Is.True);

        allowSecondLoadToFinish.TrySetResult();
        cut.WaitForState(() => cut.FindAll("textarea").Count > 0 && !cut.Find("#logging-save").HasAttribute("disabled"));

        cut.Find("textarea").Change("{ \"MinimumLevel\": ");
        cut.WaitForState(() => cut.Find("textarea").GetAttribute("value") == "{ \"MinimumLevel\": ");
        cut.Find("#logging-save").Click();

        cut.WaitForAssertion(() => toastService.Verify(t => t.ShowError(It.Is<string>(m => m.StartsWith("The JSON is invalid")), null)));
    }

    private sealed class DelayedLoadLoggingConfigurationService(string filePath, Func<CancellationToken, Task> onBeforeLoad)
        : LoggingConfigurationService(filePath)
    {
        public override async ValueTask<LoggingSettings> LoadAsync(CancellationToken cancellationToken = default)
        {
            await onBeforeLoad(cancellationToken).ConfigureAwait(false);
            return await base.LoadAsync(cancellationToken).ConfigureAwait(false);
        }
    }
}
