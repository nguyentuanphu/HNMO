// <copyright file="CashShopBannerStoreTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using HNMO.Interfaces;

/// <summary>Tests the stored cash shop banner (<see cref="CashShopBannerStore"/>) and its link (<see cref="CashShopBannerLink"/>).</summary>
[TestFixture]
public class CashShopBannerStoreTests
{
    private static readonly HostSettings Host = new() { PublicAddress = "https://play.example.com", WebPort = 8080 };

    private string _folder = null!;

    private string SettingsPath => Path.Combine(this._folder, "save", "hnmo-settings.json");

    private string BannerPath => Path.Combine(this._folder, "save", "brand", CashShopBannerStore.FileName);

    /// <summary>Creates an empty HNMO folder.</summary>
    [SetUp]
    public void SetUp()
    {
        this._folder = Path.Combine(Path.GetTempPath(), "hnmo-banner-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(this._folder, "save"));
    }

    /// <summary>Removes the folder.</summary>
    [TearDown]
    public void TearDown() => Directory.Delete(this._folder, recursive: true);

    /// <summary>A path, and a full address of the host's own website, are kept as a path.</summary>
    /// <param name="input">What the admin types.</param>
    /// <param name="expected">The path.</param>
    [TestCase(null, "")]
    [TestCase("   ", "")]
    [TestCase("/topup.html", "/topup.html")]
    [TestCase(" /topup.html?from=shop#rates ", "/topup.html?from=shop#rates")]
    [TestCase("/", "/")]
    [TestCase("/news/../topup.html", "/topup.html")]
    [TestCase("/tin tức", "/tin%20t%E1%BB%A9c")]
    [TestCase("/go?to=https://play.example.com/a", "/go?to=https://play.example.com/a")]
    [TestCase("https://play.example.com/topup.html?a=1#b", "/topup.html?a=1#b")]
    [TestCase("https://play.example.com", "/")]
    [TestCase("HTTPS://PLAY.Example.COM/News", "/News")]
    [TestCase("http://play.example.com:8080/news", "/news")]
    public void OwnLinkIsAccepted(string? input, string expected)
    {
        Assert.That(CashShopBannerLink.TryParse(input, Host, out var path), Is.True);
        Assert.That(path, Is.EqualTo(expected));
        Assert.That(CashShopBannerLink.ReadStored(path), Is.EqualTo(expected), "what is saved must be read back");
    }

    /// <summary>Anything that could lead elsewhere is refused when it's typed, and ignored when it's in the file.</summary>
    /// <param name="link">The link.</param>
    [TestCase("https://other.example.org/News")]
    [TestCase("//other.example.org")]
    [TestCase("///other.example.org")]
    [TestCase("/\\other.example.org")]
    [TestCase("\\\\other.example.org")]
    [TestCase("/.//other.example.org")]
    [TestCase("/a/..//other.example.org")]
    [TestCase("/%2e//other.example.org")]
    [TestCase("/%2F/other.example.org")]
    [TestCase("/%5Cother.example.org")]
    [TestCase("/%09/other.example.org")]
    [TestCase("/\t/other.example.org")]
    [TestCase("/\n/other.example.org")]
    [TestCase("/top\u0000up")]
    [TestCase("/top\u202Eup")]
    [TestCase("\t/topup.html")]
    [TestCase("topup.html")]
    [TestCase("?a=1")]
    [TestCase("other.example.org")]
    [TestCase("javascript:alert(1)")]
    [TestCase("JaVaScRiPt://play.example.com/%0Aalert(1)")]
    [TestCase("data:text/html,x")]
    [TestCase("file:///etc/passwd")]
    [TestCase("ftp://play.example.com/a")]
    [TestCase("https:/other.example.org")]
    [TestCase("https:other.example.org")]
    [TestCase("https:///other.example.org")]
    [TestCase("https://play.example.com@other.example.org/")]
    [TestCase("https://user:word@play.example.com/")]
    [TestCase("https://play.example.com:8443/admin")]
    [TestCase("https://play.example.com.other.example.org/")]
    [TestCase("https://play.example.com//other.example.org")]
    [TestCase("https://play.example.com/.//other.example.org")]
    [TestCase("https://play.example.com\\@other.example.org/")]
    [TestCase("https://play.example.com%2F@other.example.org/")]
    [TestCase("https://play.example.co\u006D\u0301/")]
    [TestCase("https://[::1]/")]
    [TestCase("https://localhost/")]
    public void OtherLinkIsRefused(string link)
    {
        Assert.That(CashShopBannerLink.TryParse(link, Host, out var path), Is.False);
        Assert.That(path, Is.Empty);
        Assert.That(CashShopBannerLink.ReadStored(link), Is.Empty);
    }

    /// <summary>A link that is too long is refused, also when escaping makes it too long.</summary>
    [Test]
    public void LongLinkIsRefused()
    {
        Assert.That(CashShopBannerLink.TryParse("/" + new string('a', CashShopBannerLink.MaximumLength), Host, out _), Is.False);
        Assert.That(CashShopBannerLink.TryParse("/" + new string('ứ', 200), Host, out _), Is.False);
    }

    /// <summary>The own website is found for every form of public address; without one only paths are accepted.</summary>
    /// <param name="publicAddress">The public address in the host settings.</param>
    /// <param name="link">The link.</param>
    /// <param name="isAccepted">Whether it's the own website.</param>
    [TestCase("play.example.com", "https://play.example.com/a", true)]
    [TestCase("play.example.com:9000", "https://play.example.com:9000/a", true)]
    [TestCase("http://play.example.com:9000", "http://play.example.com:9000/a", true)]
    [TestCase("localhost", "http://127.0.0.1:8080/a", true)]
    [TestCase("localhost", "http://[::1]:8080/a", true)]
    [TestCase("localhost", "http://localhost:8080/a", true)]
    [TestCase("localhost", "http://localhost:8095/a", false)]
    [TestCase("localhost", "https://other.example.org/a", false)]
    [TestCase("2001:db8::7", "http://[2001:db8::7]:8080/a", true)]
    [TestCase("[2001:db8::7]", "http://[2001:DB8:0::7]/a", true)]
    [TestCase("2001:db8::7", "http://[2001:db8::8]/a", false)]
    [TestCase("chơi.example.com", "https://chơi.example.com/a", true)]
    [TestCase("", "https://play.example.com/a", false)]
    [TestCase("not an address", "https://play.example.com/a", false)]
    [TestCase("ftp://play.example.com", "https://play.example.com/a", false)]
    [TestCase("", "/a", true)]
    public void PublicAddressForms(string publicAddress, string link, bool isAccepted)
    {
        var settings = new HostSettings { PublicAddress = publicAddress, WebPort = 8080 };
        Assert.That(CashShopBannerLink.TryParse(link, settings, out var path), Is.EqualTo(isAccepted));
        Assert.That(path, Is.EqualTo(isAccepted ? "/a" : string.Empty));
        Assert.That(CashShopBannerLink.TryParse(link, null, out _), Is.EqualTo(link[0] == '/'), "without settings");
    }

    /// <summary>The banner is found from the settings file, the save folder and the HNMO folder, and is removed again.</summary>
    [Test]
    public void SaveLoadAndDelete()
    {
        Assert.That(CashShopBannerStore.Load(this.SettingsPath), Is.Null);
        var banner = new CashShopBanner(BuildImage(1), "/topup.html");
        CashShopBannerStore.Save(this.SettingsPath, banner);

        Assert.That(File.Exists(this.BannerPath), Is.True);
        foreach (var path in new[] { this.SettingsPath, Path.Combine(this._folder, "save"), this._folder })
        {
            var loaded = CashShopBannerStore.Load(path);
            Assert.That(loaded?.Image, Is.EqualTo(banner.Image), path);
            Assert.That(loaded!.LinkPath, Is.EqualTo("/topup.html"));
            Assert.That(loaded.Version, Is.EqualTo(banner.Version));
        }

        Assert.That(new CashShopBanner(BuildImage(2), string.Empty).Version, Is.Not.EqualTo(banner.Version), "a new picture has a new version");

        CashShopBannerStore.Delete(this.SettingsPath);
        CashShopBannerStore.Delete(this.SettingsPath);
        Assert.That(CashShopBannerStore.Load(this.SettingsPath), Is.Null);
    }

    /// <summary>A write that fails tells so, keeps the old banner and leaves nothing behind.</summary>
    [Test]
    public void FailedWriteKeepsTheOldBanner()
    {
        var old = new CashShopBanner(BuildImage(1), "/old");
        CashShopBannerStore.Save(this.SettingsPath, old);

        // A folder in the file's place makes the last step fail, for every user on every system.
        var moved = this.BannerPath + ".kept";
        File.Move(this.BannerPath, moved);
        Directory.CreateDirectory(Path.Combine(this.BannerPath, "full"));
        Assert.That(() => CashShopBannerStore.Save(this.SettingsPath, new CashShopBanner(BuildImage(2), "/new")), Throws.InstanceOf<IOException>().Or.InstanceOf<UnauthorizedAccessException>());
        Assert.That(Directory.GetFiles(Path.GetDirectoryName(this.BannerPath)!), Is.EqualTo(new[] { moved }), "no temporary file is left");
        Directory.Delete(this.BannerPath, recursive: true);
        File.Move(moved, this.BannerPath);

        Assert.That(() => CashShopBannerStore.Save(this.SettingsPath, new CashShopBanner([1, 2, 3], "/new")), Throws.ArgumentException);
        Assert.That(() => CashShopBannerStore.Save(this.SettingsPath, new CashShopBanner(BuildImage(2), "https://other.example.org")), Throws.ArgumentException);
        Assert.That(CashShopBannerStore.Load(this.SettingsPath)?.LinkPath, Is.EqualTo("/old"));
        Assert.That(CashShopBannerStore.Load(this.SettingsPath)?.Version, Is.EqualTo(old.Version));
    }

    /// <summary>Someone who reads while the banner is replaced sees the old or the new one, never a mix or none.</summary>
    [Test]
    public async Task ReadersNeverSeeAMixAsync()
    {
        var banners = new[] { new CashShopBanner(BuildImage(1), "/one"), new CashShopBanner(BuildImage(2), "/two") };
        CashShopBannerStore.Save(this.SettingsPath, banners[0]);
        var writer = Task.Run(() =>
        {
            for (var i = 0; i < 60; i++)
            {
                CashShopBannerStore.Save(this.SettingsPath, banners[i % 2]);
            }
        });
        while (!writer.IsCompleted)
        {
            var seen = CashShopBannerStore.Load(this.SettingsPath);
            Assert.That(seen, Is.Not.Null);
            Assert.That(seen!.Version, Is.EqualTo(banners.Single(b => b.LinkPath == seen.LinkPath).Version));

            // As players' clients do; a reader without any pause would keep the writer from the file on Windows.
            await Task.Delay(1).ConfigureAwait(false);
        }

        await writer.ConfigureAwait(false);
    }

    /// <summary>A file held for a moment, as while a new banner takes its place, is read again and not taken for "no banner".</summary>
    [Test]
    public async Task HeldFileIsReadAgainAsync()
    {
        CashShopBannerStore.Save(this.SettingsPath, new CashShopBanner(BuildImage(1), "/one"));
        Task<CashShopBanner?> read;
        await using (new FileStream(this.BannerPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            read = Task.Run(() => CashShopBannerStore.Load(this.SettingsPath));
            await Task.Delay(60).ConfigureAwait(false);
        }

        Assert.That((await read.ConfigureAwait(false))?.LinkPath, Is.EqualTo("/one"));
    }

    /// <summary>A file someone changed by hand can't bring another website's link or another kind of file into the game.</summary>
    [Test]
    public void ChangedFileIsChecked()
    {
        this.WriteFile(JsonSerializer.Serialize(new { linkPath = "https://other.example.org", image = BuildImage(1) }));
        Assert.That(CashShopBannerStore.Load(this.SettingsPath)?.LinkPath, Is.Empty, "the banner stays, without the link");

        string[] invalid =
        [
            string.Empty, "{", "[]", "null", "{}", "{\"image\":5}", "{\"image\":\"***\"}",
            JsonSerializer.Serialize(new { image = "<html></html>"u8.ToArray() }),
            JsonSerializer.Serialize(new { image = BuildImage(1, width: 153) }),
            JsonSerializer.Serialize(new { image = BuildImage(1, length: 64 * 1024) }),
            new string(' ', 200_000),
        ];
        foreach (var text in invalid)
        {
            this.WriteFile(text);
            Assert.That(CashShopBannerStore.Load(this.SettingsPath), Is.Null, text.Length > 60 ? text[..60] : text);
        }
    }

    /// <summary>The host's backup has the banner, but not a temporary file of it.</summary>
    [Test]
    public void BackupHasTheBanner()
    {
        Assert.That(ControlOperations.IsLeftOutOfBackup("brand/" + CashShopBannerStore.FileName), Is.False);
        Assert.That(ControlOperations.IsLeftOutOfBackup("brand/" + CashShopBannerStore.FileName + ".0123.tmp"), Is.True);
    }

    private static byte[] BuildImage(byte content, int width = CashShopBannerStore.Width, int length = 2000)
    {
        var image = new byte[length];
        Array.Fill(image, content);
        new byte[] { 0xFF, 0xD8, 0xFF, 0xC0, 0, 17, 8, 0, CashShopBannerStore.Height, 0, (byte)width, 3 }.CopyTo(image, 0);
        return image;
    }

    private void WriteFile(string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(this.BannerPath)!);
        File.WriteAllText(this.BannerPath, text);
    }
}
