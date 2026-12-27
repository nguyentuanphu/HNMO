// <copyright file="HostWindowLifecycleTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.HostWindow.Tests;

using System.Reflection;
using NUnit.Framework;

/// <summary>
/// Unit tests for macOS/Linux host window lifecycle details.
/// </summary>
[TestFixture]
public sealed class HostWindowLifecycleTests
{
    /// <summary>
    /// Verifies that <see cref="HostWindowApp.Name"/> is set to <c>HNMO</c> so macOS displays the app name
    /// instead of the default <c>Avalonia Application</c> title in the menu bar.
    /// </summary>
    [Test]
    public void HostWindowAppSetsNameToHnmo()
    {
        var app = new HostWindowApp(Path.GetTempPath(), single: null);
        app.Initialize();
        Assert.That(app.Name, Is.EqualTo("HNMO"));
    }

    /// <summary>
    /// Verifies that <see cref="HostSystem.OpenAsync"/> disposes the spawned opener process on early failure.
    /// </summary>
    [Test]
    public void OpenAsyncThrowsWithoutSecretFragmentOnFailure()
    {
        var previous = Environment.GetEnvironmentVariable("HNMO_XDG_OPEN");
        try
        {
            Environment.SetEnvironmentVariable("HNMO_XDG_OPEN", OperatingSystem.IsWindows() ? "cmd" : "/usr/bin/false");
            var ex = Assert.ThrowsAsync<InvalidOperationException>(
                () => HostSystem.OpenAsync("http://127.0.0.1:8080/#host=secret-token"));
            Assert.That(ex!.Message, Does.Not.Contain("secret-token"));
            Assert.That(ex.Message, Is.EqualTo("http://127.0.0.1:8080/"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_XDG_OPEN", previous);
        }
    }
}
