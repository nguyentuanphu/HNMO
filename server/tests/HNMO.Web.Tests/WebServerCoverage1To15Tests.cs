// <copyright file="WebServerCoverage1To15Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel;
using HNMO.Interfaces;
using HNMO.Network.Packets.ServerToClient;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.AdminPanel.Services.BotAccounts;
using Moq;

/// <summary>Behavioral tests for server coverage audit rows 10, 13, and 15 in <c>HNMO.Web.Tests</c>.</summary>
[TestFixture]
public class WebServerCoverage1To15Tests
{
    private static readonly MethodInfo ReadShortMethod = typeof(BotAccountClient)
        .GetMethod("ReadShort", BindingFlags.Instance | BindingFlags.NonPublic)!;

    /// <summary>Row 10: <see cref="BotAccountClient"/> <c>ReadShort</c> updates state across packet opcodes.</summary>
    [Test]
    public void Row10_BotAccountClient_ReadShort_UpdatesStateAcrossOpcodes()
    {
        var client = (BotAccountClient)RuntimeHelpers.GetUninitializedObject(typeof(BotAccountClient));
        var storagesField = typeof(BotAccountClient).GetField("_storages", BindingFlags.Instance | BindingFlags.NonPublic)!;
        storagesField.SetValue(client, Activator.CreateInstance(storagesField.FieldType));

        // 0xF1 LogoutResponse
        ReadShortMethod.Invoke(client, [new byte[] { 0xC1, 0x04, 0xF1, LogoutResponse.SubCode }, (byte)0xF1]);
        Assert.That(GetField<bool>(client, "_isLoggedOut"), Is.True);

        // 0x36 TradeRequest, 0x37 TradeResponse, 0x39 TradeItemAdded, 0x3A TradeMoneySet, 0x3D TradeFinished
        ReadShortMethod.Invoke(client, [new byte[] { 0xC1, 0x04, 0x36, 0x00 }, (byte)0x36]);
        Assert.That(GetField<bool>(client, "_isAskedToTrade"), Is.True);

        ReadShortMethod.Invoke(client, [new byte[] { 0xC1, 0x04, 0x37, 0x01 }, (byte)0x37]);
        Assert.That(GetField<bool?>(client, "_tradeAccepted"), Is.True);

        ReadShortMethod.Invoke(client, [new byte[] { 0xC1, 0x04, 0x39, 0x00 }, (byte)0x39]);
        Assert.That(GetField<int>(client, "_offeredItems"), Is.EqualTo(1));

        ReadShortMethod.Invoke(client, [new byte[] { 0xC1, 0x04, 0x3A, 0x00 }, (byte)0x3A]);
        Assert.That(GetField<bool>(client, "_hasSetTradeMoney"), Is.True);

        ReadShortMethod.Invoke(client, [new byte[] { 0xC1, 0x04, 0x3D, (byte)TradeFinished.TradeResult.Success }, (byte)0x3D]);
        Assert.That(GetField<TradeFinished.TradeResult?>(client, "_tradeResult"), Is.EqualTo(TradeFinished.TradeResult.Success));

        // 0x86 ItemCraftingResult, 0xA1 QuestDialog
        ReadShortMethod.Invoke(client, [new byte[] { 0xC1, 0x04, 0x86, (byte)ItemCraftingResult.CraftingResult.Success }, (byte)0x86]);
        Assert.That(GetField<ItemCraftingResult.CraftingResult?>(client, "_mixResult"), Is.EqualTo(ItemCraftingResult.CraftingResult.Success));

        ReadShortMethod.Invoke(client, [new byte[] { 0xC1, 0x04, 0xA1, 0x00 }, (byte)0xA1]);
        Assert.That(GetField<bool>(client, "_hasQuestDialog"), Is.True);
    }

    /// <summary>Row 13: <see cref="DomainTunnelService.CheckInternetAsync"/> handles unreachable bridge and parses 200/500 responses.</summary>
    [Test]
    [NonParallelizable]
    public async Task Row13_DomainTunnelService_CheckInternetAsync_HandlesUnreachableAndBridgeResponsesAsync()
    {
        var settingsMock = new Mock<IHostSettingsService>().Object;
        var prevPort = Environment.GetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName);
        var prevToken = Environment.GetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN");
        try
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, null);
            Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", null);
            var offline = new DomainTunnelService(settingsMock);
            var offlineReport = await offline.CheckInternetAsync("https://play.example.com").ConfigureAwait(false);
            Assert.That(offlineReport.AllPassed, Is.False);
            Assert.That(offlineReport.HubReachable, Is.False);
            Assert.That(offlineReport.SummaryEn, Does.Contain("not reachable"));

            var port = FreeTcpPort();
            using var listener = new HttpListener();
            listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            listener.Start();

            var serverTask = Task.Run(async () =>
            {
                for (var i = 0; i < 2; i++)
                {
                    var ctx = await listener.GetContextAsync().ConfigureAwait(false);
                    var body = i == 0
                        ? """{"allPassed":true,"hubReachable":true,"observedIp":"198.51.100.10","publicDomainUrl":"https://play.example.com","summaryEn":"All good","summaryVi":"Tot","checks":[{"key":"https","titleEn":"HTTPS","titleVi":"HTTPS","status":"pass","port":443,"detailEn":"OK","detailVi":"OK"}]}"""
                        : """{"error":"Hub offline"}""";
                    ctx.Response.StatusCode = i == 0 ? 200 : 500;
                    var bytes = Encoding.UTF8.GetBytes(body);
                    await ctx.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
                    ctx.Response.Close();
                }
            });

            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, port.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", "test-token");
            var svc = new DomainTunnelService(settingsMock);

            var okReport = await svc.CheckInternetAsync("https://play.example.com").ConfigureAwait(false);
            Assert.That(okReport.AllPassed, Is.True);
            Assert.That(okReport.HubReachable, Is.True);
            Assert.That(okReport.ObservedIp, Is.EqualTo("198.51.100.10"));
            Assert.That(okReport.Checks.Count, Is.EqualTo(1));

            var errReport = await svc.CheckInternetAsync("https://play.example.com").ConfigureAwait(false);
            Assert.That(errReport.AllPassed, Is.False);
            Assert.That(errReport.SummaryEn, Is.EqualTo("Hub offline"));

            await serverTask.ConfigureAwait(false);
        }
        finally
        {
            Environment.SetEnvironmentVariable(HostSettingsStore.LauncherWebPortVariableName, prevPort);
            Environment.SetEnvironmentVariable("HNMO_HOST_SETUP_TOKEN", prevToken);
        }
    }

    private static T GetField<T>(object target, string name)
        => (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;

    private static int FreeTcpPort()
    {
        using var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        return ((IPEndPoint)l.LocalEndpoint).Port;
    }
}
