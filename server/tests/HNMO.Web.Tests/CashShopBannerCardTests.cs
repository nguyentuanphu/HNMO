// <copyright file="CashShopBannerCardTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using System.Text.Json;
using Bunit;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.API;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>Tests the banner part of the cash shop page and the address the clients ask for the banner.</summary>
[TestFixture]
[NonParallelizable]
public class CashShopBannerCardTests
{
    private BunitContext _context = null!;
    private CultureInfo _previousCulture = null!;
    private string _folder = null!;
    private IHostSettingsService _hostSettings = null!;

    private string SettingsPath => Path.Combine(this._folder, "save", "hnmo-settings.json");

    /// <summary>Sets up an HNMO folder and the page's services.</summary>
    [SetUp]
    public void SetUp()
    {
        this._previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        this._folder = Path.Combine(Path.GetTempPath(), "hnmo-banner-card-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(this._folder, "save"));
        var hostSettings = new Mock<IHostSettingsService>();
        hostSettings.Setup(s => s.SettingsFilePath).Returns(this.SettingsPath);
        hostSettings.Setup(s => s.Load()).Returns(new HostSettings { PublicAddress = "play.example.com" });
        this._hostSettings = hostSettings.Object;
        this._context = new BunitContext();
        this._context.JSInterop.Mode = JSRuntimeMode.Loose;
        this._context.Services.AddSingleton(this._hostSettings);
        this._context.Services.AddSingleton(Mock.Of<IToastService>());
    }

    /// <summary>Cleans up.</summary>
    [TearDown]
    public void TearDown()
    {
        this._context.Dispose();
        CultureInfo.CurrentUICulture = this._previousCulture;
        Directory.Delete(this._folder, recursive: true);
    }

    /// <summary>A picture is chosen, shown, saved with its link, given to the clients and removed.</summary>
    [Test]
    public void UploadSaveAndRemove()
    {
        var card = this._context.Render<CashShopBannerCard>();
        Assert.That(card.FindAll("#cashshop-banner-preview"), Is.Empty);
        Assert.That(card.Find("#cashshop-banner-save").HasAttribute("disabled"), Is.True, "there is nothing to save yet");

        Upload(card, Convert.FromBase64String(CashShopBannerPictures.ProgressiveJpeg));
        card.WaitForState(() => card.FindAll("#cashshop-banner-info").Count == 1);
        Assert.That(this.GetDescription().GetProperty("hasCustomBanner").GetBoolean(), Is.False, "players see it after saving only");
        AssertPreviewIsBanner(card);

        card.Find("#cashshop-banner-link").Input("https://play.example.com/topup.html");
        card.Find("#cashshop-banner-save").Click();
        card.WaitForState(() => card.FindAll("#cashshop-banner-info").Any(i => i.TextContent.Contains("saved")));
        Assert.That(card.Find("#cashshop-banner-link").GetAttribute("value"), Is.EqualTo("/topup.html"));
        AssertPreviewIsBanner(card);

        var description = this.GetDescription();
        Assert.That(description.EnumerateObject().Select(p => p.Name), Is.EqualTo(new[] { "hasCustomBanner", "version", "linkPath" }));
        Assert.That(description.GetProperty("hasCustomBanner").GetBoolean(), Is.True);
        Assert.That(description.GetProperty("linkPath").GetString(), Is.EqualTo("/topup.html"));
        var version = description.GetProperty("version").GetString();

        var controller = this.CreateController();
        var image = (FileContentResult)controller.GetImage(version);
        Assert.That(image.ContentType, Is.EqualTo("image/jpeg"));
        Assert.That(CashShopBannerStore.IsBannerImage(image.FileContents), Is.True);
        Assert.That(controller.Response.Headers.CacheControl.ToString(), Does.Contain("max-age"));
        Assert.That(controller.Response.Headers.XContentTypeOptions.ToString(), Is.EqualTo("nosniff"));
        controller.GetImage("old");
        Assert.That(controller.Response.Headers.CacheControl.ToString(), Is.EqualTo("no-cache"), "a new picture isn't kept under an old address");

        // Opened again, the page shows what is saved; the link alone can be changed.
        var again = this._context.Render<CashShopBannerCard>();
        AssertPreviewIsBanner(again);
        again.Find("#cashshop-banner-link").Input(string.Empty);
        again.Find("#cashshop-banner-save").Click();
        again.WaitForState(() => again.FindAll("#cashshop-banner-info").Any(i => i.TextContent.Contains("saved")));
        Assert.That(this.GetDescription().GetProperty("linkPath").GetString(), Is.Empty);
        Assert.That(this.GetDescription().GetProperty("version").GetString(), Is.EqualTo(version));

        again.Find("#cashshop-banner-remove").Click();
        again.WaitForState(() => again.FindAll("#cashshop-banner-preview").Count == 0);
        Assert.That(this.GetDescription().GetProperty("hasCustomBanner").GetBoolean(), Is.False);
        Assert.That(this.CreateController().GetImage(version), Is.InstanceOf<NotFoundResult>());
    }

    /// <summary>What can't be used is explained in the page's language, and the saved banner stays.</summary>
    /// <param name="language">The language.</param>
    /// <param name="cmyk">A part of the text about printing colours.</param>
    /// <param name="link">A part of the text about the link.</param>
    [TestCase("en", "printing colours", "your own website")]
    [TestCase("vi", "màu in ấn", "website của chính bạn")]
    public void RefusalsAreExplained(string language, string cmyk, string link)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        var (saved, _) = CashShopBannerConverter.Convert(Convert.FromBase64String(CashShopBannerPictures.ColourPng));
        CashShopBannerStore.Save(this.SettingsPath, new CashShopBanner(saved!, "/old"));
        var card = this._context.Render<CashShopBannerCard>();

        Upload(card, Convert.FromBase64String(CashShopBannerPictures.CmykJpeg));
        card.WaitForState(() => card.FindAll("#cashshop-banner-error").Any(e => e.TextContent.Contains(cmyk)));

        Upload(card, new byte[CashShopBannerConverter.MaximumUploadBytes + 1]);
        card.WaitForState(() => card.FindAll("#cashshop-banner-error").Any(e => e.TextContent.Contains("8 MB")));

        card.Find("#cashshop-banner-link").Input("https://other.example.org/News");
        card.Find("#cashshop-banner-save").Click();
        card.WaitForState(() => card.FindAll("#cashshop-banner-error").Any(e => e.TextContent.Contains(link)));
        Assert.That(CashShopBannerStore.Load(this.SettingsPath)?.LinkPath, Is.EqualTo("/old"));
    }

