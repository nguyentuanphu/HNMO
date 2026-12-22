// <copyright file="UserStoreTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.ClientLauncher.MacOs.Tests;

using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HNMO.ClientLauncher.Core;

/// <summary>
/// Tests of the per-user store both launchers share: the player's config.ini, the server list and the launcher's settings.
/// </summary>
[TestFixture]
public sealed class UserStoreTests
{
    private string _root = string.Empty;

    /// <summary>Gets the config.ini of the player, in a folder with a name outside ASCII.</summary>
    private string Target => Path.Combine(this._root, "Nguyễn Văn Đạt", "HNMO", "config.ini");

    private string OldInstall => Path.Combine(this._root, "Trò chơi cũ");

    private string OldConfig => Path.Combine(this.OldInstall, "config.ini");

    /// <summary>Creates the folders.</summary>
    [SetUp]
    public void SetUp()
    {
        this._root = Path.Combine(Path.GetTempPath(), "hnmo-user-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this.OldInstall);
    }

    /// <summary>Removes the folders.</summary>
    [TearDown]
    public void TearDown() => Directory.Delete(this._root, recursive: true);

    /// <summary>A new player gets what a new install's config.ini held.</summary>
    [Test]
    public void NewPlayerGetsTheGamesDefaults()
    {
        Assert.That(UserGameConfig.EnsureSeeded(this.OldInstall, this.Target), Is.True);

        var settings = ConfigIniSettingsStore.Load(this.Target);
        Assert.Multiple(() =>
        {
            Assert.That((settings.Width, settings.Height, settings.Windowed), Is.EqualTo((1024, 768, true)));
            Assert.That((settings.SoundVolume, settings.MusicVolume), Is.EqualTo((5, 5)));
            Assert.That(settings.GetQualityPreset(), Is.EqualTo(GraphicsQualityPreset.High));
            Assert.That(File.ReadAllLines(this.Target), Does.Contain("LocalWebHttp=1"));
        });
    }

    /// <summary>The defaults are the ones of the game's own template.</summary>
    [Test]
    public void DefaultsMatchTheGamesTemplate()
    {
        var template = ReadIni(Path.Combine(FindRepositoryRoot(), "client", "src", "bin", "config.ini.template"));
        UserGameConfig.EnsureSeeded(null, this.Target);
        foreach (var (key, value) in ReadIni(this.Target))
        {
            Assert.That(template, Does.ContainKey(key));
            Assert.That(value, Is.EqualTo(template[key]), key);
        }
    }

    /// <summary>An older install's settings are taken over byte by byte, once, and the old file stays.</summary>
    [Test]
    public void OldInstallIsTakenOverOnce()
    {
        byte[] old = [.. "[Window]\r\nWidth=1600\r\nHeight=900\r\n[UI]\r\nFont=Caf"u8, 0xE9, .. "\r\n[LOGIN]\r\nEncryptedUsername=AB12\r\n"u8];
        File.WriteAllBytes(this.OldConfig, old);

        Assert.That(UserGameConfig.EnsureSeeded(this.OldInstall, this.Target), Is.True);
        Assert.That(File.ReadAllBytes(this.Target), Is.EqualTo(old));
        Assert.That(File.ReadAllBytes(this.OldConfig), Is.EqualTo(old));

        File.WriteAllText(this.OldConfig, "[Window]\nWidth=800\n");
        Assert.That(UserGameConfig.EnsureSeeded(this.OldInstall, this.Target), Is.True);
        Assert.That(File.ReadAllBytes(this.Target), Is.EqualTo(old));
        this.AssertNoLeftovers();
    }

    /// <summary>
    /// A busy old file must not be answered with defaults: they would hide the player's settings for good.
    /// </summary>
    [Test]
    public void BusyOldInstallIsTakenOverLater()
    {
        File.WriteAllText(this.OldConfig, "[Window]\nWidth=1600\n");
        using (new FileStream(this.OldConfig, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.That(UserGameConfig.EnsureSeeded(this.OldInstall, this.Target), Is.False);
            Assert.That(File.Exists(this.Target), Is.False);
        }

        Assert.That(UserGameConfig.EnsureSeeded(this.OldInstall, this.Target), Is.True);
        Assert.That(ConfigIniSettingsStore.Load(this.Target).Width, Is.EqualTo(1600));
    }

    /// <summary>A huge old file is no settings file; a new one is made and the old one stays.</summary>
    [Test]
    public void HugeOldFileIsLeftAlone()
    {
        File.WriteAllBytes(this.OldConfig, new byte[UserGameConfig.MaxBytes + 1]);
        Assert.That(UserGameConfig.EnsureSeeded(this.OldInstall, this.Target), Is.True);
        Assert.That(ConfigIniSettingsStore.Load(this.Target).Width, Is.EqualTo(1024));
        Assert.That(new FileInfo(this.OldConfig).Length, Is.EqualTo(UserGameConfig.MaxBytes + 1));
    }

    /// <summary>Two launchers at once end with one whole file.</summary>
    [Test]
    public async Task ManyLaunchersAtOnceLeaveOneWholeFileAsync()
    {
        const string old = "[Window]\nWidth=1600\nHeight=900\n";
        File.WriteAllText(this.OldConfig, old);
        using var gate = new Barrier(8);
        var runs = Enumerable.Range(0, 8).Select(_ => Task.Factory.StartNew(
            () =>
            {
                gate.SignalAndWait();
                return UserGameConfig.EnsureSeeded(this.OldInstall, this.Target);
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default));

        Assert.That(await Task.WhenAll(runs).ConfigureAwait(false), Has.All.True);
        Assert.That(File.ReadAllText(this.Target), Is.EqualTo(old));
        this.AssertNoLeftovers();
    }

    /// <summary>Relative paths and paths with control characters are refused.</summary>
    [Test]
    public void OddPathsAreRefused()
    {
        Assert.Multiple(() =>
        {
            Assert.That(() => UserGameConfig.EnsureSeeded(null, "relative/config.ini"), Throws.ArgumentException);
            Assert.That(() => UserGameConfig.EnsureSeeded(null, this.Target + "\n"), Throws.ArgumentException);
            Assert.That(UserGameConfig.InStore("  ", "relative", this._root), Is.EqualTo(Path.Combine(this._root, "HNMO", "config.ini")));
            Assert.That(UserGameConfig.InStore(null, string.Empty), Is.Null);
        });
    }

    /// <summary>The launcher and the game started by hand use the same file (see ResolveUserConfigPath in the client).</summary>
    [Test]
    public void DefaultPathIsTheOneTheGameFinds()
    {
        var home = Path.Combine(this._root, "home");
        var names = OperatingSystem.IsWindows() ? new[] { "LOCALAPPDATA" } : ["HOME", "XDG_CONFIG_HOME"];
        var before = names.Select(Environment.GetEnvironmentVariable).ToArray();
        try
        {
            Environment.SetEnvironmentVariable(names[0], home);
            var expected = home;
            if (!OperatingSystem.IsWindows())
            {
                Environment.SetEnvironmentVariable("XDG_CONFIG_HOME", null);
                expected = OperatingSystem.IsMacOS() ? Path.Combine(home, "Library", "Application Support") : Path.Combine(home, ".config");
            }

            Assert.That(UserGameConfig.TryGetDefaultPath(), Is.EqualTo(Path.Combine(expected, "HNMO", "config.ini")));
        }
        finally
        {
            for (var i = 0; i < names.Length; i++)
            {
                Environment.SetEnvironmentVariable(names[i], before[i]);
            }
        }
    }

    /// <summary>A save changes only the launcher's own keys, in their own sections, and keeps every other byte.</summary>
    [Test]
    public void SaveKeepsEverythingElse()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(this.Target)!);
        byte[] before = [.. "Width=500\n[Window]\n; Width=777\nWidth=1280\nOwn=42\n[Audio]\nWidth=640\nSoundVolume=3\n[UI]\nFont=Caf"u8, 0xE9, (byte)'\n'];
        File.WriteAllBytes(this.Target, before);

        var settings = ConfigIniSettingsStore.Load(this.Target);
        settings.Width = 1920;
        settings.Height = 1080;
        ConfigIniSettingsStore.Save(this.Target, settings);

        var after = File.ReadAllBytes(this.Target);
        var lines = Encoding.Latin1.GetString(after).ReplaceLineEndings("\n").Split('\n').ToList();
        var window = lines.IndexOf("[Window]");
        var audio = lines.IndexOf("[Audio]");
        Assert.Multiple(() =>
        {
            Assert.That(lines[0], Is.EqualTo("Width=500"));
            Assert.That(lines[window..audio], Does.Contain("; Width=777").And.Contain("Width=1920").And.Contain("Height=1080").And.Contain("Own=42"));
            Assert.That(lines[audio..], Does.Contain("Width=640").And.Contain("SoundVolume=3").And.Contain("Font=Caf\u00E9"));
            Assert.That(after, Does.Contain((byte)0xE9));
        });
        this.AssertNoLeftovers();
    }

    /// <summary>A file which Windows wrote as UTF-16 stays UTF-16.</summary>
    [Test]
    public void SaveKeepsUtf16()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(this.Target)!);
        File.WriteAllText(this.Target, "[Window]\r\nWidth=1600\r\nHeight=900\r\n[UI]\r\nFont=Chữ Việt\r\n", Encoding.Unicode);

