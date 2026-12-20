// <copyright file="LaunchArgumentsTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.Tests;

using System.IO;
using System.Runtime.Versioning;

/// <summary>
/// Tests for the arguments main.exe gets and for finding main.exe.
/// </summary>
[TestFixture]
[SupportedOSPlatform("windows")]
internal class LaunchArgumentsTest
{
    /// <summary>
    /// Host and port are separate arguments in the form the client reads (<c>/u</c>, <c>/p</c>).
    /// </summary>
    [Test]
    public void BuildsSeparateArguments()
    {
        Assert.That(Launcher.BuildArguments("203.0.113.7", 44406), Is.EqualTo(new[] { "connect", "/u203.0.113.7", "/p44406" }));
    }

    /// <summary>
    /// Bad values are refused instead of producing a command line the client would misread.
    /// </summary>
    /// <param name="address">The address.</param>
    /// <param name="port">The port.</param>
    [TestCase("", 44406)]
    [TestCase("1.2.3.4 /u5.6.7.8", 44406)]
    [TestCase("1.2.3.4", 0)]
    [TestCase("1.2.3.4", 65536)]
    public void RefusesBadValues(string address, int port)
    {
        Assert.That(() => Launcher.BuildArguments(address, port), Throws.InstanceOf<ArgumentException>());
    }

    /// <summary>
    /// A host name goes to the client as written (the client resolves it again on each connect), as does an IP literal.
    /// </summary>
    /// <param name="profileHost">The profile's host.</param>
    /// <param name="expected">What /u carries.</param>
    [TestCase("play.example.com", "play.example.com")]
    [TestCase("  play.example.com ", "play.example.com")]
    [TestCase("localhost", "localhost")]
    [TestCase("203.0.113.7", "203.0.113.7")]
    [TestCase("127.0.0.1", "127.0.0.1")]
    public void PassesTheProfileHostNotAResolvedAddress(string profileHost, string expected)
    {
        Assert.That(Launcher.ClientHost(profileHost), Is.EqualTo(expected));
        Assert.That(
            Launcher.CreateStartInfo(@"C:\games\Main.exe", Launcher.ClientHost(profileHost)!, 44406).ArgumentList,
            Is.EqualTo(new[] { "connect", $"/u{expected}", "/p44406" }));
    }

    /// <summary>
    /// A host the client could not take (empty, spaces, longer than its 255-character buffer) is not passed.
    /// </summary>
    [Test]
    public void RefusesHostsTheClientCannotTake()
    {
        Assert.That(Launcher.ClientHost(null), Is.Null);
        Assert.That(Launcher.ClientHost("   "), Is.Null);
        Assert.That(Launcher.ClientHost("a b"), Is.Null);
        Assert.That(Launcher.ClientHost(new string('a', Launcher.MaxClientHostLength)), Is.Not.Null);
        Assert.That(Launcher.ClientHost(new string('a', Launcher.MaxClientHostLength + 1)), Is.Null);
        Assert.That(() => Launcher.BuildArguments(new string('a', Launcher.MaxClientHostLength + 1), 44406), Throws.InstanceOf<ArgumentException>());
    }

    /// <summary>
    /// The start info uses the argument list, a full path and the game folder as working directory.
    /// </summary>
    [Test]
    public void StartInfo()
    {
        var exe = Path.Combine(Path.GetTempPath(), "some game", "Main.exe");
        var info = Launcher.CreateStartInfo(exe, "10.0.0.5", 44416);
        Assert.That(info.FileName, Is.EqualTo(Path.GetFullPath(exe)));
        Assert.That(info.ArgumentList, Is.EqualTo(new[] { "connect", "/u10.0.0.5", "/p44416" }));
        Assert.That(info.WorkingDirectory, Is.EqualTo(Path.GetDirectoryName(Path.GetFullPath(exe))));
    }

