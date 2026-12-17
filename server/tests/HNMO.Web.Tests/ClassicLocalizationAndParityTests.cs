// <copyright file="ClassicLocalizationAndParityTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.Resources;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Persistence.Initialization.Properties;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Properties;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;
using HNMO.Web.Tests.NetworkAnalyzer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// C5 tests verifying that Classic 0.97d strings remain EN/VI-only (no German or Chinese satellite additions),
/// fall back cleanly to English when <see cref="CultureInfo.CurrentUICulture"/> is <c>de</c> or <c>zh-CN</c>,
/// resolve in Vietnamese for <c>vi</c>, and keep Classic realm feature parity enabled on server initialization.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ClassicLocalizationAndParityTests
{
    private CultureInfo? _previousUiCulture;

    /// <summary>Saves current UI culture.</summary>
    [SetUp]
    public void SetUp() => this._previousUiCulture = CultureInfo.CurrentUICulture;

    /// <summary>Restores UI culture.</summary>
    [TearDown]
    public void TearDown() => CultureInfo.CurrentUICulture = this._previousUiCulture!;

    /// <summary>
    /// Drops all Classic German/Chinese resource additions (keeping EN and VI only) and verifies Classic
    /// initialization plus Admin UI render cleanly with English fallback when UI culture is <c>de</c> or <c>zh-CN</c>.
    /// </summary>
    /// <returns>The test task.</returns>
    [Test]
    public async Task ClassicResources_OmitGermanAndChineseEntries_AndFallBackToEnglishCleanlyAsync()
    {
        var pluginManager = new ResourceManager(typeof(PlugInResources));
        var adminManager = new ResourceManager(typeof(Resources));

        foreach (var droppedCultureName in new[] { "de", "zh-CN" })
        {
            var droppedCulture = CultureInfo.GetCultureInfo(droppedCultureName);
            using var pluginSet = pluginManager.GetResourceSet(droppedCulture, createIfNotExists: true, tryParents: false);
            using var adminSet = adminManager.GetResourceSet(droppedCulture, createIfNotExists: true, tryParents: false);

            Assert.Multiple(() =>
            {
                Assert.That(pluginSet?.GetString("DataInitialization097d_Name"), Is.Null, $"PlugInResources.{droppedCultureName} must omit Classic DataInitialization097d_Name.");
                Assert.That(pluginSet?.GetString("DataInitialization097d_Description"), Is.Null, $"PlugInResources.{droppedCultureName} must omit Classic DataInitialization097d_Description.");
                Assert.That(adminSet?.GetString("ClassicButton"), Is.Null, $"Resources.{droppedCultureName} must omit ClassicButton.");
                Assert.That(adminSet?.GetString("ClassicButtonHint"), Is.Null, $"Resources.{droppedCultureName} must omit ClassicButtonHint.");
                Assert.That(adminSet?.GetString("ClassicOff"), Is.Null, $"Resources.{droppedCultureName} must omit ClassicOff.");
                Assert.That(adminSet?.GetString("ClassicEnabledHint"), Is.Null, $"Resources.{droppedCultureName} must omit ClassicEnabledHint.");
            });

            CultureInfo.CurrentUICulture = droppedCulture;
            Assert.Multiple(() =>
            {
                Assert.That(PlugInResources.DataInitialization097d_Name, Is.Not.Null.And.Not.Empty);
                Assert.That(PlugInResources.DataInitialization097d_Description, Is.Not.Null.And.Not.Empty);
                Assert.That(Resources.ClassicButton, Is.EqualTo("Classic 0.97d"));
                Assert.That(Resources.ContentActivationClassicTitle, Is.EqualTo("Classic content"));
            });

            // Classic initialization and Classic ContentActivation Admin page boot cleanly with de / zh-CN culture.
            var persistence = new InMemoryPersistenceContextProvider();
            var initializer = new HNMO.Persistence.Initialization.Version097d.DataInitialization(persistence, NullLoggerFactory.Instance);
            await initializer.CreateInitialDataAsync(1, false).ConfigureAwait(false);

            using var ctx = persistence.CreateNewContext();
            var config = (await ctx.GetAsync<GameConfiguration>().ConfigureAwait(false)).Single();
            Assert.That(config.MaximumMasterLevel, Is.Zero);
            Assert.That(config.CharacterClasses.Where(c => c.IsActive).Select(c => (int)c.Number).Distinct().OrderBy(x => x).ToArray(),
                Is.EqualTo(new[] { 0, 2, 4, 6, 8, 10, 12 }),
                "Classic 0.97d enables only DW/DK/Elf/MG (+ 2nd evolutions) and hides DL/SUM/RF.");

            var source = new Mock<IDataSource<GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);
            var operations = new ContentActivationOperations(persistence, source.Object, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings());
            using var bunit = new BunitContext();
            bunit.JSInterop.Mode = JSRuntimeMode.Loose;
            bunit.Services.AddSingleton(operations);
            bunit.Services.AddSingleton<IModalService>(new TestModalService(true));
            bunit.Services.AddSingleton(Mock.Of<IToastService>());
            bunit.Services.AddSingleton(Mock.Of<ILogger<ContentActivation>>());
            bunit.Services.AddSingleton<LoadingOverlayService>();
            bunit.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();

            var cut = bunit.Render<ContentActivation>(p => p.Add(c => c.ClassicModeOverride, true));
            cut.WaitForState(() => cut.Markup.Contains("Classic content"), TimeSpan.FromSeconds(15));
            Assert.That(cut.Markup, Does.Contain("Classic content"), $"Classic UI in {droppedCultureName} must fall back cleanly to English.");
        }

        // Vietnamese must stay complete and localized.
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        Assert.Multiple(() =>
        {
            Assert.That(Resources.ContentActivationClassicTitle, Is.EqualTo("Nội dung Classic"));
            Assert.That(Resources.ClassicButton, Is.Not.Null.And.Not.Empty);
        });
    }
}
