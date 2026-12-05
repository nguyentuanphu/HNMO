// The game server programs' start line from HostSettings.GameAddress: the local default stays "-resolveIP:loopback"
// without the gateway mode; a public address or "public" starts them in gateway mode with the refresh interval.
using HNMO.Network;
using NUnit.Framework;

namespace HNMO.Launcher.Tests;

[TestFixture]
public class ServerStartArgumentsTests
{
    [TestCase(null)]
    [TestCase("")]
    [TestCase("   ")]
    [TestCase("http://not-an-address")]
    public void TheLocalDefaultKeepsLoopback(string? gameAddress)
    {
        Assert.That(ServerStartArguments.For(gameAddress), Is.EqualTo(new[] { "-autostart", "-resolveIP:loopback", "-deamon" }));
        Assert.That(ServerStartArguments.IsGatewayMode(gameAddress), Is.False);

        var environment = new Dictionary<string, string?>
        {
            [AdvertisedAddressPolicy.GatewayModeVariable] = "1",
            [AdvertisedAddressRefresher.IntervalVariable] = "60",
            ["OTHER"] = "kept",
        };
        ServerStartArguments.ApplyEnvironment(environment, gameAddress, 300);
        Assert.That(environment.ContainsKey(AdvertisedAddressPolicy.GatewayModeVariable), Is.False, "not inherited by accident");
        Assert.That(environment.ContainsKey(AdvertisedAddressRefresher.IntervalVariable), Is.False);
        Assert.That(environment["OTHER"], Is.EqualTo("kept"));
    }

    [TestCase("public", "-resolveIP:public")]
    [TestCase(" Public ", "-resolveIP:public")]
    [TestCase("play.example.com", "-resolveIP:play.example.com")]
    [TestCase(" 203.0.113.10 ", "-resolveIP:203.0.113.10")]
    public void AGameAddressStartsTheGatewayMode(string gameAddress, string expected)
    {
        Assert.That(ServerStartArguments.For(gameAddress), Is.EqualTo(new[] { "-autostart", expected, "-deamon" }));
        Assert.That(ServerStartArguments.For(gameAddress), Has.None.EqualTo(ServerStartArguments.LoopbackArgument));

        var environment = new Dictionary<string, string?>();
        ServerStartArguments.ApplyEnvironment(environment, gameAddress, 120);
        Assert.That(environment[AdvertisedAddressPolicy.GatewayModeVariable], Is.EqualTo("1"));
        Assert.That(environment[AdvertisedAddressRefresher.IntervalVariable], Is.EqualTo("120"));

        ServerStartArguments.ApplyEnvironment(environment, gameAddress, 0);
        Assert.That(environment[AdvertisedAddressRefresher.IntervalVariable], Is.EqualTo("0"), "0 turns the refresh off");
    }

    [Test]
    public void TheServerReadsTheArgumentAsTheLauncherMeantIt()
    {
        // The server's own parser (IpAddressResolverFactory) turns each start line into the intended resolver.
        Assert.That(IpAddressResolverFactory.DetermineBestFittingResolver(ServerStartArguments.For(null)).Type, Is.EqualTo(IpResolverType.Loopback));
        Assert.That(IpAddressResolverFactory.DetermineBestFittingResolver(ServerStartArguments.For("public")).Type, Is.EqualTo(IpResolverType.Public));
        var byName = IpAddressResolverFactory.DetermineBestFittingResolver(ServerStartArguments.For("play.example.com"));
        Assert.That(byName.Type, Is.EqualTo(IpResolverType.Custom));
        Assert.That(byName.Parameter, Is.EqualTo("play.example.com"));
    }
}
