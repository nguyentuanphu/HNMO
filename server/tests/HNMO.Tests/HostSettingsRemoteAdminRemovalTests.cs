// <copyright file="HostSettingsRemoteAdminRemovalTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using HNMO.Interfaces;
using NUnit.Framework;

/// <summary>
/// Verifies that <c>HostSettings.RemoteAdminEnabled</c> is removed while older <c>settings.json</c> files
/// containing <c>"RemoteAdminEnabled": true</c> continue to load cleanly.
/// </summary>
[TestFixture]
public class HostSettingsRemoteAdminRemovalTests
{
    /// <summary>Old settings files with RemoteAdminEnabled still deserialize cleanly.</summary>
    [Test]
    public void OldSettingsWithRemoteAdminEnabled_StillLoadCleanly()
    {
        Assert.That(typeof(HostSettings).GetProperty("RemoteAdminEnabled"), Is.Null);

        var tempDir = Path.Combine(Path.GetTempPath(), "hnmo-rem-ra-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            var settingsPath = Path.Combine(tempDir, "settings.json");
            File.WriteAllText(settingsPath, """{"SeasonSixEnabled": true, "RemoteAdminEnabled": true, "AdminPort": 18095}""");

            var loaded = HostSettingsStore.TryLoad(settingsPath);
            Assert.That(loaded, Is.Not.Null);
            Assert.That(loaded!.SeasonSixEnabled, Is.True);
            Assert.That(loaded.AdminPort, Is.EqualTo(18095));
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}
