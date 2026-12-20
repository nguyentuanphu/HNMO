// <copyright file="LiveSpectateRegistryTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using System.Net.WebSockets;
using System.Text;
using NUnit.Framework;

/// <summary>
/// Focused tests for the bridge's read-only 3D watch-live WebSocket lease registry and client frame guard.
/// </summary>
[TestFixture]
public sealed class LiveSpectateRegistryTests
{
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public void LeaseRegistry_EnforcesPerCharacterCapAndFreesOnDispose(string realm)
    {
        var registry = new Portal.LiveSpectatorLeaseRegistry(maxPerCharacter: 2, maxPerRealm: 50);

        Assert.That(registry.TryAcquire(realm, "Hero", out var l1), Is.True);
        Assert.That(registry.TryAcquire(realm, "Hero", out var l2), Is.True);
        Assert.That(registry.TryAcquire(realm, "Hero", out var l3), Is.False);
        Assert.That(l3, Is.Null);

        l1!.Dispose();
        Assert.That(registry.TryAcquire(realm, "Hero", out var l4), Is.True);
        l2!.Dispose();
        l4!.Dispose();
    }

    [Test]
    public void LeaseRegistry_EnforcesPerRealmCap()
    {
        var registry = new Portal.LiveSpectatorLeaseRegistry(maxPerCharacter: 2, maxPerRealm: 50);
        var leases = new IDisposable[50];
        for (var i = 0; i < 50; i++)
        {
            Assert.That(registry.TryAcquire("s6", $"Hero{i}", out var lease), Is.True);
            leases[i] = lease!;
        }

        Assert.That(registry.TryAcquire("s6", "Overflow", out _), Is.False);
        foreach (var lease in leases)
        {
            lease.Dispose();
        }

        Assert.That(registry.TryAcquire("s6", "Overflow", out var after), Is.True);
        after!.Dispose();
    }

    [Test]
    public void IsAllowedSpectatorClientMessage_AllowsOnlyJsonPing()
    {
        Assert.That(Portal.IsAllowedSpectatorClientMessage(WebSocketMessageType.Text, Encoding.UTF8.GetBytes("""{"type":"ping"}""")), Is.True);
        Assert.That(Portal.IsAllowedSpectatorClientMessage(WebSocketMessageType.Binary, [0xC1, 0x04, 0x15, 0x00]), Is.False);
        Assert.That(Portal.IsAllowedSpectatorClientMessage(WebSocketMessageType.Text, Encoding.UTF8.GetBytes("""{"type":"move","x":1}""")), Is.False);
        Assert.That(Portal.IsAllowedSpectatorClientMessage(WebSocketMessageType.Text, Encoding.UTF8.GetBytes("not-json")), Is.False);
    }
}
