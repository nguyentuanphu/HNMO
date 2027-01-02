// <copyright file="ServerControlUnreachableTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Bunit;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;

/// <summary>
/// Verifies U6: when the local launcher cannot be reached (<c>ResolveLauncherBaseUrl() is null</c>),
/// <see cref="ServerControl"/> logs why and renders an EN/VI explanation instead of a silent empty page.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class ServerControlUnreachableTests
{
    /// <summary>Verifies EN/VI explanation banner and warning log when launcher URL is missing.</summary>
    [TestCase("en", "launcher", HostSettingsStore.LauncherWebPortVariableName)]
    [TestCase("vi", "trình khởi chạy", HostSettingsStore.LauncherWebPortVariableName)]
    public void RendersExplanationCardAndLogsWarningWhenLauncherUrlIsMissing(string cultureName, string expectedWord, string expectedEnvVar)
    {
        var prevCulture = CultureInfo.CurrentUICulture;
        var prevUrl = ServerControl.LauncherUrlForTests;
        var prevEnv = Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName);
        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentUICulture = culture;
            CultureInfo.CurrentCulture = culture;
            ServerControl.LauncherUrlForTests = null;
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, null);

            var spyLogger = new ListLogger();
            using var ctx = new BunitContext();
            ctx.Services.AddSingleton(Mock.Of<IToastService>());
            ctx.Services.AddSingleton<ILogger<ServerControl>>(spyLogger);
            ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            ctx.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

            var page = ctx.Render<ServerControl>();
            var notice = page.Find("#server-control-launcher-unavailable");
            Assert.That(notice.TextContent, Does.Contain(expectedWord).IgnoreCase);
            Assert.That(notice.TextContent, Does.Not.Contain(expectedEnvVar));
            Assert.That(
                spyLogger.Entries,
                Has.Some.Matches<(LogLevel Level, string Message)>(e =>
                    e.Level == LogLevel.Warning
                    && e.Message.Contains(expectedEnvVar, StringComparison.Ordinal)));
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevCulture;
            CultureInfo.CurrentCulture = prevCulture;
            ServerControl.LauncherUrlForTests = prevUrl;
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, prevEnv);
        }
    }

    /// <summary>Verifies EN/VI explanation banner and warning log when launcher URL is configured but unreachable.</summary>
    [TestCase("en", "launcher", HostSettingsStore.LauncherWebPortVariableName)]
    [TestCase("vi", "trình khởi chạy", HostSettingsStore.LauncherWebPortVariableName)]
    public void RendersExplanationCardAndLogsWarningWhenLauncherUrlIsConfiguredButUnreachable(string cultureName, string expectedWord, string expectedEnvVar)
    {
        var prevCulture = CultureInfo.CurrentUICulture;
        var prevUrl = ServerControl.LauncherUrlForTests;
        var prevEnv = Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName);
        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentUICulture = culture;
            CultureInfo.CurrentCulture = culture;
            ServerControl.LauncherUrlForTests = () => "http://127.0.0.1:59999";

            var spyLogger = new ListLogger();
            using var http = new System.Net.Http.HttpClient(new FailingHandler());
            using var ctx = new BunitContext();
            ctx.Services.AddSingleton(Mock.Of<IToastService>());
            ctx.Services.AddSingleton<ILogger<ServerControl>>(spyLogger);
            ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            ctx.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

            var page = ctx.Render<ServerControl>(ps => ps.Add(p => p.Client, http));
            var notice = page.Find("#server-control-launcher-unavailable");
            Assert.That(notice.TextContent, Does.Contain(expectedWord).IgnoreCase);
            Assert.That(notice.TextContent, Does.Not.Contain(expectedEnvVar));
            Assert.That(
                spyLogger.Entries,
                Has.Some.Matches<(LogLevel Level, string Message)>(e =>
                    e.Level == LogLevel.Warning
                    && e.Message.Contains(expectedEnvVar, StringComparison.Ordinal)));
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevCulture;
            CultureInfo.CurrentCulture = prevCulture;
            ServerControl.LauncherUrlForTests = prevUrl;
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, prevEnv);
        }
    }

    private sealed class FailingHandler : System.Net.Http.HttpMessageHandler
    {
        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new System.Net.Http.HttpRequestException("Simulated refused connection");
    }

    /// <summary>Verifies EN/VI crash recovery snapshot banner renders rollback and discard actions cleanly.</summary>
    [TestCase("en", "Roll back to snapshot", "Discard snapshot")]
    [TestCase("vi", "Khôi phục về bản chụp trước sự cố", "Bỏ bản chụp này")]
    public void RendersSnapshotRecoveryBannerAndDispatchesActionsInEnAndVi(string cultureName, string rollbackText, string discardText)
    {
        var prevCulture = CultureInfo.CurrentUICulture;
        var prevUrl = ServerControl.LauncherUrlForTests;
        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentUICulture = culture;
            CultureInfo.CurrentCulture = culture;
            ServerControl.LauncherUrlForTests = () => "http://127.0.0.1:59998";

            var handler = new SnapshotMockHandler();
            using var http = new System.Net.Http.HttpClient(handler);
            using var ctx = new BunitContext();
            ctx.Services.AddSingleton(Mock.Of<IToastService>());
            ctx.Services.AddSingleton<ILogger<ServerControl>>(new ListLogger());
            ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            ctx.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

            var page = ctx.Render<ServerControl>(ps => ps.Add(p => p.Client, http));
            var banner = page.Find("#server-control-snapshot-banner");
            Assert.That(banner.TextContent, Does.Contain("snap-20261217"));
            var rollbackBtn = page.Find("#btn-rollback-snapshot");
            var discardBtn = page.Find("#btn-discard-snapshot");
            Assert.That(rollbackBtn.TextContent, Does.Contain(rollbackText));
            Assert.That(discardBtn.TextContent, Does.Contain(discardText));

            rollbackBtn.Click();
            Assert.That(handler.Posts, Does.Contain("/api/control/restore-snapshots/rollback"));

            // i369: it can be the only complete copy of the data, so the first click only asks.
            page.Find("#btn-discard-snapshot").Click();
            Assert.That(handler.Posts, Does.Not.Contain("/api/control/restore-snapshots/discard"));
            page.Find("#btn-discard-snapshot-cancel").Click();
            Assert.That(page.FindAll("#discard-snapshot-confirm"), Is.Empty);
            page.Find("#btn-discard-snapshot").Click();
            page.Find("#btn-discard-snapshot-yes").Click();
            Assert.That(handler.Posts, Does.Contain("/api/control/restore-snapshots/discard"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevCulture;
            CultureInfo.CurrentCulture = prevCulture;
            ServerControl.LauncherUrlForTests = prevUrl;
        }
    }

    /// <summary>Verifies EN/VI unfinished pre-change snapshots (canRollback=false) refuse rollback UI and show discard only.</summary>
    [TestCase("en", "Discard snapshot", "no live data was changed")]
    [TestCase("vi", "Bỏ bản chụp này", "chưa thay đổi")]
    public void RendersDiscardOnlySnapshotBannerWhenCanRollbackIsFalseInEnAndVi(string cultureName, string discardText, string expectedNotice)
    {
        var prevCulture = CultureInfo.CurrentUICulture;
        var prevUrl = ServerControl.LauncherUrlForTests;
        try
        {
            var culture = CultureInfo.GetCultureInfo(cultureName);
            CultureInfo.CurrentUICulture = culture;
            CultureInfo.CurrentCulture = culture;
            ServerControl.LauncherUrlForTests = () => "http://127.0.0.1:59998";

            var handler = new SnapshotMockHandler { CanRollback = false };
            using var http = new System.Net.Http.HttpClient(handler);
            using var ctx = new BunitContext();
            ctx.Services.AddSingleton(Mock.Of<IToastService>());
            ctx.Services.AddSingleton<ILogger<ServerControl>>(new ListLogger());
            ctx.ComponentFactories.AddStub<HNMO.Web.Shared.Components.Breadcrumb>();
            ctx.AddAuthorization().SetAuthorized("admin").SetRoles("Administrator");

            var page = ctx.Render<ServerControl>(ps => ps.Add(p => p.Client, http));
            var banner = page.Find("#server-control-snapshot-banner");
            Assert.That(banner.TextContent, Does.Contain("snap-20261217"));
            Assert.That(banner.TextContent, Does.Contain(expectedNotice).IgnoreCase);
            Assert.That(page.FindAll("#btn-rollback-snapshot"), Is.Empty);
            var discardBtn = page.Find("#btn-discard-snapshot");
            Assert.That(discardBtn.TextContent, Does.Contain(discardText));

            discardBtn.Click();
            Assert.That(handler.Posts, Does.Contain("/api/control/restore-snapshots/discard"));
            Assert.That(handler.Posts, Does.Not.Contain("/api/control/restore-snapshots/rollback"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = prevCulture;
            CultureInfo.CurrentCulture = prevCulture;
            ServerControl.LauncherUrlForTests = prevUrl;
        }
    }

    private sealed class SnapshotMockHandler : System.Net.Http.HttpMessageHandler
    {
        public bool CanRollback { get; init; } = true;
        public List<string> Posts { get; } = [];

        protected override Task<System.Net.Http.HttpResponseMessage> SendAsync(System.Net.Http.HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == System.Net.Http.HttpMethod.Post)
            {
                this.Posts.Add(path);
                return Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
                {
                    Content = new System.Net.Http.StringContent("{\"ok\":true}", System.Text.Encoding.UTF8, "application/json"),
                });
            }

            var canRollbackJson = this.CanRollback ? "true" : "false";
            var statusJson = $$"""
                {
                  "webGame": true,
                  "database": true,
                  "gameServer": true,
                  "launcherEnabled": true,
                  "isLaunching": false,
                  "autoStartEnabled": false,
                  "serviceInstalled": false,
                  "backupTotalBytes": 0,
                  "backups": [],
                  "restoreSnapshots": [
                    {
                      "id": "snap-20261217",
                      "createdSydney": "2026-12-17 20:00:00",
                      "hasSaveFiles": true,
                      "databases": ["hnmo"],
                      "canRollback": {{canRollbackJson}}
                    }
                  ]
                }
                """;
            return Task.FromResult(new System.Net.Http.HttpResponseMessage(System.Net.HttpStatusCode.OK)
            {
                Content = new System.Net.Http.StringContent(statusJson, System.Text.Encoding.UTF8, "application/json"),
            });
        }
    }

    private sealed class ListLogger : ILogger<ServerControl>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            this.Entries.Add((logLevel, formatter(state, exception)));
        }
    }
}
