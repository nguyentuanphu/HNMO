// <copyright file="ConnectServerRegistryContractsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>Tests for <see cref="ConnectServerEntryKey"/>, <see cref="ConnectServerClientKeys"/>, and <see cref="ConnectServerRegistryValidator"/>.</summary>
[TestFixture]
public sealed class ConnectServerRegistryContractsTests
{
    [Test]
    public void EntryKeyNormalizesAndDistinguishesRealmsAndClients()
    {
        var k1 = ConnectServerEntryKey.Create(" S6 ", " S6.E3 ", 1);
        var k2 = ConnectServerEntryKey.Create("s6", "s6.e3", 1);
        var k3 = ConnectServerEntryKey.Create("s9", "s6.e3", 1);
        var untagged = ConnectServerEntryKey.Create("  ", null, 1);

        Assert.Multiple(() =>
        {
            Assert.That(k1, Is.EqualTo(k2));
            Assert.That(k1, Is.Not.EqualTo(k3));
            Assert.That(k1.IsScoped, Is.True);
            Assert.That(untagged.IsScoped, Is.False);
            Assert.That(ConnectServerClientKeys.Format(0, 97), Is.EqualTo("s0.e97"));
        });
    }

    [Test]
    public void TryValidateRegisterRejectsInvalidInputsAndAcceptsValidEndpoint()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ConnectServerRegistryValidator.TryValidateRegister(null, out _, out _), Is.False);
            Assert.That(ConnectServerRegistryValidator.TryValidateRegister(new ConnectServerRegisterRequest(1, new string('a', 129), 0, 10, "127.0.0.1", 55901), out _, out _), Is.False);
            Assert.That(ConnectServerRegistryValidator.TryValidateRegister(new ConnectServerRegisterRequest(1, "S6", -1, 10, "127.0.0.1", 55901), out _, out _), Is.False);
            Assert.That(ConnectServerRegistryValidator.TryValidateRegister(new ConnectServerRegisterRequest(1, "S6", 0, 0, "127.0.0.1", 55901), out _, out _), Is.False);
            Assert.That(ConnectServerRegistryValidator.TryValidateRegister(new ConnectServerRegisterRequest(1, "S6", 0, 10, "127.0.0.1", 0), out _, out _), Is.False);
            Assert.That(ConnectServerRegistryValidator.TryValidateRegister(new ConnectServerRegisterRequest(1, "S6", 0, 10, "127.0.0.1", 65536), out _, out _), Is.False);
            Assert.That(ConnectServerRegistryValidator.TryValidateRegister(new ConnectServerRegisterRequest(1, "S6", 0, 10, "0.0.0.0", 55901), out _, out _), Is.False);
            Assert.That(ConnectServerRegistryValidator.TryValidateRegister(new ConnectServerRegisterRequest(1, "S6", 0, 10, "255.255.255.255", 55901), out _, out _), Is.False);
            Assert.That(ConnectServerRegistryValidator.TryValidateRegister(new ConnectServerRegisterRequest(1, "S6", 0, 10, "not-an-ip", 55901), out _, out _), Is.False);
        });

        var valid = ConnectServerRegistryValidator.TryValidateRegister(
            new ConnectServerRegisterRequest(1, "S6", 0, 100, " 192.0.2.10 ", 55901),
            out var endPoint,
            out var error);
        Assert.Multiple(() =>
        {
            Assert.That(valid, Is.True);
            Assert.That(error, Is.Null);
            Assert.That(endPoint!.ToString(), Is.EqualTo("192.0.2.10:55901"));
        });
    }

    [Test]
    public void TryValidateHeartbeatAndUnregisterCheckBounds()
    {
        Assert.Multiple(() =>
        {
            Assert.That(ConnectServerRegistryValidator.TryValidateHeartbeat(null, out _), Is.False);
            Assert.That(ConnectServerRegistryValidator.TryValidateHeartbeat(new ConnectServerHeartbeatRequest(1, -1), out _), Is.False);
            Assert.That(ConnectServerRegistryValidator.TryValidateHeartbeat(new ConnectServerHeartbeatRequest(1, 5, 0), out _), Is.False);
            Assert.That(ConnectServerRegistryValidator.TryValidateHeartbeat(new ConnectServerHeartbeatRequest(1, 5, 50), out _), Is.True);
            Assert.That(ConnectServerRegistryValidator.TryValidateUnregister(null, out _), Is.False);
            Assert.That(ConnectServerRegistryValidator.TryValidateUnregister(new ConnectServerUnregisterRequest(1), out _), Is.True);
        });
    }
}