    /// <summary>A page that was opened earlier changes only the link: it doesn't bring back a picture replaced or removed since.</summary>
    [Test]
    public void OldPageDoesNotBringBackAnOldPicture()
    {
        var (first, _) = CashShopBannerConverter.Convert(Convert.FromBase64String(CashShopBannerPictures.ColourPng));
        var (second, _) = CashShopBannerConverter.Convert(Convert.FromBase64String(CashShopBannerPictures.ProgressiveJpeg));
        Assert.That(second, Is.Not.EqualTo(first));
        CashShopBannerStore.Save(this.SettingsPath, new CashShopBanner(first!, string.Empty));
        var old = this._context.Render<CashShopBannerCard>();

        CashShopBannerStore.Save(this.SettingsPath, new CashShopBanner(second!, string.Empty));
        old.Find("#cashshop-banner-link").Input("/topup.html");
        old.Find("#cashshop-banner-save").Click();
        old.WaitForState(() => old.FindAll("#cashshop-banner-info").Any(i => i.TextContent.Contains("saved")));
        var stored = CashShopBannerStore.Load(this.SettingsPath)!;
        Assert.That(stored.Image, Is.EqualTo(second));
        Assert.That(stored.LinkPath, Is.EqualTo("/topup.html"));
        Assert.That(old.Find("#cashshop-banner-preview").GetAttribute("src"), Does.EndWith(Convert.ToBase64String(second!)));

        CashShopBannerStore.Delete(this.SettingsPath);
        old.Find("#cashshop-banner-save").Click();
        old.WaitForState(() => old.FindAll("#cashshop-banner-error").Any(e => e.TextContent.Contains("removed in another window")));
        Assert.That(CashShopBannerStore.Load(this.SettingsPath), Is.Null);
        Assert.That(old.FindAll("#cashshop-banner-preview"), Is.Empty);
    }

