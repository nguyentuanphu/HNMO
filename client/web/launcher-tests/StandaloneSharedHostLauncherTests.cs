using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Unit tests for 1.0.9 i301 Slice 5: pinned standalone Shared Host resolution and process environment builders.
/// </summary>
[TestFixture]
public class StandaloneSharedHostLauncherTests
{
    [Test]
    public void StandaloneSharedHostPinsAdminUrlAndConnectPortForClassicOnlyAndS9Only()
    {
        var options = new LauncherOptions
        {
            AdminUrl = "http://127.0.0.1:8095",
            ConnectServerPort = 44406,
            StandaloneSharedHostMode = true,
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ClassicEnabled = true,
        };

        var classicOnly = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            ConnectServerPort = 44406,
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ClassicEnabled = true,
        };

        var s9Only = new HostSettings
        {
            StandaloneSharedHostMode = true,
            AdminPort = 8095,
            ConnectServerPort = 44406,
            SeasonSixEnabled = false,
            SeasonNineEnabled = true,
            ClassicEnabled = false,
        };

        Assert.Multiple(() =>
        {
            Assert.That(options.PrimaryAdminUrl, Is.EqualTo("http://127.0.0.1:8095"));
            Assert.That(options.PrimaryConnectServerPort, Is.EqualTo(44406));
            Assert.That(GameLauncher.ResolveHostAdminUrl(options, classicOnly), Is.EqualTo("http://127.0.0.1:8095"));
            Assert.That(GameLauncher.ResolveHostConnectPort(options, classicOnly), Is.EqualTo(44406));
            Assert.That(ControlEndpoints.ResolvePrimaryConnectServerPort(null, options, classicOnly), Is.EqualTo(44406));
            Assert.That(GameLauncher.ResolveHostAdminUrl(options, s9Only), Is.EqualTo("http://127.0.0.1:8095"));
            Assert.That(GameLauncher.ResolveHostConnectPort(options, s9Only), Is.EqualTo(44406));
        });
    }

    [Test]
    public void LegacyAllInOneModeKeepsFloatingPrimaryPromotion()
    {
        var options = new LauncherOptions
        {
            AdminUrl = "http://127.0.0.1:8095",
            ConnectServerPort = 44406,
            StandaloneSharedHostMode = false,
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ClassicEnabled = true,
        };

        var classicOnly = new HostSettings
        {
            StandaloneSharedHostMode = false,
            AdminPort = 8095,
            ConnectServerPort = 44406,
            SeasonSixEnabled = false,
            SeasonNineEnabled = false,
            ClassicEnabled = true,
        };

        Assert.Multiple(() =>
        {
            Assert.That(options.PrimaryAdminUrl, Is.EqualTo("http://127.0.0.1:8098"));
            Assert.That(options.PrimaryConnectServerPort, Is.EqualTo(44706));
            Assert.That(GameLauncher.ResolveHostAdminUrl(options, classicOnly), Is.EqualTo("http://127.0.0.1:8098"));
            Assert.That(GameLauncher.ResolveHostConnectPort(options, classicOnly), Is.EqualTo(44706));
        });
    }

    [Test]
    public void EnvironmentBuildersEmitExpectedHostAndRealmVariables()
    {
        var sharedEnv = GameLauncher.BuildSharedHostEnvironment("test-host-token", "hnmo");
        var realmEnv = GameLauncher.BuildRealmProcessEnvironment("s9", "http://127.0.0.1:8095/", "test-host-token", splitSeasonSixDatabase: true);

        Assert.Multiple(() =>
        {
            Assert.That(sharedEnv["HNMO_HOST_MODE"], Is.EqualTo("shared"));
            Assert.That(sharedEnv["HNMO_HOST_SETUP_TOKEN"], Is.EqualTo("test-host-token"));
            Assert.That(sharedEnv["HNMO_SHARED_DB_NAME"], Is.EqualTo("hnmo"));

            Assert.That(realmEnv["HNMO_HOST_MODE"], Is.EqualTo("realm"));
            Assert.That(realmEnv["HNMO_SEASON"], Is.EqualTo("s9"));
            Assert.That(realmEnv["HNMO_SHARED_HOST_URL"], Is.EqualTo("http://127.0.0.1:8095"));
            Assert.That(realmEnv["HNMO_HOST_SETUP_TOKEN"], Is.EqualTo("test-host-token"));
            Assert.That(realmEnv["HNMO_SPLIT_S6_DB"], Is.EqualTo("1"));
        });
    }
}
