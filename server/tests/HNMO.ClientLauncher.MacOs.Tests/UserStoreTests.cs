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
/// Tests of the per-user store both launchers share: the player's client.ini, the server list and the launcher's settings.
/// </summary>
[TestFixture]
public sealed class UserStoreTests
{
    private string _root = string.Empty;

    /// <summary>Gets the client.ini of the player, in a folder with a name outside ASCII.</summary>
    private string Target => Path.Combine(this._root, "Nguyễn Văn Đạt", "HNMO", "client.ini");

    /// <summary>Creates the folders.</summary>
    [SetUp]
    public void SetUp()
    {
        this._root = Path.Combine(Path.GetTempPath(), "hnmo-user-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(this._root);
    }

    /// <summary>Removes the folders.</summary>
    [TearDown]
    public void TearDown() => Directory.Delete(this._root, recursive: true);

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

    /// <summary>A file which Windows wrote as UTF-16 keeps its text; the game reads what is written back.</summary>
    [Test]
    public void SaveKeepsTheTextOfUtf16()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(this.Target)!);
        File.WriteAllText(this.Target, "[Window]\r\nWidth=1600\r\nHeight=900\r\n[UI]\r\nFont=Chữ Việt\r\n", Encoding.Unicode);

        var settings = ConfigIniSettingsStore.Load(this.Target);
        Assert.That(settings.Width, Is.EqualTo(1600));
        settings.SoundVolume = 4;
        ConfigIniSettingsStore.Save(this.Target, settings);

