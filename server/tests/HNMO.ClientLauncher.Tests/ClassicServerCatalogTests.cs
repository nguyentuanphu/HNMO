// <copyright file="ClassicServerCatalogTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.IO;
using System.Runtime.Versioning;
using NUnit.Framework;

/// <summary>
/// Regression tests for Classic 0.97d server catalog selection and browser play navigation.
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
public sealed class ClassicServerCatalogTests
{
    /// <summary>
    /// Ensures <see cref="ServerCatalog.ResolvePreferredSeason"/> selects online Classic when S6 and S9 are disabled
    /// and updates the saved port accordingly.
    /// </summary>
    [Test]
    public void ServerCatalog_ResolvePreferredSeason_SelectsOnlineClassicWhenS6AndS9Disabled()
    {
        var existing = new SavedServerEntry
        {
            ServerId = "srv-classic",
            Name = "HNMO Classic",
            Host = "127.0.0.1",
            Port = 44406,
            SelectedSeason = "s6",
            Seasons =
            [
                new ServerSeasonOption { Id = "classic", Name = "Classic 0.97d", Badge = "0.97d", Port = 44706, Online = true },
            ],
        };

        var preferred = ServerCatalog.ResolvePreferredSeason(existing);
        Assert.That(preferred, Is.EqualTo(("classic", 44706)));
        Assert.That(ServerCatalog.SynchronizeSelectedSeasonPort(existing), Is.True);
        Assert.That(existing.SelectedSeason, Is.EqualTo("classic"));
        Assert.That(existing.Port, Is.EqualTo(44706));

        // Verify MainForm.cs propagates ?season= instead of raw #play.
        var dir = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "server", "src", "ClientLauncher", "MainForm.cs")))
        {
            dir = dir.Parent;
        }

        var mainFormPath = Path.Combine(dir!.FullName, "server", "src", "ClientLauncher", "MainForm.cs");
        var src = File.ReadAllText(mainFormPath);
        Assert.That(src, Does.Not.Contain("var target = url.TrimEnd('/') + \"/account.html#play\";"), "PlayInBrowser must pass ?season= instead of raw #play");
    }
}
