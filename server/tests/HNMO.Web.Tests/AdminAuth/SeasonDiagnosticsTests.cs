// <copyright file="SeasonDiagnosticsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.AdminAuth;

using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using HNMO.Interfaces;
using HNMO.Persistence.AdminAuth;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

/// <summary>
/// Tests of the figures a season's server measures for the launcher's season panel.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class SeasonDiagnosticsTests
{
    private string? _previousToken;

    /// <summary>Sets the launcher's secret.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousToken = Environment.GetEnvironmentVariable(HostSetupEndpoints.TokenVariableName);
        Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, "test-host-token");
    }

    /// <summary>Restores the launcher's secret.</summary>
    [TearDown]
    public void TearDown() => Environment.SetEnvironmentVariable(HostSetupEndpoints.TokenVariableName, this._previousToken);

    /// <summary>The processor share counts all processors and stays between 0 and 100.</summary>
    /// <param name="usedMs">The used processor time.</param>
    /// <param name="elapsedMs">The elapsed time.</param>
    /// <param name="processors">The processors.</param>
    /// <param name="expected">The expected share.</param>
    [TestCase(500, 500, 4, 25)]
    [TestCase(0, 500, 4, 0)]
    [TestCase(9000, 500, 4, 100)]
    [TestCase(500, 0, 4, 0)]
    public void ProcessorShare(int usedMs, int elapsedMs, int processors, double expected)
        => Assert.That(
            SeasonDiagnostics.CalculateCpuPercent(TimeSpan.FromMilliseconds(usedMs), TimeSpan.FromMilliseconds(elapsedMs), processors),
            Is.EqualTo(expected));

    /// <summary>Only the launcher with its secret gets the figures, and it can ask every 2.5 seconds for four seasons.</summary>
    /// <returns>A task.</returns>
    [Test]
    public async Task OnlyTheLauncherGetsTheFiguresAsync()
    {
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Services.ConfigureAdminPanelSecurityServices(builder.Configuration);
        builder.Services.AddSingleton<IAdminUserRepository, InMemoryAdminUserRepository>();
        builder.Services.AddSingleton<IApiKeyRepository, InMemoryApiKeyRepository>();
        builder.Services.AddAdminPanelAuth(builder.Configuration);
        builder.Services.AddSingleton<IDictionary<int, IGameServer>>(new Dictionary<int, IGameServer>());
        builder.Services.AddRouting();
        await using var app = builder.Build();
        app.UseRouting();
        app.UseAdminPanelEdgeProtection();
        app.MapHostSetupEndpoints();
        await app.StartAsync().ConfigureAwait(false);
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false }) { BaseAddress = new Uri(app.Urls.Single()) };

        using var refused = await client.GetAsync(HostSetupEndpoints.HostWindowDiagnosticsPath).ConfigureAwait(false);
        Assert.That(refused.StatusCode, Is.EqualTo(HttpStatusCode.Forbidden));

        client.DefaultRequestHeaders.Add(HostSetupEndpoints.TokenHeaderName, "test-host-token");
        var answer = await client.GetFromJsonAsync<JsonElement>(HostSetupEndpoints.HostWindowDiagnosticsPath).ConfigureAwait(false);
        Assert.That(answer.EnumerateObject().Select(p => p.Name), Is.EquivalentTo(new[]
        {
            "realm",
            "players",
            "offlinePlayers",
            "bots",
            "activeMaps",
            "cpuPercent",
            "ramMb",
            "bytesInPerSec",
            "bytesOutPerSec",
            "botMsPerSec",
            "monsterMsPerSec",
            "playerMsPerSec",
            "dbSaveMsPerSec",
        }));

        var codes = await Task.WhenAll(Enumerable.Range(0, 100).Select(async _ =>
        {
            using var response = await client.GetAsync(HostSetupEndpoints.HostWindowDiagnosticsPath).ConfigureAwait(false);
            return response.StatusCode;
        })).ConfigureAwait(false);
        Assert.That(codes, Is.All.EqualTo(HttpStatusCode.OK));
    }
}