        Assert.That(File.ReadAllText(this.Target, Encoding.UTF8), Does.StartWith("[Window]").And.Contain("Font=Chữ Việt").And.Contain("SoundVolume=4"));
    }

    /// <summary>Paths which are relative or contain control characters are not used.</summary>
    [Test]
    public void OddPathsAreNotUsed()
    {
        Assert.Multiple(() =>
        {
            Assert.That(UserFile.TryNormalizePath("relative/folder"), Is.Null);
            Assert.That(UserFile.TryNormalizePath(this._root + "\n"), Is.Null);
            Assert.That(UserFile.TryNormalizePath("  " + this._root + " "), Is.EqualTo(this._root));
        });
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

    /// <summary>A server list which was busy when it was read is joined with the new one by the next saves.</summary>
    [Test]
    public void BusyServerListIsJoined()
    {
        var path = Path.Combine(this._root, "servers.json");
        ServerCatalog.Save([new SavedServerEntry { Name = "Old", Host = "old.example", Port = 44406 }], path);
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.That(ServerCatalog.Load(path), Is.Empty);
        }

        var servers = new List<SavedServerEntry> { new() { Name = "New", Host = "new.example", Port = 44406 } };
        ServerCatalog.Save(servers, path);
        ServerCatalog.Save(servers, path);
        Assert.That(ServerCatalog.Load(path).Select(s => s.Host), Is.EquivalentTo(new[] { "old.example", "new.example" }));
    }

    /// <summary>A server which is in the busy list and in the new one stays one card and keeps what was saved.</summary>
    /// <param name="savedId">The id in the busy list.</param>
    /// <param name="newId">The id of the new entry.</param>
    /// <param name="newPort">The port of the new entry.</param>
    [TestCase("srv1", "", 44406)]
    [TestCase("", "srv1", 44406)]
    [TestCase("srv1", "SRV1", 44506)]
    public void BusyServerListKeepsTheDetailsOfTheSameServer(string savedId, string newId, int newPort)
    {
        var path = Path.Combine(this._root, "servers.json");
        var saved = new SavedServerEntry
        {
            ServerId = savedId, Name = "Old", Host = "play.example", Port = 44406, LastUsername = "alice", ClientUpdatePublicKeyPem = "saved key",
        };
        ServerCatalog.Save([saved], path);
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.That(ServerCatalog.Load(path), Is.Empty);
        }

        ServerCatalog.Save(
            new List<SavedServerEntry>
            {
                new() { ServerId = newId, Name = "New", Host = "PLAY.example", Port = newPort, SelectedSeason = "s9", ClientUpdatePublicKeyPem = "new key" },
            },
            path);
        var entry = ServerCatalog.Load(path).Single();
        Assert.Multiple(() =>
        {
            Assert.That(entry.ServerId, Is.EqualTo("srv1").IgnoreCase);
            Assert.That((entry.Name, entry.LastUsername, entry.SelectedSeason), Is.EqualTo(("New", "alice", "s9")));
            Assert.That(entry.ClientUpdatePublicKeyPem, Is.EqualTo("saved key"));
        });
    }

    /// <summary>Empty places in the list don't stop the launcher, and values of a newer launcher stay.</summary>
    [Test]
    public void ServerListSkipsEmptyEntriesAndKeepsUnknownValues()
    {
        var path = Path.Combine(this._root, "servers.json");
        File.WriteAllText(path, """[null, {"host": null}, {"name": "A", "host": "a.example", "port": 44406, "later": {"x": 1}}]""");
        var servers = ServerCatalog.Load(path);
        Assert.That(servers.Select(s => s.Host), Is.EqualTo(new[] { "a.example" }));
        ServerCatalog.Save(servers, path);
        Assert.That(File.ReadAllText(path), Does.Contain("\"later\""));
    }

    /// <summary>Settings which were busy when they were read are not replaced by defaults.</summary>
    [Test]
    public void BusySettingsAreTakenOver()
    {
        var path = Path.Combine(this._root, "launcher-settings.json");
        ClientSettings.Save(
            new ClientSettings { Language = "vi", SelectedServerKey = "srv1", CustomClientDirectory = "/games", LastAudibleSoundVolume = 3 }, path);
        ClientSettings settings;
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            settings = ClientSettings.Load(path);
        }

        settings.LastAudibleMusicVolume = 4;
        ClientSettings.Save(settings, path);
        var saved = ClientSettings.Load(path);
        Assert.That(
            (saved.Language, saved.SelectedServerKey, saved.CustomClientDirectory, saved.LastAudibleSoundVolume, saved.LastAudibleMusicVolume),
            Is.EqualTo(("vi", "srv1", "/games", 3, 4)));
    }

    /// <summary>A reader which only looks changes nothing for the next save.</summary>
    [Test]
    public void LookingAtABusyFileIsNotRemembered()
    {
        var path = Path.Combine(this._root, "look.json");
        UserFile.WriteJson(path, new List<string> { "a" }, null);
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.That(UserFile.ReadJson<List<string>>(path, null, out _, onlyLook: true), Is.EqualTo(UserFileState.Unavailable));
        }

        Assert.That(UserFile.TryReadMissedJson<List<string>>(path, null, out _), Is.False);
    }

    /// <summary>The start information carries the realm in the environment, never on the command line.</summary>
    /// <param name="realm">The realm.</param>
    [TestCase("s6")]
    [TestCase("s9")]
    [TestCase("arena")]
    [TestCase("classic")]
    public void StartInfoCarriesTheRealm(string realm)
    {
        var exe = Path.Combine(this._root, "Main");
        var info = GameLauncher.CreateStartInfo(exe, "play.example", 44406, this._root, "alice", "ticket-1", "Host", realm.ToUpperInvariant());
        Assert.Multiple(() =>
        {
            Assert.That(info.Environment["HNMO_REALM"], Is.EqualTo(realm));
            Assert.That(info.ArgumentList, Is.EqualTo(new[] { "connect", "/uplay.example", "/p44406" }));
        });
    }

    /// <summary>What the launcher itself inherited does not reach the game.</summary>
    [Test]
    public void StartInfoDropsInheritedValues()
    {
        string[] names = ["HNMO_LOGIN_USER", "HNMO_LOGIN_TICKET", "HNMO_REALM"];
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

    private string[] Copies(string path) => Directory.GetFiles(Path.GetDirectoryName(path)!, Path.GetFileName(path) + ".*.bak");

    private void AssertNoLeftovers() =>
        Assert.That(Directory.GetFiles(this._root, "*.tmp", new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }), Is.Empty);
}
