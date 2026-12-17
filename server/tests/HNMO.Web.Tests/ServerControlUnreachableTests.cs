// <copyright file="ServerControlUnreachableTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.Globalization;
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
            Assert.That(notice.TextContent, Does.Contain(expectedEnvVar));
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
