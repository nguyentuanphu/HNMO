// <copyright file="LanDiscoveryResponderTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Net;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using HNMO.Startup;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="LanDiscoveryResponder"/> (<c>LMD-T02</c>).
/// </summary>
[TestFixture]
public class LanDiscoveryResponderTests
{
    private static readonly byte[] ValidProbe = Encoding.UTF8.GetBytes(LanDiscoveryResponder.MagicProtocol);

    /// <summary>
    /// Verifies that valid probes from loopback and private/link-local IPv4 (including IPv4-mapped IPv6)
    /// return a JSON payload of at most 512 bytes with expected fields and zero PII.
    /// </summary>
    /// <param name="ipText">The allowed remote sender IP.</param>
    [TestCase("127.0.0.1")]
    [TestCase("::1")]
    [TestCase("::ffff:127.0.0.1")]
    [TestCase("10.0.0.5")]
    [TestCase("172.16.0.1")]
    [TestCase("172.31.255.254")]
    [TestCase("192.168.1.42")]
    [TestCase("169.254.10.20")]
    [TestCase("::ffff:192.168.1.42")]
    public void ValidProbeFromLoopbackOrLanReturnsBoundedJsonWithZeroPii(string ipText)
    {
        var responder = CreateResponder();
        var accepted = responder.TryBuildResponse(ValidProbe, IPAddress.Parse(ipText), out var replyBytes);

        Assert.That(accepted, Is.True);
        Assert.That(replyBytes.Length, Is.GreaterThan(0).And.LessThanOrEqualTo(LanDiscoveryResponder.MaxResponseBytes));

        var jsonText = Encoding.UTF8.GetString(replyBytes);
        Assert.That(jsonText, Does.Not.Contain("@"));
        Assert.That(jsonText, Does.Not.Contain("github" + ".com").IgnoreCase);
        Assert.That(jsonText, Does.Not.Contain("password").IgnoreCase);
        Assert.That(jsonText, Does.Not.Contain("token").IgnoreCase);
        Assert.That(jsonText, Does.Not.Contain("connectionstring").IgnoreCase);

        using var doc = JsonDocument.Parse(replyBytes);
        var root = doc.RootElement;
        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("protocol").GetString(), Is.EqualTo(LanDiscoveryResponder.MagicProtocol));
            Assert.That(root.GetProperty("serverId").GetString(), Is.Not.Null.And.Not.Empty);
            Assert.That(root.GetProperty("name").GetString(), Is.Not.Null.And.Not.Empty);
            Assert.That(root.GetProperty("host").GetString(), Is.Not.Null.And.Not.Empty);
            Assert.That(root.GetProperty("port").GetInt32(), Is.InRange(1, 65535));
            Assert.That(root.GetProperty("websiteUrl").GetString(), Does.StartWith("http"));
            Assert.That(root.GetProperty("season").GetString(), Is.Not.Null.And.Not.Empty);
        });
    }

    /// <summary>
    /// Verifies that probes from public internet or non-LAN addresses are silently dropped.
    /// </summary>
    /// <param name="a">Octet 1.</param>
    /// <param name="b">Octet 2.</param>
    /// <param name="c">Octet 3.</param>
    /// <param name="d">Octet 4.</param>
    /// <param name="mapToIpv6">Whether to wrap as IPv4-mapped IPv6.</param>
    [TestCase((byte)8, (byte)8, (byte)8, (byte)8, false)]
    [TestCase((byte)1, (byte)1, (byte)1, (byte)1, false)]
    [TestCase((byte)172, (byte)15, (byte)255, (byte)255, false)]
    [TestCase((byte)172, (byte)32, (byte)0, (byte)1, false)]
    [TestCase((byte)192, (byte)169, (byte)1, (byte)1, false)]
    [TestCase((byte)8, (byte)8, (byte)8, (byte)8, true)]
    public void PublicIpProbeIsDroppedSilently(byte a, byte b, byte c, byte d, bool mapToIpv6)
    {
        var responder = CreateResponder();
        var ip = new IPAddress([a, b, c, d]);
        if (mapToIpv6)
        {
            ip = ip.MapToIPv6();
        }

        var accepted = responder.TryBuildResponse(ValidProbe, ip, out var replyBytes);

        Assert.That(accepted, Is.False);
        Assert.That(replyBytes, Is.Empty);
    }

    /// <summary>
    /// Verifies that public IPv6 probes are silently dropped.
    /// </summary>
    [Test]
    public void PublicIpv6ProbeIsDroppedSilently()
    {
        var responder = CreateResponder();
        var accepted = responder.TryBuildResponse(ValidProbe, IPAddress.Parse("2001:4860:4860::8888"), out var replyBytes);

        Assert.That(accepted, Is.False);
        Assert.That(replyBytes, Is.Empty);
    }

    /// <summary>
    /// Verifies that oversized payloads (&gt; 64 bytes), empty payloads, and non-matching magic strings are dropped,
    /// while trimmed probes within 64 bytes succeed.
    /// </summary>
    [Test]
    public void OversizedOrInvalidProbeIsDroppedSilently()
    {
        var responder = CreateResponder();
        var loopback = IPAddress.Loopback;

        var oversized = Encoding.UTF8.GetBytes(LanDiscoveryResponder.MagicProtocol + new string(' ', 64));
        Assert.That(oversized.Length, Is.GreaterThan(LanDiscoveryResponder.MaxProbeBytes));
        Assert.That(responder.HandleProbe(oversized, loopback), Is.Null);

        Assert.That(responder.HandleProbe(Array.Empty<byte>(), loopback), Is.Null);
        Assert.That(responder.HandleProbe(Encoding.UTF8.GetBytes("HNMO-DISCOVER-V2"), loopback), Is.Null);
        Assert.That(responder.HandleProbe(Encoding.UTF8.GetBytes("junk"), loopback), Is.Null);

        var paddedValid = Encoding.UTF8.GetBytes("  " + LanDiscoveryResponder.MagicProtocol + "\r\n");
        Assert.That(responder.HandleProbe(paddedValid, loopback), Is.Not.Null);
    }

    /// <summary>
    /// Verifies that <c>LanDiscovery:Enabled=false</c> disables the responder and <c>HNMO_LAN_DISCOVERY</c> overrides config.
    /// </summary>
    [Test]
    public void ConfigurationAndEnvironmentToggleControlResponder()
    {
        var disabledConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["LanDiscovery:Enabled"] = "false" })
            .Build();

        var disabledResponder = CreateResponder(configuration: disabledConfig);
        Assert.That(disabledResponder.HandleProbe(ValidProbe, IPAddress.Loopback), Is.Null);

        var envEnabledResponder = CreateResponder(
            configuration: disabledConfig,
            getEnv: name => name == LanDiscoveryResponder.EnabledEnvironmentVariable ? "1" : null);
        Assert.That(envEnabledResponder.HandleProbe(ValidProbe, IPAddress.Loopback), Is.Not.Null);

        var enabledConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["LanDiscovery:Enabled"] = "true" })
            .Build();
        var envDisabledResponder = CreateResponder(
            configuration: enabledConfig,
            getEnv: name => name == LanDiscoveryResponder.EnabledEnvironmentVariable ? "0" : null);
        Assert.That(envDisabledResponder.HandleProbe(ValidProbe, IPAddress.Loopback), Is.Null);
    }

    /// <summary>
    /// Verifies both the per-source 1,000 ms cooldown and the 20 replies/sec global cap.
    /// </summary>
    [Test]
    public void BurstRateLimitEnforcesPerSourceAndGlobalCaps()
    {
        var now = new DateTimeOffset(2026, 12, 30, 20, 0, 0, TimeSpan.Zero);
        var responder = CreateResponder(utcNow: () => now);
        var clientA = IPAddress.Parse("192.168.1.10");

        // Per-source: 1st succeeds, 2nd within 1000 ms drops, after 1000 ms succeeds.
        Assert.That(responder.HandleProbe(ValidProbe, clientA), Is.Not.Null);
        now = now.AddMilliseconds(500);
        Assert.That(responder.HandleProbe(ValidProbe, clientA), Is.Null);
        now = now.AddMilliseconds(500);
        Assert.That(responder.HandleProbe(ValidProbe, clientA), Is.Not.Null);

        // Advance past previous window, then send 20 from distinct LAN IPs; 21st within 1 second drops.
        now = now.AddSeconds(2);
        for (var i = 1; i <= LanDiscoveryResponder.GlobalMaxRepliesPerSecond; i++)
        {
            var ip = IPAddress.Parse($"10.0.0.{i}");
            Assert.That(responder.HandleProbe(ValidProbe, ip), Is.Not.Null, $"Expected reply #{i} to succeed.");
        }

        var overflowIp = IPAddress.Parse("10.0.0.250");
        Assert.That(responder.HandleProbe(ValidProbe, overflowIp), Is.Null);

        now = now.AddSeconds(1);
        Assert.That(responder.HandleProbe(ValidProbe, overflowIp), Is.Not.Null);
    }

    /// <summary>
    /// Verifies that <see cref="LanDiscoveryResponder.LanDiscoveryResponse"/> is Obfuscar-safe:
    /// parameterless constructor, <see cref="JsonPropertyNameAttribute"/> on every property, and clean roundtrip.
    /// </summary>
    [Test]
    public void ResponseTypeIsObfuscarSafeAndRoundTrips()
    {
        var responseType = typeof(LanDiscoveryResponder.LanDiscoveryResponse);
        Assert.That(responseType.GetConstructor(Type.EmptyTypes), Is.Not.Null);

        foreach (var prop in responseType.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            var attr = prop.GetCustomAttribute<JsonPropertyNameAttribute>();
            Assert.That(attr, Is.Not.Null, $"Property {prop.Name} must declare [JsonPropertyName] for Obfuscar safety.");
        }

        var sample = new LanDiscoveryResponder.LanDiscoveryResponse
        {
            Protocol = LanDiscoveryResponder.MagicProtocol,
            ServerId = "0123456789abcdef",
            Name = "Sample Realm",
            Host = "localhost",
            Port = 44406,
            WebsiteUrl = "http://localhost:8080",
            Season = "s6",
        };

        var json = JsonSerializer.SerializeToUtf8Bytes(sample);
        var roundtripped = JsonSerializer.Deserialize<LanDiscoveryResponder.LanDiscoveryResponse>(json);

        Assert.That(roundtripped, Is.Not.Null);
        Assert.Multiple(() =>
        {
            Assert.That(roundtripped!.Protocol, Is.EqualTo(sample.Protocol));
            Assert.That(roundtripped.ServerId, Is.EqualTo(sample.ServerId));
            Assert.That(roundtripped.Name, Is.EqualTo(sample.Name));
            Assert.That(roundtripped.Host, Is.EqualTo(sample.Host));
            Assert.That(roundtripped.Port, Is.EqualTo(sample.Port));
            Assert.That(roundtripped.WebsiteUrl, Is.EqualTo(sample.WebsiteUrl));
            Assert.That(roundtripped.Season, Is.EqualTo(sample.Season));
        });
    }

    /// <summary>
    /// Verifies that oversized metadata fields are bounded so the serialized response never exceeds 512 bytes.
    /// </summary>
    [Test]
    public void OversizedMetadataIsBoundedTo512Bytes()
    {
        var responder = new LanDiscoveryResponder(
            new ConfigurationBuilder().Build(),
            NullLogger<LanDiscoveryResponder>.Instance,
            () => DateTimeOffset.UtcNow,
            _ => null,
            () => new LanDiscoveryResponder.LanDiscoveryResponse
            {
                Protocol = LanDiscoveryResponder.MagicProtocol,
                ServerId = "0123456789abcdef",
                Name = new string('A', 600),
                Host = "localhost",
                Port = 44406,
                WebsiteUrl = "http://localhost:8080",
                Season = "s6",
            });

        var accepted = responder.TryBuildResponse(ValidProbe, IPAddress.Loopback, out var bytes);
        Assert.That(accepted, Is.True);
        Assert.That(bytes.Length, Is.LessThanOrEqualTo(LanDiscoveryResponder.MaxResponseBytes));
        Assert.DoesNotThrow(() => JsonDocument.Parse(bytes).Dispose());
    }

    /// <summary>The website which is announced is the one of the players, never the address of the admin panel.</summary>
    [Test]
    public void AnnouncesTheWebsiteOfThePlayersWithThePortsOfBothLaunchers()
    {
        var responder = CreateResponder(getEnv: name => name switch
        {
            "ASPNETCORE_URLS" => "http://127.0.0.1:8095",
            HNMO.Interfaces.HostSettingsStore.LauncherWebPortVariableName => "8123",
            _ => null,
        });

        Assert.That(responder.TryBuildResponse(ValidProbe, IPAddress.Loopback, out var bytes), Is.True);

        using var doc = JsonDocument.Parse(bytes);
        var root = doc.RootElement;
        Assert.That(new Uri(root.GetProperty("websiteUrl").GetString()!).Port, Is.EqualTo(8123));
        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("webPort").GetInt32(), Is.EqualTo(8123), "the Windows launcher reads the port by this name");
            Assert.That(root.GetProperty("connectPort").GetInt32(), Is.EqualTo(root.GetProperty("port").GetInt32()));
        });
    }

    private static LanDiscoveryResponder CreateResponder(
        IConfiguration? configuration = null,
        Func<DateTimeOffset>? utcNow = null,
        Func<string, string?>? getEnv = null)
    {
        return new LanDiscoveryResponder(
            configuration ?? new ConfigurationBuilder().Build(),
            NullLogger<LanDiscoveryResponder>.Instance,
            utcNow ?? (() => DateTimeOffset.UtcNow),
            getEnv ?? (_ => null));
    }
}
