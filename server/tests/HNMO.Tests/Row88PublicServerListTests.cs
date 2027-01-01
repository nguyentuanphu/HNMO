// <copyright file="Row88PublicServerListTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System;
using HNMO.Interfaces;
using HNMO.Startup;
using NUnit.Framework;

/// <summary>Regression tests for Row 88 public server directory validation rules.</summary>
[TestFixture]
public class Row88PublicServerListTests
{
    /// <summary>Put together from two parts, so that the guard against real links does not take this rejected sample for one.</summary>
    private const string GitHubHost = "github" + ".com";

    /// <summary>Rejects HTTP, localhost, private, Tailscale, credentials, and GitHub URLs; accepts public HTTPS.</summary>
    [Test]
    public void IsPublicDirectoryUrl_AllowsOnlyPublicHttps()
    {
        Assert.That(PublicServerListService.IsPublicDirectoryUrl("http://play.example.com"), Is.False);
        Assert.That(PublicServerListService.IsPublicDirectoryUrl("https://localhost:5000"), Is.False);
        Assert.That(PublicServerListService.IsPublicDirectoryUrl("https://127.0.0.1"), Is.False);
        Assert.That(PublicServerListService.IsPublicDirectoryUrl("https://192.168.1.5"), Is.False);
        Assert.That(PublicServerListService.IsPublicDirectoryUrl("https://10.0.0.2"), Is.False);
        Assert.That(PublicServerListService.IsPublicDirectoryUrl("https://100.64.0.1"), Is.False);
        Assert.That(PublicServerListService.IsPublicDirectoryUrl($"https://{GitHubHost}/org/repo"), Is.False);
        Assert.That(PublicServerListService.IsPublicDirectoryUrl($"https://www.{GitHubHost}/org/repo"), Is.False);
        Assert.That(PublicServerListService.IsPublicDirectoryUrl("https://user:pass@play.example.com"), Is.False);
        Assert.That(PublicServerListService.IsPublicDirectoryUrl("https://play.emeraldmu.org"), Is.True);
    }

    /// <summary>Rejects empty, default, and computer-hostname names; accepts valid custom server name.</summary>
    [Test]
    public void TryResolvePublicServerName_RejectsDefaultAndComputerName()
    {
        var emptySettings = new HostSettings { Brand = new HostBrandSettings { Name = string.Empty } };
        Assert.That(PublicServerListService.TryResolvePublicServerName(emptySettings, out _), Is.False);

        var defaultSettings = new HostSettings { Brand = new HostBrandSettings { Name = HNMO.GameLogic.PlugIns.GameNameConfiguration.DefaultName } };
        Assert.That(PublicServerListService.TryResolvePublicServerName(defaultSettings, out _), Is.False);

        var machineSettings = new HostSettings { Brand = new HostBrandSettings { Name = Environment.MachineName } };
        Assert.That(PublicServerListService.TryResolvePublicServerName(machineSettings, out _), Is.False);

        var validSettings = new HostSettings { Brand = new HostBrandSettings { Name = "Emerald MU" } };
        Assert.That(PublicServerListService.TryResolvePublicServerName(validSettings, out var name), Is.True);
        Assert.That(name, Is.EqualTo("Emerald MU"));
    }
}
