// <copyright file="SaveErrorsShownTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.GameLogic.PlugIns.ItemAuction;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Tests.Mcp;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using NUnit.Framework;

/// <summary>
/// Verifies that admin pages show an error message, keep typed values, avoid showing "saved",
/// and log the exception when saving fails.
/// </summary>
[TestFixture]
public class SaveErrorsShownTests
{
    /// <summary>Hub Brain settings page shows an error, keeps toggled state, shows no Saved badge, and logs.</summary>
    [Test]
    public void HubBrainStatus_SaveFailure_ShowsErrorKeepsTypedValuesAndLogs()
    {
        var tempDir = Directory.CreateTempSubdirectory("hnmo-hub-brain-err-").FullName;
        try
        {
            var errors = new List<string>();
            using var ctx = new BunitContext();
            ctx.JSInterop.Mode = JSRuntimeMode.Loose;
            ctx.Services.AddSingleton<HNMO.Web.Shared.Services.NavigationHistory>();
            ctx.Services.AddSingleton(new HubBrainLaunchpadService(tempDir));
            ctx.Services.AddSingleton<ILogger<HubBrainStatus>>(new RecordingLogger<HubBrainStatus>(errors));

            var cut = ctx.Render<HubBrainStatus>();
            cut.Find("#hub-brain-directory-optin").Change(true);
            cut.Find("#hub-brain-save-btn").Click();

            Assert.That(cut.Find("#hub-brain-save-error").TextContent, Does.Contain("Could not save Hub Brain settings"));
            Assert.That(cut.FindAll("#hub-brain-saved-badge"), Is.Empty);
            Assert.That(cut.Find("#hub-brain-directory-optin").HasAttribute("checked"), Is.True);
            Assert.That(errors.Count, Is.GreaterThanOrEqualTo(1));
        }
        finally
        {
            try
            {
                Directory.Delete(tempDir, true);
            }
            catch
            {
                // Best-effort cleanup.
            }
        }
    }

    /// <summary>Party voice settings page shows an error alert, keeps typed STUN URL, and logs.</summary>
    [Test]
    public void PartyVoiceSettings_SaveFailure_ShowsErrorKeepsTypedValuesAndLogs()
    {
        var errors = new List<string>();
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<HNMO.Web.Shared.Services.NavigationHistory>();
        ctx.Services.AddSingleton<ILogger<PartyVoiceSettings>>(new RecordingLogger<PartyVoiceSettings>(errors));

        var cut = ctx.Render<PartyVoiceSettings>(parameters => parameters
            .Add(p => p.SaveSettingsOverride, _ => throw new IOException("disk full")));

        cut.Find("#party-voice-stun").Change("stun:custom.example:3478");
        cut.Find("#party-voice-save").Click();

        var alert = cut.Find("#party-voice-message");
        Assert.That(alert.ClassList, Does.Contain("alert-danger"));
        Assert.That(alert.TextContent, Does.Contain("Could not save party voice chat settings"));
        Assert.That(alert.TextContent, Does.Not.Contain("Saved"));
        Assert.That(cut.Find("#party-voice-stun").GetAttribute("value"), Is.EqualTo("stun:custom.example:3478"));
        Assert.That(errors.Count, Is.GreaterThanOrEqualTo(1));
    }