    /// <summary>
    /// StartInfo always sets <c>HNMO_CONFIG_PATH</c> (defaulting to <see cref="LauncherPaths.UserConfigPath"/>)
    /// and sets <c>HNMO_REALM</c> only when a valid realm/season key is supplied.
    /// </summary>
    [Test]
    public void StartInfoPassesConfigPathAndOptionalRealm()
    {
        var exe = Path.Combine(Path.GetTempPath(), "some game", "Main.exe");
        var defaultInfo = Launcher.CreateStartInfo(exe, "10.0.0.5", 44416);
        Assert.That(defaultInfo.UseShellExecute, Is.False);
        Assert.That(defaultInfo.Environment["HNMO_CONFIG_PATH"], Is.EqualTo(LauncherPaths.UserConfigPath));
        Assert.That(defaultInfo.Environment.ContainsKey("HNMO_REALM"), Is.False);

        var customCfg = Path.Combine(Path.GetTempPath(), "custom-hnmo", "config.ini");
        var realmInfo = Launcher.CreateStartInfo(exe, "10.0.0.5", 44506, configPath: customCfg, realm: "  S9 ");
        Assert.That(realmInfo.Environment["HNMO_CONFIG_PATH"], Is.EqualTo(customCfg));
        Assert.That(realmInfo.Environment["HNMO_REALM"], Is.EqualTo("s9"));

        var badRealmInfo = Launcher.CreateStartInfo(exe, "10.0.0.5", 44506, realm: "../s9;bad");
        Assert.That(badRealmInfo.Environment.ContainsKey("HNMO_REALM"), Is.False);

        // Invalid explicit configPath values (relative or containing control chars) are rejected.
        Assert.That(
            () => Launcher.CreateStartInfo(exe, "10.0.0.5", 44506, configPath: "relative/config.ini"),
            Throws.InstanceOf<ArgumentException>());
        Assert.That(
            () => Launcher.CreateStartInfo(exe, "10.0.0.5", 44506, configPath: customCfg + "\n"),
            Throws.InstanceOf<ArgumentException>());

        // Inherited HNMO_REALM is cleared when realm is unset or invalid.
        var previousRealm = Environment.GetEnvironmentVariable("HNMO_REALM");
        try
        {
            Environment.SetEnvironmentVariable("HNMO_REALM", "s9");
            var clearedNullRealm = Launcher.CreateStartInfo(exe, "10.0.0.5", 44506, configPath: customCfg, realm: null);
            Assert.That(clearedNullRealm.Environment.ContainsKey("HNMO_REALM"), Is.False);

            var clearedBadRealm = Launcher.CreateStartInfo(exe, "10.0.0.5", 44506, configPath: customCfg, realm: "bad/realm");
            Assert.That(clearedBadRealm.Environment.ContainsKey("HNMO_REALM"), Is.False);
        }
        finally
        {
            Environment.SetEnvironmentVariable("HNMO_REALM", previousRealm);
        }
    }

    /// <summary>
    /// Missing or relative <c>LOCALAPPDATA</c> never crashes <see cref="Launcher.CreateStartInfo"/>.
    /// </summary>
    [Test]
    public void CreateStartInfoDoesNotThrowWhenLocalAppDataMissingOrRelative()
    {
        var exe = Path.Combine(Path.GetTempPath(), "some game", "Main.exe");
        var previousLocalAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        try
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", "relative/local");
            Assert.That(() => Launcher.CreateStartInfo(exe, "10.0.0.5", 44416), Throws.Nothing);

            Environment.SetEnvironmentVariable("LOCALAPPDATA", string.Empty);
            Assert.That(() => Launcher.CreateStartInfo(exe, "10.0.0.5", 44416), Throws.Nothing);
        }
        finally
        {
            Environment.SetEnvironmentVariable("LOCALAPPDATA", previousLocalAppData);
        }
    }

    /// <summary>
    /// A path written with forward slashes becomes backslashes, so the client's "/u" search can't hit the path.
    /// </summary>
    [Test]
    public void StartInfoNormalizesSlashes()
    {
        var info = Launcher.CreateStartInfo("C:/games/user/Main.exe", "10.0.0.5", 1);
        Assert.That(info.FileName, Does.Not.Contain("/"));
    }

    /// <summary>
    /// main.exe is found next to the launcher (empty or relative remembered path), at an absolute remembered path,
    /// and not at all when missing.
    /// </summary>
    [Test]
    public void LocatesMainExe()
    {
        var launcherDirectory = Path.Combine(Path.GetTempPath(), "hnmo-locator-" + Guid.NewGuid().ToString("N"));
        var gameDirectory = Path.Combine(launcherDirectory, "game");
        var otherDirectory = Path.Combine(launcherDirectory, "client");
        Directory.CreateDirectory(gameDirectory);
        Directory.CreateDirectory(otherDirectory);
        try
        {
            Assert.That(GameExeLocator.Resolve(null, launcherDirectory), Is.Null);

            var defaultExe = Path.Combine(gameDirectory, "HNMO-game.exe");
            File.WriteAllText(defaultExe, string.Empty);
            var elsewhere = Path.Combine(otherDirectory, "HNMO-game.exe");
            File.WriteAllText(elsewhere, string.Empty);

            Assert.That(GameExeLocator.Resolve(null, launcherDirectory), Is.EqualTo(defaultExe));
            Assert.That(GameExeLocator.Resolve("  ", launcherDirectory), Is.EqualTo(defaultExe));
            Assert.That(GameExeLocator.Resolve(@"game\HNMO-game.exe", launcherDirectory), Is.EqualTo(defaultExe));
            Assert.That(GameExeLocator.Resolve(@"client\HNMO-game.exe", launcherDirectory), Is.EqualTo(elsewhere));
            Assert.That(GameExeLocator.Resolve(elsewhere, Path.GetTempPath()), Is.EqualTo(elsewhere));
            Assert.That(GameExeLocator.Resolve(Path.Combine(otherDirectory, "Missing.exe"), launcherDirectory), Is.Null);
        }
        finally
        {
            Directory.Delete(launcherDirectory, recursive: true);
        }
    }
}