        var settings = ConfigIniSettingsStore.Load(this.Target);
        Assert.That(settings.Width, Is.EqualTo(1600));
        settings.SoundVolume = 4;
        ConfigIniSettingsStore.Save(this.Target, settings);

        Assert.That(File.ReadAllBytes(this.Target)[..2], Is.EqualTo(new byte[] { 0xFF, 0xFE }));
        Assert.That(File.ReadAllText(this.Target, Encoding.Unicode), Does.Contain("Font=Chữ Việt").And.Contain("SoundVolume=4"));
    }

    /// <summary>A config.ini which is far too large is kept under another name when the player saves.</summary>
    [Test]
    public void HugeConfigIsKeptAside()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(this.Target)!);
        File.WriteAllBytes(this.Target, new byte[UserGameConfig.MaxBytes + 1]);
        var settings = ConfigIniSettingsStore.Load(this.Target);
        settings.Width = 1600;
        ConfigIniSettingsStore.Save(this.Target, settings);

        Assert.That(ConfigIniSettingsStore.Load(this.Target).Width, Is.EqualTo(1600));
        Assert.That(this.Copies(this.Target), Has.Length.EqualTo(1));
    }

    /// <summary>A read-only config.ini is respected.</summary>
    [Test]
    public void ReadOnlyConfigIsNotReplaced()
    {
        UserGameConfig.EnsureSeeded(null, this.Target);
        var before = File.ReadAllText(this.Target);
        File.SetAttributes(this.Target, FileAttributes.ReadOnly);
        try
        {
            Assert.That(ConfigIniSettingsStore.IsConfigWritable(this.Target), Is.False);
            Assert.That(() => ConfigIniSettingsStore.Save(this.Target, new ConfigIniSettings { Width = 1600 }), Throws.InstanceOf<UnauthorizedAccessException>());
            Assert.That(File.ReadAllText(this.Target), Is.EqualTo(before));
        }
        finally
        {
            File.SetAttributes(this.Target, FileAttributes.Normal);
        }

        Assert.That(ConfigIniSettingsStore.IsConfigWritable(this.Target), Is.True);
    }

    /// <summary>A damaged server list is not simply replaced by the next save.</summary>
    [Test]
    public void DamagedServerListIsKeptAside()
    {
        var path = Path.Combine(this._root, "servers.json");
        const string damaged = "[{\"name\":\"Lorencia\",\"host\":\"lorencia.exa";
        File.WriteAllText(path, damaged);

        Assert.That(ServerCatalog.Load(path), Is.Empty);
        ServerCatalog.Save([new SavedServerEntry { Name = "New", Host = "new.example", Port = 44406 }], path);

        Assert.That(ServerCatalog.Load(path).Single().Host, Is.EqualTo("new.example"));
        Assert.That(File.ReadAllText(this.Copies(path).Single()), Is.EqualTo(damaged));

        // A readable list needs no copy.
        ServerCatalog.Save([], path);
        Assert.That(this.Copies(path), Has.Length.EqualTo(1));
    }

    /// <summary>A server list which was busy when it was read is not lost by the next save.</summary>
    [Test]
    public void BusyServerListIsKeptAside()
    {
        var path = Path.Combine(this._root, "servers.json");
        ServerCatalog.Save([new SavedServerEntry { Name = "Old", Host = "old.example", Port = 44406 }], path);
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.That(ServerCatalog.Load(path), Is.Empty);
        }

        ServerCatalog.Save([], path);
        Assert.That(File.ReadAllText(this.Copies(path).Single()), Does.Contain("old.example"));
    }

    /// <summary>The start information carries the config and the realm in the environment, never on the command line.</summary>
    /// <param name="realm">The realm.</param>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public void StartInfoCarriesConfigAndRealm(string realm)
    {
        var exe = Path.Combine(this._root, "Main");
        var info = GameLauncher.CreateStartInfo(exe, "play.example", 44406, this._root, "alice", "ticket-1", "Host", this.Target, realm.ToUpperInvariant());
        Assert.Multiple(() =>
        {
            Assert.That(info.Environment["HNMO_CONFIG_PATH"], Is.EqualTo(this.Target));
            Assert.That(info.Environment["HNMO_REALM"], Is.EqualTo(realm));
            Assert.That(info.ArgumentList, Is.EqualTo(new[] { "connect", "/uplay.example", "/p44406" }));
        });
    }

    /// <summary>What the launcher itself inherited does not reach the game.</summary>
    [Test]
    public void StartInfoDropsInheritedValues()
    {
        string[] names = ["HNMO_LOGIN_USER", "HNMO_LOGIN_TICKET", "HNMO_CONFIG_PATH", "HNMO_REALM"];
        var before = names.Select(Environment.GetEnvironmentVariable).ToArray();
        try
        {
            Array.ForEach(names, name => Environment.SetEnvironmentVariable(name, "inherited"));
            var info = GameLauncher.CreateStartInfo(Path.Combine(this._root, "Main"), "play.example", 44406, this._root, realm: "../s9;x");
            Assert.That(names.Where(info.Environment.ContainsKey), Is.Empty);
        }
        finally
        {
            for (var i = 0; i < names.Length; i++)
            {
                Environment.SetEnvironmentVariable(names[i], before[i]);
            }
        }
    }

    /// <summary>The problem report describes the player's config.ini, not the one an old install left behind.</summary>
    [Test]
    public void ProblemReportReadsThePlayersConfig()
    {
        File.WriteAllText(this.OldConfig, "[UI]\nLocale=en\n");
        Directory.CreateDirectory(Path.GetDirectoryName(this.Target)!);
        File.WriteAllText(this.Target, "[UI]\nLocale=vi\n[LOGIN]\nEncryptedPassword=C0FFEE\n");

        var zip = ProblemReporter.CreateReportArchive(this.OldInstall, this._root, configPath: this.Target);
        using var archive = System.IO.Compression.ZipFile.OpenRead(zip);
        using var reader = new StreamReader(archive.GetEntry("safe-config.json")!.Open());
        var text = reader.ReadToEnd();
        Assert.That(text, Does.Contain("Locale=vi").And.Not.Contain("C0FFEE"));
    }

    private static Dictionary<string, string> ReadIni(string path)
    {
        var values = new Dictionary<string, string>();
        var section = string.Empty;
        foreach (var line in File.ReadLines(path).Select(line => line.Trim()).Where(line => line.Length > 0 && line[0] != ';'))
        {
            if (line[0] == '[')
            {
                section = line;
            }
            else
            {
                var equals = line.IndexOf('=');
                values[section + line[..equals]] = line[(equals + 1)..];
            }
        }

        return values;
    }

    private static string FindRepositoryRoot()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "client", "src", "bin", "config.ini.template")))
            {
                return folder.FullName;
            }
        }

        throw new DirectoryNotFoundException("The repository was not found above the tests.");
    }

    private string[] Copies(string path) => Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + ".*.bak");

    private void AssertNoLeftovers() =>
        Assert.That(Directory.GetFiles(this._root, "*.tmp", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }), Is.Empty);
}