    /// <summary>Auction settings page shows an error, keeps typed banned items, sends no success toast, and logs.</summary>
    [Test]
    public async Task Auction_SaveFailure_ShowsErrorKeepsTypedValuesAndLogsAsync()
    {
        var inner = new InMemoryPersistenceContextProvider();
        using (var plugCtx = inner.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(ItemAuctionPlugIn).GUID;
            row.IsActive = false;
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var errors = new List<string>();
        var toast = new Mock<IToastService>();
        var throwOnSave = false;
        var providerMock = new Mock<IPersistenceContextProvider>();
        providerMock.Setup(p => p.CreateNewContext()).Returns(() => throwOnSave ? throw new InvalidOperationException("Simulated database write failure.") : inner.CreateNewContext());
        providerMock.Setup(p => p.CreateNewContext(It.IsAny<HNMO.DataModel.Configuration.GameConfiguration>())).Returns<HNMO.DataModel.Configuration.GameConfiguration>(cfg => throwOnSave ? throw new InvalidOperationException("Simulated database write failure.") : inner.CreateNewContext(cfg));
        providerMock.Setup(p => p.CreateNewTypedContext(It.IsAny<Type>(), It.IsAny<bool>(), It.IsAny<HNMO.DataModel.Configuration.GameConfiguration?>()))
            .Returns<Type, bool, HNMO.DataModel.Configuration.GameConfiguration?>((t, c, cfg) => throwOnSave ? throw new InvalidOperationException("Simulated database write failure.") : inner.CreateNewTypedContext(t, c, cfg));
        providerMock.SetupGet(p => p.RepositoryProvider).Returns(inner.RepositoryProvider);
        var provider = providerMock.Object;

        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton<HNMO.Web.Shared.Services.NavigationHistory>();
        ctx.Services.AddSingleton<IPersistenceContextProvider>(provider);
        ctx.Services.AddSingleton(new PluginWriteOperations(
            provider,
            new Mock<IDataSource<HNMO.DataModel.Configuration.GameConfiguration>>().Object,
            new PlugInManager([], Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, null, null),
            AdminOperationTestServices.CreateExecutor(),
            new AdminChangeConfirmation(TimeProvider.System),
            new AdminWriteSettings { ReadOnly = false }));
        ctx.Services.AddSingleton(toast.Object);
        ctx.Services.AddSingleton<ILogger<Auction>>(new RecordingLogger<Auction>(errors));

        var cut = ctx.Render<Auction>();
        cut.WaitForState(() => cut.FindAll("#auction-banned").Count == 1, TimeSpan.FromSeconds(5));
        cut.Find("#auction-banned").Change("14:13");

        // Arm the failure right before clicking Save.
        throwOnSave = true;
        cut.Find(".save-bar button.btn-primary, button.btn-primary").Click();
        cut.WaitForState(() => cut.FindAll("#auction-save-error").Count == 1, TimeSpan.FromSeconds(5));

        Assert.That(cut.Find("#auction-save-error").TextContent, Does.Contain("Could not save item auction settings"));
        Assert.That(cut.Find("#auction-banned").GetAttribute("value"), Is.EqualTo("14:13"));
        toast.Verify(t => t.ShowSuccess(It.IsAny<string>()), Times.Never);
        toast.Verify(t => t.ShowError(It.IsAny<string>()), Times.Once);
        Assert.That(errors.Count, Is.GreaterThanOrEqualTo(1));
    }

    /// <summary>Dashboard keeps the Banned Words notice visible and sets an error when dismissing fails.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task Index_DismissBannedWordsNotice_Failure_KeepsNoticeAndSetsErrorAsync()
    {
        var inner = new InMemoryPersistenceContextProvider();
        using (var plugCtx = inner.CreateNewTypedContext(typeof(PlugInConfiguration), true))
        {
            var row = plugCtx.CreateNew<PlugInConfiguration>();
            row.TypeId = typeof(HNMO.GameLogic.PlugIns.BannedWords.BannedWordsPlugIn).GUID;
            row.IsActive = true;
            row.CustomConfiguration = "{}";
            await plugCtx.SaveChangesAsync().ConfigureAwait(false);
        }

        var throwing = new Mock<IPersistenceContextProvider>();
        throwing.Setup(p => p.CreateNewTypedContext(It.IsAny<Type>(), It.IsAny<bool>(), It.IsAny<HNMO.DataModel.Configuration.GameConfiguration?>()))
            .Throws(new InvalidOperationException("Simulated read/write failure."));
        throwing.Setup(p => p.CreateNewContext())
            .Throws(new InvalidOperationException("Simulated read/write failure."));

        var services = new ServiceCollection()
            .AddSingleton<IPersistenceContextProvider>(throwing.Object)
            .BuildServiceProvider();

        var warnings = new List<string>();
        var page = new HNMO.Web.AdminPanel.Pages.Index();
        const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        typeof(HNMO.Web.AdminPanel.Pages.Index).GetProperty("ServiceProvider", flags)!.SetValue(page, services);
        typeof(HNMO.Web.AdminPanel.Pages.Index).GetProperty("Logger", flags)!.SetValue(page, new RecordingWarningLogger<HNMO.Web.AdminPanel.Pages.Index>(warnings));
        typeof(HNMO.Web.AdminPanel.Pages.Index).GetField("_showBannedWordsMigrationNotice", flags)!.SetValue(page, true);

        var method = typeof(HNMO.Web.AdminPanel.Pages.Index).GetMethod("DismissBannedWordsNoticeAsync", flags)!;
        await ((Task)method.Invoke(page, null)!).ConfigureAwait(false);

        var stillShown = (bool)typeof(HNMO.Web.AdminPanel.Pages.Index).GetField("_showBannedWordsMigrationNotice", flags)!.GetValue(page)!;
        var error = (string?)typeof(HNMO.Web.AdminPanel.Pages.Index).GetField("_dashboardSaveError", flags)!.GetValue(page);

        Assert.That(stillShown, Is.True);
        Assert.That(error, Does.Contain("Could not save dismissing the Banned Words notice."));
        Assert.That(warnings.Count, Is.GreaterThanOrEqualTo(1));
    }

    private sealed class RecordingWarningLogger<T>(List<string> warnings) : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning)
            {
                warnings.Add(formatter(state, exception));
            }
        }
    }

    private sealed class RecordingLogger<T>(List<string> errors) : ILogger<T>
    {
        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Error)
            {
                errors.Add(formatter(state, exception));
            }
        }
    }
}
