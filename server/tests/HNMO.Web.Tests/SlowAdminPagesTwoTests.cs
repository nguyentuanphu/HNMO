// <copyright file="SlowAdminPagesTwoTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.Persistence;
using HNMO.Persistence.EntityFramework;
using HNMO.Persistence.Initialization.Captions;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// Verifies that <see cref="Captions"/> (<c>/config-captions</c>) and <see cref="HnmoUpdate"/> (<c>/updates</c>)
/// render immediately with a visible progress note before their background comparison/update check finishes.
/// </summary>
[TestFixture]
public class SlowAdminPagesTwoTests
{
    private CultureInfo? _previousCulture;
    private Func<string>? _previousUpdateUrl;
    private HttpClient? _previousUpdateHttp;

    /// <summary>Saves culture and <see cref="HnmoUpdate"/> test hooks.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._previousUpdateUrl = HnmoUpdate.LauncherUrlForTests;
        this._previousUpdateHttp = HnmoUpdate.HttpForTests;
    }

    /// <summary>Restores culture and <see cref="HnmoUpdate"/> test hooks.</summary>
    [TearDown]
    public void TearDown()
    {
        if (this._previousCulture is not null)
        {
            CultureInfo.CurrentUICulture = this._previousCulture;
        }

        HnmoUpdate.LauncherUrlForTests = this._previousUpdateUrl;
        HnmoUpdate.HttpForTests = this._previousUpdateHttp;
    }

    /// <summary>
    /// Verifies <see cref="Captions"/> renders immediately with <c>#captions-comparing-note</c>
    /// before <see cref="ConfigurationCaptionService.CompareAsync"/> completes.
    /// </summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task CaptionsPageRendersImmediatelyWithComparingNoteBeforeComparisonEndsAsync()
    {
        var compareGate = new TaskCompletionSource<IEnumerable<GameConfiguration>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var configId = Guid.NewGuid();

        var contextProvider = new Mock<IMigratableDatabaseContextProvider>();
        contextProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        contextProvider.Setup(p => p.DatabaseExistsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        contextProvider.Setup(p => p.IsDatabaseUpToDateAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var configurationContext = new Mock<IConfigurationContext>();
        configurationContext.Setup(c => c.GetDefaultGameConfigurationIdAsync(It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<Guid?>(configId));
        contextProvider.Setup(p => p.CreateNewConfigurationContext()).Returns(configurationContext.Object);

        var readContext = new Mock<IContext>();
        readContext.Setup(c => c.GetAsync<GameConfiguration>(It.IsAny<CancellationToken>()))
            .Returns(() => new ValueTask<IEnumerable<GameConfiguration>>(compareGate.Task));
        contextProvider.Setup(p => p.CreateNewContext()).Returns(readContext.Object);

        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        using var bunit = new BunitContext();
        bunit.Services.AddSingleton<IPersistenceContextProvider>(contextProvider.Object);
        bunit.Services.AddSingleton(new SetupService(contextProvider.Object, plugInManager));
        bunit.Services.AddSingleton(new ConfigurationCaptionService(contextProvider.Object, plugInManager, NullLoggerFactory.Instance));
        bunit.Services.AddSingleton<NavigationHistory>();
        bunit.Renderer.SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", true));

        var cut = bunit.Render<Captions>();

        // Before CompareAsync completes, the page is already rendered with the visible comparing note.
        Assert.That(cut.FindAll("#captions-comparing-note"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("details"), Has.Count.GreaterThanOrEqualTo(1));

        var cfg = new Mock<GameConfiguration>();
        cfg.SetupAllProperties();
        cfg.Setup(c => c.Maps).Returns([]);
        cfg.Setup(c => c.Items).Returns([]);
        cfg.Setup(c => c.Skills).Returns([]);
        cfg.Setup(c => c.Monsters).Returns([]);
        cfg.Setup(c => c.CharacterClasses).Returns([]);
        cfg.Setup(c => c.PlugInConfigurations).Returns([]);
        cfg.Setup(c => c.Attributes).Returns([]);
        cfg.Setup(c => c.MagicEffects).Returns([]);
        cfg.Setup(c => c.DropItemGroups).Returns([]);
        cfg.Setup(c => c.ItemOptions).Returns([]);
        cfg.Setup(c => c.ItemSetGroups).Returns([]);
        cfg.Setup(c => c.ItemOptionCombinationBonuses).Returns([]);
        cfg.Setup(c => c.MasterSkillRoots).Returns([]);
        cfg.Setup(c => c.MiniGameDefinitions).Returns([]);
        compareGate.SetResult([cfg.Object]);
        await Task.Delay(200).ConfigureAwait(false);

        cut.WaitForAssertion(() => Assert.That(cut.FindAll("#captions-comparing-note"), Is.Empty, cut.Markup), TimeSpan.FromSeconds(15));
        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>
    /// Verifies <see cref="HnmoUpdate"/> renders immediately with <c>#hnmo-update-checking</c>
    /// before the launcher HTTP check returns.
    /// </summary>
    [Test]
    public async Task HnmoUpdateRendersImmediatelyWithCheckingNoteBeforeCheckEndsAsync()
    {
        var checkGate = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        HnmoUpdate.LauncherUrlForTests = () => "http://127.0.0.1:18481";
        HnmoUpdate.HttpForTests = new HttpClient(new PendingHandler(checkGate.Task));

        using var bunit = new BunitContext();
        bunit.Renderer.SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Server", true));
        var cut = bunit.Render<HnmoUpdate>();

        Assert.That(cut.FindAll("#hnmo-update-card"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("#hnmo-update-current"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("#hnmo-update-checking"), Has.Count.EqualTo(1));

        checkGate.SetResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent(
                """{"current":"1.0.0","latest":"1.0.0","notes":null,"available":false,"state":"idle","percent":0,"message":null,"downloadBytes":0,"changedFiles":0}""",
                Encoding.UTF8,
                "application/json"),
        });

        await Task.Delay(50).ConfigureAwait(false);

        cut.WaitForAssertion(() =>
        {
            Assert.That(cut.FindAll("#hnmo-update-checking"), Is.Empty, cut.Markup);
            Assert.That(cut.FindAll("#hnmo-update-error"), Is.Empty, cut.Markup);
            Assert.That(cut.FindAll("#hnmo-update-uptodate"), Has.Count.EqualTo(1), cut.Markup);
        }, TimeSpan.FromSeconds(5));
    }

    /// <summary>
    /// Verifies the non-interactive prerender pass of <see cref="Captions"/> shows the comparing note
    /// without starting <see cref="ConfigurationCaptionService.CompareAsync"/>.
    /// </summary>
    [Test]
    public void CaptionsPagePrerenderDoesNotStartComparison()
    {
        var contextProvider = new Mock<IMigratableDatabaseContextProvider>();
        contextProvider.Setup(p => p.CanConnectToDatabaseAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        contextProvider.Setup(p => p.DatabaseExistsAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);
        contextProvider.Setup(p => p.IsDatabaseUpToDateAsync(It.IsAny<CancellationToken>())).ReturnsAsync(true);

        var configurationContext = new Mock<IConfigurationContext>();
        configurationContext.Setup(c => c.GetDefaultGameConfigurationIdAsync(It.IsAny<CancellationToken>()))
            .Returns(new ValueTask<Guid?>(Guid.NewGuid()));
        contextProvider.Setup(p => p.CreateNewConfigurationContext()).Returns(configurationContext.Object);

        var readContext = new Mock<IContext>();
        contextProvider.Setup(p => p.CreateNewContext()).Returns(readContext.Object);

        var plugInManager = new PlugInManager(null, NullLoggerFactory.Instance, null, null);
        using var bunit = new BunitContext();
        bunit.Services.AddSingleton<IPersistenceContextProvider>(contextProvider.Object);
        bunit.Services.AddSingleton(new SetupService(contextProvider.Object, plugInManager));
        bunit.Services.AddSingleton(new ConfigurationCaptionService(contextProvider.Object, plugInManager, NullLoggerFactory.Instance));
        bunit.Services.AddSingleton<NavigationHistory>();
        bunit.Renderer.SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Static", false));

        var cut = bunit.Render<Captions>();

        Assert.That(cut.FindAll("#captions-comparing-note"), Has.Count.EqualTo(1));
        readContext.Verify(c => c.GetAsync<GameConfiguration>(It.IsAny<CancellationToken>()), Times.Never);
    }

    /// <summary>
    /// Verifies the non-interactive prerender pass of <see cref="HnmoUpdate"/> shows the checking note
    /// without calling the launcher endpoint.
    /// </summary>
    [Test]
    public void HnmoUpdatePrerenderDoesNotCallLauncher()
    {
        var calls = 0;
        HnmoUpdate.LauncherUrlForTests = () => "http://127.0.0.1:18481";
        HnmoUpdate.HttpForTests = new HttpClient(new CountingHandler(() => Interlocked.Increment(ref calls)));

        using var bunit = new BunitContext();
        bunit.Renderer.SetRendererInfo(new Microsoft.AspNetCore.Components.RendererInfo("Static", false));
        var cut = bunit.Render<HnmoUpdate>();

        Assert.That(cut.FindAll("#hnmo-update-checking"), Has.Count.EqualTo(1));
        Assert.That(calls, Is.Zero);
    }

    private sealed class PendingHandler(Task<HttpResponseMessage> responseTask) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => responseTask;
    }

    private sealed class CountingHandler(Action onCall) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            onCall();
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }
}
