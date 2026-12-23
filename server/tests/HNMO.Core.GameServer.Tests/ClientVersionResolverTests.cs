// <copyright file="ClientVersionResolverTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using HNMO.Core.PlugIns;

/// <summary>Tests how the version of a client is found. The vectors are VD-CVR-01 to VD-CVR-06.</summary>
[TestFixture]
internal class ClientVersionResolverTests
{
    /// <summary>Makes the versions known.</summary>
    [OneTimeSetUp]
    public void SetUp()
    {
        ClientVersionResolver.Register("10404"u8.ToArray(), new(6, 3, ClientLanguage.English));
        ClientVersionResolver.Register("20404"u8.ToArray(), new(106, 3, ClientLanguage.English));
        ClientVersionResolver.Register("09704"u8.ToArray(), new(0, 97, ClientLanguage.English));
    }

    /// <summary>The five bytes name the version. Too few or unknown ones mean the default version.</summary>
    /// <param name="text">The bytes.</param>
    /// <param name="season">The expected season.</param>
    /// <param name="episode">The expected episode.</param>
    [TestCase("10404", 6, 3)]
    [TestCase("20404", 106, 3)]
    [TestCase("09704", 0, 97)]
    [TestCase("097049", 0, 97)]
    [TestCase("075", 6, 3)]
    [TestCase("", 6, 3)]
    [TestCase("99999", 6, 3)]
    [TestCase("20405", 6, 3)]
    public void Vectors(string text, int season, int episode)
        => Assert.That(ClientVersionResolver.Resolve(System.Text.Encoding.ASCII.GetBytes(text)), Is.EqualTo(new ClientVersion((byte)season, (byte)episode, ClientLanguage.English)));

    /// <summary>The server sends the first bytes which were registered for a version, and nobody can change them.</summary>
    [Test]
    public void Bytes()
    {
        var version = new ClientVersion(77, 1, ClientLanguage.Japanese);
        Assert.That(ClientVersionResolver.Resolve(version), Is.Empty);
        ClientVersionResolver.Register("77001"u8.ToArray(), version);
        ClientVersionResolver.Register("77002"u8.ToArray(), version);
        ClientVersionResolver.Resolve(version)[0] = 0;
        Assert.That(ClientVersionResolver.Resolve(version), Is.EqualTo("77001"u8.ToArray()));
        Assert.That(ClientVersionResolver.Resolve("77002"u8.ToArray()), Is.EqualTo(version));
    }

    /// <summary>The key consists of all bits of the five bytes. Too few bytes belong to the key 0.</summary>
    [Test]
    public void Keys()
    {
        Assert.That(ClientVersionResolver.Resolve(new byte[] { 0x32, 0x30, 0x34, 0x30, 0x24 }), Is.EqualTo(ClientVersionResolver.DefaultVersion));
        var version = new ClientVersion(78, 1, ClientLanguage.Japanese);
        ClientVersionResolver.Register("78"u8.ToArray(), version);
        Assert.That(ClientVersionResolver.Resolve(new byte[5]), Is.EqualTo(version));
        Assert.That(ClientVersionResolver.Resolve("78"u8.ToArray()), Is.EqualTo(ClientVersionResolver.DefaultVersion));
    }
}