    /// <summary>When the save folder can't be written to, the page says so instead of failing.</summary>
    /// <param name="language">The language.</param>
    /// <param name="expected">A part of the text.</param>
    [TestCase("en", "Nothing was changed")]
    [TestCase("vi", "Chưa có gì thay đổi")]
    public void FailedWriteIsExplained(string language, string expected)
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);

        // A file in the brand folder's place: it can't be created, for every user on every system.
        File.WriteAllText(Path.Combine(this._folder, "save", "brand"), "x");
        var card = this._context.Render<CashShopBannerCard>();
        Upload(card, Convert.FromBase64String(CashShopBannerPictures.ColourPng));
        card.WaitForState(() => !card.Find("#cashshop-banner-save").HasAttribute("disabled"));
        card.Find("#cashshop-banner-save").Click();
        card.WaitForState(() => card.FindAll("#cashshop-banner-error").Any(e => e.TextContent.Contains(expected)));
        Assert.That(card.Find("#cashshop-banner-save").HasAttribute("disabled"), Is.False, "the admin can try again");
    }

    /// <summary>Every text, hint and picture description exists in both languages.</summary>
    [Test]
    public void EveryTextIsTranslated()
    {
        var texts = new List<string[]>();
        foreach (var language in new[] { "en", "vi" })
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            var card = this._context.Render<CashShopBannerCard>();
            Upload(card, Convert.FromBase64String(CashShopBannerPictures.ColourPng));
            card.WaitForState(() => card.FindAll("#cashshop-banner-info").Count == 1);
            texts.Add(
            [
                card.Find("h2").TextContent, card.Find("p").TextContent, card.Find("#cashshop-banner-preview").GetAttribute("alt")!, card.Find("#cashshop-banner-info").TextContent,
                .. card.FindAll("label").Select(l => l.TextContent), .. card.FindAll("button").Select(b => b.TextContent), .. card.FindAll("button").Select(b => b.GetAttribute("title") ?? string.Empty),
            ]);
        }

        Assert.That(texts[0], Has.None.Empty.And.Length.EqualTo(texts[1].Length));
        for (var i = 0; i < texts[0].Length; i++)
        {
            Assert.That(texts[1][i], Is.Not.Empty.And.Not.EqualTo(texts[0][i]));
        }
    }

    private static void Upload(IRenderedComponent<CashShopBannerCard> card, byte[] file) =>
        card.FindComponent<Microsoft.AspNetCore.Components.Forms.InputFile>().UploadFiles(InputFileContent.CreateFromBinary(file, "banner.png"));

    // The preview is in the page itself: behind the website's admin path the public address answers 404.
    private static void AssertPreviewIsBanner(IRenderedComponent<CashShopBannerCard> card)
    {
        const string prefix = "data:image/jpeg;base64,";
        var source = card.Find("#cashshop-banner-preview").GetAttribute("src")!;
        Assert.That(source, Does.StartWith(prefix));
        Assert.That(CashShopBannerStore.IsBannerImage(Convert.FromBase64String(source[prefix.Length..])), Is.True);
    }

    private CashShopBannerController CreateController() =>
        new(this._hostSettings) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };

    private JsonElement GetDescription() =>
        JsonSerializer.SerializeToElement(((JsonResult)this.CreateController().Get()).Value);
}
