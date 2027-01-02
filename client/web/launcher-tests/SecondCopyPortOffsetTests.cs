// <copyright file="SecondCopyPortOffsetTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Launcher.Tests;

using HNMO.Interfaces;
using HNMO.Web;
using NUnit.Framework;

/// <summary>
/// Verifies that <see cref="LauncherOptions.FolderPortOffset"/> (<c>HNMO_PORT_OFFSET</c>) shifts the ConnectServer
/// ports queried by <see cref="Program.BuildRealmSources"/> and <see cref="Program.BuildSharedHostSource"/> while
/// leaving default-port starts (offset 0) unchanged.
/// </summary>
[TestFixture]
public sealed class SecondCopyPortOffsetTests
{
    [Test]
    public void BuildRealmSourcesAndSharedHostSource_ApplyFolderPortOffset_WithoutChangingDefaultZero()
    {
        var live = new HostSettings
        {
            ConnectServerPort = 44406,
            AdminPort = 8095,
            SeasonSixEnabled = true,
            StandaloneSharedHostMode = true,
        };
        var defaultOpts = new LauncherOptions { ConnectServerPort = 44406, FolderPortOffset = 0, StandaloneSharedHostMode = true };
        var shiftedOpts = new LauncherOptions { ConnectServerPort = 44406, FolderPortOffset = 2000, StandaloneSharedHostMode = true };

        string AdminAt(int offset, int? port) => $"http://127.0.0.1:{(port ?? 8095) + offset}";

        var defaultS6 = Program.BuildRealmSources(live, defaultOpts, AdminAt).Single(r => r.Realm == HnmoSeasonInstance.SeasonSix);
        var defaultShared = Program.BuildSharedHostSource(live, defaultOpts, AdminAt)!;

        var shiftedS6 = Program.BuildRealmSources(live, shiftedOpts, AdminAt).Single(r => r.Realm == HnmoSeasonInstance.SeasonSix);
        var shiftedShared = Program.BuildSharedHostSource(live, shiftedOpts, AdminAt)!;

        Assert.Multiple(() =>
        {
            Assert.That(defaultS6.ConnectServerPort, Is.EqualTo(44406));
            Assert.That(defaultShared.ConnectServerPort, Is.EqualTo(44406));
            Assert.That(shiftedS6.ConnectServerPort, Is.EqualTo(46406));
            Assert.That(shiftedShared.ConnectServerPort, Is.EqualTo(46406));
        });
    }

    [Test]
    public void HostSettings_PortOffset_DefaultsToZeroAndRoundTrips()
    {
        var defaults = new HostSettings();
        Assert.That(defaults.PortOffset, Is.EqualTo(0));

        var custom = new HostSettings { PortOffset = 2000 };
        Assert.That(DeveloperFolderPortPlanner.ApplyOffset(45901, custom.PortOffset), Is.EqualTo(47901));
        Assert.That(DeveloperFolderPortPlanner.ApplyOffset(45980, custom.PortOffset), Is.EqualTo(47980));
        Assert.That(DeveloperFolderPortPlanner.ApplyOffset(45901, defaults.PortOffset), Is.EqualTo(45901));
    }

    [Test]
    public void ResolveConnectServerPort_WhenLiveIsNull_DoesNotDoubleShiftAlreadyShiftedOptions()
    {
        var alreadyShiftedOptions = new LauncherOptions
        {
            ConnectServerPort = 46406,
            FolderPortOffset = 2000,
            StandaloneSharedHostMode = true,
        };
        string AdminAt(int offset, int? port) => $"http://127.0.0.1:{(port ?? 8095) + offset}";

        var s6 = Program.BuildRealmSources(live: null, alreadyShiftedOptions, AdminAt).Single(r => r.Realm == HnmoSeasonInstance.SeasonSix);
        var shared = Program.BuildSharedHostSource(live: null, alreadyShiftedOptions, AdminAt)!;

        Assert.Multiple(() =>
        {
            Assert.That(GameLauncher.ResolveConnectServerPort(live: null, alreadyShiftedOptions), Is.EqualTo(46406));
            Assert.That(s6.ConnectServerPort, Is.EqualTo(46406));
            Assert.That(shared.ConnectServerPort, Is.EqualTo(46406));
        });
    }

    [Test]
    public void ResolveAdminPort_ShiftsLiveOnly_AndDoesNotDoubleShiftAlreadyShiftedOptions()
    {
        var live = new HostSettings { AdminPort = 8095 };
        var shiftedOptions = new LauncherOptions { AdminUrl = "http://127.0.0.1:10095", FolderPortOffset = 2000 };
        var defaultOptions = new LauncherOptions { AdminUrl = "http://127.0.0.1:8095", FolderPortOffset = 0 };

        Assert.Multiple(() =>
        {
            Assert.That(GameLauncher.ResolveAdminPort(live, shiftedOptions), Is.EqualTo(10095));
            Assert.That(GameLauncher.ResolveAdminPort(live: null, shiftedOptions), Is.EqualTo(10095));
            Assert.That(GameLauncher.ResolveAdminPort(live, defaultOptions), Is.EqualTo(8095));
            Assert.That(GameLauncher.ResolveAdminPort(live: null, defaultOptions), Is.EqualTo(8095));
        });
    }
}
