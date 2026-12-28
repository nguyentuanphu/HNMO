// <copyright file="CultureSelectorTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Localization;

using System.Globalization;
using Bunit;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using HNMO.DataModel;
using HNMO.Web.Shared.Components;
using Resources = HNMO.Web.AdminPanel.Properties.Resources;

/// <summary>
/// Tests that regional UI cultures remain distinct when selecting a language.
/// </summary>
[TestFixture]
[NonParallelizable]
public class CultureSelectorTests
{
    /// <summary>
    /// Tests discovery of the supported English and Vietnamese UI resources.
    /// </summary>
    [Test]
    public void DiscoversEnglishAndVietnameseResources()
    {
        var cultures = CultureHelper.GetAvailableCultures<Resources>().Select(culture => culture.Name).ToList();
        Assert.That(cultures, Does.Contain("en"));
        Assert.That(cultures, Does.Contain("vi"));
        Assert.That(cultures, Is.Unique);
        Assert.That(Resources.ResourceManager.GetString("WelcomeMessage", CultureInfo.GetCultureInfo("en")),
            Is.Not.Null.And.Not.Empty);
        Assert.That(Resources.ResourceManager.GetString("WelcomeMessage", CultureInfo.GetCultureInfo("vi")),
            Is.Not.Null.And.Not.Empty);
    }

    /// <summary>
    /// Tests that the selector switches between English and Vietnamese and navigates with the chosen culture.
    /// </summary>
    /// <param name="initialCulture">The initially selected culture.</param>
    /// <param name="targetCulture">The requested culture.</param>
    [TestCase("en", "vi")]
    [TestCase("vi", "en")]
    public void SwitchingLanguagePreservesRegionalCulture(string initialCulture, string targetCulture)
    {
        var previousCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(initialCulture);
            using var context = new BunitContext();
            context.Services.Configure<RequestLocalizationOptions>(options =>
                options.AddSupportedUICultures("en", "vi"));
            var navigation = context.Services.GetRequiredService<NavigationManager>();
            navigation.NavigateTo("/plugins?name=Bots");
            var component = context.Render<CultureSelector>();

            Assert.That(component.Find("option[selected]").GetAttribute("value"), Is.EqualTo(initialCulture));
            Assert.That(component.Find("option[value='vi']").TextContent, Is.EqualTo("Tiếng Việt"));
            Assert.That(component.FindAll("option").Select(option => option.GetAttribute("value")),
                Is.EquivalentTo(new[] { "en", "vi" }));

            component.Find("select").Change(targetCulture);

            Assert.That(navigation.Uri, Does.Contain($"culture={targetCulture}"));
            Assert.That(navigation.Uri, Does.Contain("redirectUri=%2Fplugins%3Fname%3DBots"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
        }
    }

    /// <summary>
    /// Tests that an old saved Chinese setting falls back to only the supported English and Vietnamese choices.
    /// </summary>
    [Test]
    public void UnsupportedSavedChineseCultureFallsBackToSupportedLanguages()
    {
        var previousCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-CN");
            using var context = new BunitContext();
            context.Services.Configure<RequestLocalizationOptions>(options =>
                options.AddSupportedUICultures("en", "vi").SetDefaultCulture("en"));
            var navigation = context.Services.GetRequiredService<NavigationManager>();
            navigation.NavigateTo("/plugins?name=Bots");
            var component = context.Render<CultureSelector>();

            var options = component.FindAll("option").Select(option => option.GetAttribute("value")).ToList();
            Assert.That(options, Is.EquivalentTo(new[] { "en", "vi" }));
            Assert.That(options, Does.Not.Contain("zh-CN"));

            component.Find("select").Change("vi");
            Assert.That(navigation.Uri, Does.Contain("culture=vi"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
        }
    }
}
