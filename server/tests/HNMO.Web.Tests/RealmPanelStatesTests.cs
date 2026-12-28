// <copyright file="RealmPanelStatesTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Services;
using NUnit.Framework;

/// <summary>Behavioral tests for <see cref="RealmPanelState"/> and <see cref="RealmPanelStates"/>.</summary>
[TestFixture]
[NonParallelizable]
public sealed class RealmPanelStatesTests
{
    private string? _savedPort;
    private string? _savedToken;

    [SetUp]
    public void SetUp()
    {
        this._savedPort = Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName);
        this._savedToken = Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN");
    }

    [TearDown]
    public void TearDown()
    {
        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, this._savedPort);
        Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", this._savedToken);
    }

    [TestCase("ready", null, false, true, false, TestName = "ReadyRealm_CanOpenPanel")]
    [TestCase("stopped", null, false, false, false, TestName = "StoppedRealm_CannotOpenPanel")]
    [TestCase("starting", 10, false, false, true, TestName = "StartingUnder300s_CannotOpenPanel_IsComingUp")]
    [TestCase("starting", 300, false, true, true, TestName = "StartingAt300s_CanOpenPanel_IsComingUp")]
    [TestCase("restarting", null, false, false, true, TestName = "Restarting_CannotOpenPanel_IsComingUp")]
    [TestCase("off", null, true, false, true, TestName = "WaitingOff_CannotOpenPanel_IsComingUp")]
    public void RealmPanelState_CanOpenAndIsComingUp_FollowStateAndBoundary(
        string state,
        int? elapsedSeconds,
        bool waiting,
        bool expectedCanOpen,
        bool expectedComingUp)
    {
        var panelState = new RealmPanelState("season6", state, elapsedSeconds, waiting);
        Assert.That(panelState.CanOpen, Is.EqualTo(expectedCanOpen));
        Assert.That(panelState.IsComingUp, Is.EqualTo(expectedComingUp));
    }

    [Test]
    public async Task GetAsync_MissingOrInvalidPort_ReturnsNull()
    {
        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, null);
        Assert.That(await RealmPanelStates.GetAsync(), Is.Null);

        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, "not-a-port");
        Assert.That(await RealmPanelStates.GetAsync(), Is.Null);
    }

    [Test]
    public async Task GetAsync_ReadsValidStatusesAndSendsHostToken()
    {
        using var listener = new HttpListener();
        var port = GetFreeTcpPort();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();

        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, port.ToString());
        Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", "secret-token");

        var serverTask = Task.Run(async () =>
        {
            var ctx = await listener.GetContextAsync();
            var tokenHeader = ctx.Request.Headers["X-HNMO-Host-Token"];
            var payload = tokenHeader == "secret-token"
                ? """
                  {
                    "realmStatuses": [
                      { "season": "season6", "state": "ready", "elapsedSeconds": 12, "waiting": false },
                      { "season": "classic", "state": "starting", "elapsedSeconds": 300, "waiting": true }
                    ]
                  }
                  """
                : """{"realmStatuses":[]}""";
            var bytes = Encoding.UTF8.GetBytes(payload);
            ctx.Response.StatusCode = 200;
            ctx.Response.ContentType = "application/json";
            await ctx.Response.OutputStream.WriteAsync(bytes);
            ctx.Response.Close();
        });

        var result = await RealmPanelStates.GetAsync();
        await serverTask;

        Assert.That(result, Is.Not.Null);
        Assert.That(result!.Count, Is.EqualTo(2));
        Assert.That(result["season6"].CanOpen, Is.True);
        Assert.That(result["season6"].IsComingUp, Is.False);
        Assert.That(result["classic"].CanOpen, Is.True);
        Assert.That(result["classic"].IsComingUp, Is.True);
    }

    [Test]
    public async Task GetAsync_WhenBridgeReturns500_ReturnsNull()
    {
        using var listener = new HttpListener();
        var port = GetFreeTcpPort();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();

        Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, port.ToString());
        var serverTask = Task.Run(async () =>
        {
            var ctx = await listener.GetContextAsync();
            ctx.Response.StatusCode = 500;
            ctx.Response.Close();
        });

        var result = await RealmPanelStates.GetAsync();
        await serverTask;
        Assert.That(result, Is.Null);
    }

    private static int GetFreeTcpPort()
    {
        using var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        var port = ((IPEndPoint)socket.LocalEndpoint).Port;
        socket.Stop();
        return port;
    }
}
