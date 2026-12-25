// Where /relay dials (bridge readiness audit, finding 4): loopback as 127.0.0.1, the Realm's bound bridge port for an
// advertised port, the effective port checked again, only the Realms' game endpoints, an invalid offset refused.
using System.Net;
using HNMO.Interfaces;
using HNMO.Network;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class RelayRoutingTests
{
    private static readonly string[] AllowedHosts = ["127.0.0.1", "localhost"];
    private static readonly ProxyHeader.OffsetSetting Default = new(10_000, null);

    private static bool Refused(int port) => RelayPorts.IsRefused(port, databasePort: 55432, adminPort: 8095, webPort: 8080);

    [Test]
    public void LocalhostWhichResolvesToIpv6FirstIsDialledAsIpv4Loopback()
    {
        var picked = RelayRouting.PickAddress("localhost", [IPAddress.IPv6Loopback, IPAddress.Loopback], AllowedHosts, allowLoopback: true);
        Assert.That(picked, Is.EqualTo(IPAddress.Loopback));
        Assert.That(RelayRouting.PickAddress("::1", [IPAddress.IPv6Loopback], AllowedHosts, true), Is.EqualTo(IPAddress.Loopback));
        Assert.That(RelayRouting.PickAddress("localhost", [IPAddress.IPv6Loopback], AllowedHosts, true), Is.EqualTo(IPAddress.Loopback), "only ::1: still the IPv4 listeners");
        Assert.That(RelayRouting.PickAddress("::ffff:127.0.0.1", [IPAddress.Parse("::ffff:127.0.0.1")], AllowedHosts, true), Is.EqualTo(IPAddress.Loopback));
    }

    [Test]
    public void OnlyAllowedHostsArePicked()
    {
        Assert.That(RelayRouting.PickAddress("example.org", [IPAddress.Parse("93.184.216.34")], AllowedHosts, true), Is.Null);
        Assert.That(RelayRouting.PickAddress("127.0.0.1", [IPAddress.Loopback], [], allowLoopback: false), Is.Null);
        Assert.That(RelayRouting.PickAddress("game.example", [IPAddress.Parse("2001:db8::5"), IPAddress.Parse("198.51.100.5")], ["game.example"], false), Is.EqualTo(IPAddress.Parse("198.51.100.5")), "IPv4 first");
        Assert.That(RelayRouting.PickAddress(" ", [IPAddress.Loopback], AllowedHosts, true), Is.Null);
    }

    [Test]
    public void WithoutSnapshotTheSharedOffsetIsUsed()
    {
        var decision = RelayRouting.Decide(IPAddress.Loopback, 44406, true, true, Default, null, Refused);
        Assert.That(decision.Refusal, Is.Null);
        Assert.That(decision.Target, Is.EqualTo(new IPEndPoint(IPAddress.Loopback, 54406)));
        Assert.That(decision.SendsAddress, Is.True);
    }

    [Test]
    public void EffectivePortIsCheckedAfterTheOffset()
    {
        // 45432 isn't refused, but 45432 + 10000 is the bundled database.
        var decision = RelayRouting.Decide(IPAddress.Loopback, 45432, true, true, Default, null, Refused);
        Assert.That(decision.Target, Is.Null);
        Assert.That(decision.Refusal, Does.Contain("55432"));

        Assert.That(RelayRouting.Decide(IPAddress.Loopback, 55432, true, true, Default, null, Refused).Target, Is.Null, "the requested port too");
        Assert.That(RelayRouting.Decide(IPAddress.Loopback, 55536, true, true, Default, null, Refused).Refusal, Does.Contain("isn't a port"));
        Assert.That(RelayRouting.Decide(IPAddress.Loopback, 70000, true, true, Default, null, Refused).Target, Is.Null);
    }

    [Test]
    public void OffsetZeroDialsThePlayersPortWithoutLine()
    {
        var decision = RelayRouting.Decide(IPAddress.Loopback, 44406, true, true, new ProxyHeader.OffsetSetting(0, null), null, Refused);
        Assert.That(decision.Target, Is.EqualTo(new IPEndPoint(IPAddress.Loopback, 44406)));
        Assert.That(decision.SendsAddress, Is.False);
    }

    [TestCase("abc")]
    [TestCase("-70000")]
    [TestCase("70000")]
    [TestCase("99999999999999")]
    public void InvalidOffsetIsRefusedWithItsReason(string value)
    {
        var offset = ProxyHeader.ParseOffset(value);
        var decision = RelayRouting.Decide(IPAddress.Loopback, 44406, true, true, offset, null, Refused);
        Assert.That(decision.Target, Is.Null, "no silent fall back to the players' port or the default offset");
        Assert.That(decision.Refusal, Does.Contain(ProxyHeader.BridgePortOffsetVariable));
    }

    [Test]
    public void AdvertisedPortIsMappedToTheBoundBridgePortOfItsRealm()
    {
        var catalog = Catalog(
            Snapshot("s6", 10_000, Endpoint("ConnectServer", 44406, 44406, 54406), Endpoint("GameServer", 45901, 45901, 55901), Endpoint("GameServer", 45902, 55902, 55902)),
            Snapshot("s9", 10_000, Endpoint("ConnectServer", 44506, 44506, 54506), Endpoint("GameServer", 46001, 46001, 56001)));

        // AlternativePublishedPort 55902 told to the clients, bound 45902, bridge 55902 (= bound + offset, not 65902).
        var mapped = RelayRouting.Decide(IPAddress.Loopback, 55902, true, true, Default, catalog, Refused);
        Assert.That(mapped.Target, Is.EqualTo(new IPEndPoint(IPAddress.Loopback, 55902)));
        Assert.That(mapped.Realm, Is.EqualTo("s6"));

        var s9 = RelayRouting.Decide(IPAddress.Loopback, 46001, true, true, Default, catalog, Refused);
        Assert.That(s9.Target, Is.EqualTo(new IPEndPoint(IPAddress.Loopback, 56001)));
        Assert.That(s9.Realm, Is.EqualTo("s9"));
    }

    [Test]
    public void OnlyGameEndpointsOfAKnownRealmAreRelayed()
    {
        var catalog = Catalog(Snapshot("s6", 10_000, Endpoint("ConnectServer", 44406, 44406, 54406), Endpoint("GameServer", 45901, 45901, 55901)));
        var decision = RelayRouting.Decide(IPAddress.Loopback, 46001, true, true, Default, catalog, Refused);
        Assert.That(decision.Target, Is.Null, "Season 9 isn't running (no snapshot): its port isn't relayed");
        Assert.That(decision.Refusal, Does.Contain("no game endpoint"));
        Assert.That(RelayRouting.Decide(IPAddress.Loopback, 3389, true, true, Default, catalog, Refused).Target, Is.Null);
        Assert.That(RelayRouting.Decide(IPAddress.Loopback, 45901, true, true, Default, catalog, Refused).Target, Is.Not.Null);
    }

    [Test]
    public void ServerWithoutBridgeListenerIsAnOffsetMismatch()
    {
        var catalog = Catalog(Snapshot("s6", 0, Endpoint("GameServer", 45901, 45901, null)));
        var decision = RelayRouting.Decide(IPAddress.Loopback, 45901, true, true, Default, catalog, Refused);
        Assert.That(decision.Target, Is.Null);
        Assert.That(decision.Refusal, Does.Contain("no web bridge listener"));
    }

    [Test]
    public void RemoteGameServerIsDialledAsItIs()
    {
        var remote = IPAddress.Parse("198.51.100.7");
        var decision = RelayRouting.Decide(remote, 45901, true, true, Default, null, Refused);
        Assert.That(decision.Target, Is.EqualTo(new IPEndPoint(remote, 45901)));
        Assert.That(decision.SendsAddress, Is.False);
    }

    [Test]
    public void EveryRealmsAdminPortIncludingClassicIsRefusedAndGamePortsAreAllowed()
    {
        Assert.That(Refused(8095), Is.True, "Season 6.3 admin port");
        Assert.That(Refused(8096), Is.True, "Season 9 admin port");
        Assert.That(Refused(8097), Is.True, "Arena admin port");
        Assert.That(Refused(8098), Is.True, "Classic 0.97d admin port");
        Assert.That(RelayRouting.Decide(IPAddress.Loopback, 8098, true, true, Default, null, Refused).Target, Is.Null, "Classic admin port refused without snapshot");

        foreach (var season in HnmoSeasonInstance.AllSeasons)
        {
            var realmAdminPort = 8095 + season.AdminPortOffset;
            Assert.That(Refused(realmAdminPort), Is.True, $"{season.Key} admin port {realmAdminPort}");
            Assert.That(RelayPorts.AdminPortsFor(8095), Does.Contain(realmAdminPort));
            Assert.That(RelayRouting.Decide(IPAddress.Loopback, realmAdminPort, true, true, Default, null, Refused).Target, Is.Null);

            var realmGameConnectPort = 44406 + season.ConnectPortOffset;
            Assert.That(Refused(realmGameConnectPort), Is.False, $"{season.Key} connect port negative control");
            Assert.That(RelayRouting.Decide(IPAddress.Loopback, realmGameConnectPort, true, true, Default, null, Refused).Target, Is.EqualTo(new IPEndPoint(IPAddress.Loopback, realmGameConnectPort + 10_000)));
        }

        Assert.That(Refused(45901), Is.False, "Season 6.3 game port negative control");
        Assert.That(Refused(46001), Is.False, "Season 9 game port negative control");
        Assert.That(Refused(46101), Is.False, "Arena game port negative control");
        Assert.That(Refused(46201), Is.False, "Classic 0.97d game port negative control");
    }

    internal static RealmEndpointCatalog Catalog(params RealmEndpointSnapshot[] snapshots)
    {
        var catalog = new RealmEndpointCatalog(() => snapshots.Select(s => new RealmSource(s.Realm, "http://127.0.0.1:1", true, 0)).ToList(), null, () => null);
        foreach (var snapshot in snapshots)
        {
            catalog.Set(snapshot);
        }

        return catalog;
    }

    internal static RealmEndpointSnapshot Snapshot(string realm, int offset, params RealmEndpointInfo[] endpoints) =>
        new(realm, 1234, DateTime.UtcNow, offset, null, endpoints);

    internal static RealmEndpointInfo Endpoint(string role, int primary, int advertised, int? bridge, string bridgeState = "Bound", string? error = null) =>
        new(role, 0, "6.3 English", "0.0.0.0", primary, "Bound", "127.0.0.1", advertised, "127.0.0.1", bridge, bridge is null ? "Off" : bridgeState, error, 0, null);
}
