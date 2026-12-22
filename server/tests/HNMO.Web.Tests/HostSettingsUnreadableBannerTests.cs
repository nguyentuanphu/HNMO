// <copyright file="HostSettingsUnreadableBannerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.IO;
using Bunit;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>
/// Every page of the admin panel says, in English or Vietnamese, that the host's settings file can't be read.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class HostSettingsUnreadableBannerTests
{
    /// <summary>The notice shows while the file can't be read and goes once it can.</summary>
    /// <param name="language">The language.</param>
    /// <param name="expected">A part of the text.</param>
    [TestCase("en", "The file was not changed")]
    [TestCase("vi", "Tệp không bị thay đổi")]
    public void ShowsWhileTheFileCannotBeRead(string language, string expected)
    {
        var previous = CultureInfo.CurrentUICulture;
        var folder = Directory.CreateTempSubdirectory("hnmo-settings-banner").FullName;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            var path = Path.Combine(folder, HostSettingsStore.FileName);
            File.WriteAllText(path, "{");
            var service = new Mock<IHostSettingsService>();
            service.SetupGet(s => s.SettingsFilePath).Returns(path);
            using var context = new BunitContext();
            context.Services.AddSingleton(service.Object);
            context.AddAuthorization().SetAuthorized("admin").SetPolicies(AdminPolicies.Administrator);

            var banner = context.Render<HostSettingsUnreadableBanner>(p => p.Add(b => b.Page, "a"));
            Assert.That(banner.Find("#host-settings-unreadable-banner").TextContent, Does.Contain(HostSettingsStore.FileName).And.Contain(expected));

            File.WriteAllText(path, "{}");
            banner.Render(p => p.Add(b => b.Page, "b"));
            Assert.That(banner.FindAll("#host-settings-unreadable-banner"), Is.Empty);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
            Directory.Delete(folder, true);
        }
    }
}
