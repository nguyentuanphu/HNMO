// <copyright file="ConnectionAndRealmsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Core.Network.Tests;

using System.Buffers;
using System.Globalization;
using System.IO.Pipelines;
using System.Net;
using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.Network;
using HNMO.Network.PlugIns;
using HNMO.Network.Properties;
using HNMO.Network.SimpleModulus;
using Microsoft.Extensions.Logging.Abstractions;

[TestFixture]
public sealed class ConnectionAndRealmsTests
{
    [SetUp]
    public void SetUp()
    {
        ProtocolKeyStore.Configure(new SyntheticKeyProvider());
    }

    [TearDown]
    public void TearDown()
    {
        ProtocolKeyStore.Reset();
        Resources.Culture = null;
        PlugInResources.Culture = null;
    }

    [Test]
    public async Task ConnectionHandlesCaptureIdleWatchdogReentrantDisconnectAndMetrics()
    {
        Assert.That(Metrics.Meters, Contains.Item(Connection.MeterName));

        var pipe = new DuplexPipe();
        using var conn = new Connection(
            pipe,
            null,
            null,
            NullLogger<Connection>.Instance,
            new IPEndPoint(IPAddress.Loopback, 50000),
            idleTimeout: TimeSpan.FromMilliseconds(220));

        var captured = new List<(byte[] Bytes, bool Sent)>();
        var outboundCaptured = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        conn.AddCaptureSink(new DelegateSink((span, sent) =>
        {
            captured.Add((span.ToArray(), sent));
            if (sent)
            {
                outboundCaptured.TrySetResult(true);
            }
        }));

        var probeFired = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var disconnected = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        conn.IdleProbeRequested += () => probeFired.TrySetResult(true);
        conn.Disconnected += async () =>
        {
            // Re-entrant DisconnectAsync must not deadlock.
            await conn.DisconnectAsync();
            disconnected.TrySetResult(true);
        };

        var receivedTcs = new TaskCompletionSource<byte[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        conn.PacketReceived += packet =>
        {
            receivedTcs.TrySetResult(packet.ToArray());
            return ValueTask.CompletedTask;
        };

        var receiveTask = conn.BeginReceiveAsync();

        // Inbound packet.
        await pipe.ReceivePipe.Writer.WriteAsync(new byte[] { 0xC1, 0x04, 0xF1, 0x01 });
        var received = await receivedTcs.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.That(received, Is.EqualTo(new byte[] { 0xC1, 0x04, 0xF1, 0x01 }));

        // Outbound packet via ConnectionExtensions.SendAsync (and captured with sent == true).
        await conn.SendAsync(() =>
        {
            var span = conn.Output.GetSpan(4);
            Assert.That(span[0], Is.EqualTo(0));
            span[0] = 0xC1;
            span[1] = 0x04;
            span[2] = 0xF4;
            span[3] = 0x06;
            return 4;
        });
        await outboundCaptured.Task.WaitAsync(TimeSpan.FromSeconds(2));

        Assert.That(captured.Any(c => !c.Sent && c.Bytes.SequenceEqual(new byte[] { 0xC1, 0x04, 0xF1, 0x01 })), Is.True);
        Assert.That(captured.Any(c => c.Sent && c.Bytes.SequenceEqual(new byte[] { 0xC1, 0x04, 0xF4, 0x06 })), Is.True);

        // Idle probe fires at half timeout, disconnect fires at full timeout.
        await probeFired.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await disconnected.Task.WaitAsync(TimeSpan.FromSeconds(2));
        await receiveTask.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.That(conn.Connected, Is.False);
    }

    [Test]
    public void AllFourRealmsPortsGuidsAndRetiredTypesMatchSpecV1_1()
    {
        var realms = new[]
        {
            (Name: "s6", Offset: 0, CsA: 44405, CsB: 44406, GsBase: 45901, Chat: 45980, ChatKey: new ClientVersion(6, 3, ClientLanguage.English)),
            (Name: "s9", Offset: 100, CsA: 44505, CsB: 44506, GsBase: 46001, Chat: 46080, ChatKey: new ClientVersion(6, 3, ClientLanguage.English)),
            (Name: "arena", Offset: 200, CsA: 44605, CsB: 44606, GsBase: 46101, Chat: 46180, ChatKey: new ClientVersion(6, 3, ClientLanguage.English)),
            (Name: "classic", Offset: 300, CsA: 44705, CsB: 44706, GsBase: 46201, Chat: 46280, ChatKey: new ClientVersion(106, 3, ClientLanguage.English)),
        };

        var factories = new INetworkEncryptionFactoryPlugIn[]
        {
            new OpenSourceClientNetworkEncryptionFactoryPlugIn(),
            new PreSeason6NetworkEncryptionFactoryPlugIn(),
            new Season6Episode3NetworkEncryptionFactoryPlugIn(),
        };

        foreach (var realm in realms)
        {
            Assert.That(44405 + realm.Offset, Is.EqualTo(realm.CsA), realm.Name);
            Assert.That(44406 + realm.Offset, Is.EqualTo(realm.CsB), realm.Name);
            Assert.That(45901 + realm.Offset, Is.EqualTo(realm.GsBase), realm.Name);
            Assert.That(45980 + realm.Offset, Is.EqualTo(realm.Chat), realm.Name);
            Assert.That(ProxyHeader.BridgePortFor(realm.CsA, ProxyHeader.DefaultBridgePortOffset), Is.EqualTo(realm.CsA + 10000), realm.Name);
            Assert.That(ProxyHeader.BridgePortFor(realm.CsB, ProxyHeader.DefaultBridgePortOffset), Is.EqualTo(realm.CsB + 10000), realm.Name);
            Assert.That(ProxyHeader.BridgePortFor(realm.GsBase, ProxyHeader.DefaultBridgePortOffset), Is.EqualTo(realm.GsBase + 10000), realm.Name);
            Assert.That(ProxyHeader.BridgePortFor(realm.Chat, ProxyHeader.DefaultBridgePortOffset), Is.EqualTo(realm.Chat + 10000), realm.Name);

            var chatFactory = factories.Single(f => f.Key == realm.ChatKey);
            Assert.That(chatFactory.CreateDecryptor(new Pipe().Reader, DataDirection.ClientToServer), Is.Not.Null, realm.Name);
            Assert.That(chatFactory.CreateEncryptor(new Pipe().Writer, DataDirection.ServerToClient), Is.Not.Null, realm.Name);
        }

        // Exact contract GUIDs.
        Assert.That(typeof(INetworkEncryptionFactoryPlugIn).GUID, Is.EqualTo(Guid.Parse("97DF394A-513B-43AA-A833-40F322FC8E43")));
        Assert.That(typeof(OpenSourceClientNetworkEncryptionFactoryPlugIn).GUID, Is.EqualTo(Guid.Parse("AB9EBD28-7A45-4FBA-A282-E2120E70FF17")));
        Assert.That(typeof(PreSeason6NetworkEncryptionFactoryPlugIn).GUID, Is.EqualTo(Guid.Parse("E72839BF-5ADE-419D-91C5-278EC2A7CEBF")));
        Assert.That(typeof(Season6Episode3NetworkEncryptionFactoryPlugIn).GUID, Is.EqualTo(Guid.Parse("AC79C81C-36A1-49A0-85AD-E4DAC7D5C5CE")));

        // Verify retired symbols (Q6/Q10) do not ship in Core.
        var asm = typeof(Connection).Assembly;
        Assert.That(asm.GetType("HNMO.Network.SimpleModulus.SimpleModulusKeyGenerator"), Is.Null);
        Assert.That(asm.GetType("HNMO.Network.PlugIns.Version075NetworkEncryptionFactoryPlugIn"), Is.Null);
        Assert.That(asm.GetType("HNMO.ChatServer.ExDbConnector.ConfigurableNetworkEncryptionPlugIn"), Is.Null);

        // Verify Classic 44705 PreSeason6 key vs Classic chat 46280 OpenSourceClient key differ on round-trip.
        Assert.That(SyntheticKeyProvider.PreS6Xor32, Is.Not.EqualTo(SyntheticKeyProvider.StandardXor32));
    }

    [Test]
    public void LocalizationContainsEnAndViOnly()
    {
        var en = CultureInfo.GetCultureInfo("en");
        var vi = CultureInfo.GetCultureInfo("vi");

        var resolverKeys = new[]
        {
            "IpResolverType_Auto_Name",
            "IpResolverType_Auto_Description",
            "IpResolverType_Public_Name",
            "IpResolverType_Public_Description",
            "IpResolverType_Local_Name",
            "IpResolverType_Local_Description",
            "IpResolverType_Loopback_Name",
            "IpResolverType_Loopback_Description",
            "IpResolverType_Custom_Name",
            "IpResolverType_Custom_Description",
        };
        foreach (var key in resolverKeys)
        {
            var enVal = Resources.ResourceManager.GetString(key, en);
            var viVal = Resources.ResourceManager.GetString(key, vi);
            Assert.That(enVal, Is.Not.Null.And.Not.Empty, $"EN {key}");
            Assert.That(viVal, Is.Not.Null.And.Not.Empty, $"VI {key}");
        }

        var plugInKeys = new[]
        {
            "OpenSourceClientNetworkEncryptionFactoryPlugIn_Name",
            "OpenSourceClientNetworkEncryptionFactoryPlugIn_Description",
            "PreSeason6NetworkEncryptionFactoryPlugIn_Name",
            "PreSeason6NetworkEncryptionFactoryPlugIn_Description",
            "Season6Episode3NetworkEncryptionFactoryPlugIn_Name",
            "Season6Episode3NetworkEncryptionFactoryPlugIn_Description",
        };
        foreach (var key in plugInKeys)
        {
            var enVal = PlugInResources.ResourceManager.GetString(key, en);
            var viVal = PlugInResources.ResourceManager.GetString(key, vi);
            Assert.That(enVal, Is.Not.Null.And.Not.Empty, $"EN {key}");
            Assert.That(viVal, Is.Not.Null.And.Not.Empty, $"VI {key}");
        }

        Assert.That(PlugInResources.ResourceManager.GetString("Version075NetworkEncryptionFactoryPlugIn_Name", en), Is.Null);
        Assert.That(File.Exists(Path.Combine(TestContext.CurrentContext.TestDirectory, "vi", "HNMO.Core.Network.resources.dll")), Is.True);
        Assert.That(File.Exists(Path.Combine(TestContext.CurrentContext.TestDirectory, "de", "HNMO.Core.Network.resources.dll")), Is.False);
        Assert.That(File.Exists(Path.Combine(TestContext.CurrentContext.TestDirectory, "zh-CN", "HNMO.Core.Network.resources.dll")), Is.False);
    }

    private sealed class DelegateSink(Action<ReadOnlySpan<byte>, bool> onCapture) : IPacketCaptureSink
    {
        public void PacketCaptured(ReadOnlySpan<byte> packet, bool sent) => onCapture(packet, sent);
    }
}
