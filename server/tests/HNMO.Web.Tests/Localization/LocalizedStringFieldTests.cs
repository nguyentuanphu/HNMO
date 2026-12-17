// <copyright file="LocalizedStringFieldTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Localization;

using System.Globalization;
using System.Linq;
using Bunit;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using HNMO.DataModel.Configuration.Items;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel;
using HNMO.Web.AdminPanel.Components;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;
using BasicModel = HNMO.Persistence.BasicModel;

/// <summary>Tests that regional translations have distinct editor fields.</summary>
[TestFixture]
public class LocalizedStringFieldTests
{
    /// <summary>Admin edits <c>en</c> and <c>vi</c> inputs while keeping stored non-UI translations hidden and intact.</summary>
    [Test]
    public void RegionalTranslationsHaveDistinctFields()
    {
        using var context = new BunitContext();
        context.Services.Configure<RequestLocalizationOptions>(options => options.AddSupportedUICultures("en", "vi", "zh-CN", "zh-TW"));
        context.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        var model = new ItemOptionType { Name = "Armor||vi=Áo Giáp||zh-CN=铠||zh-TW=鎧" };
        var component = context.Render<CascadingValue<EditContext>>(parameters => parameters
            .Add(parameter => parameter.Value, new EditContext(model))
            .AddChildContent<LocalizedStringField>(field => field
                .Add(parameter => parameter.Value, model.Name)
                .Add(parameter => parameter.ValueExpression, () => model.Name)
                .Add(parameter => parameter.ValueChanged, (LocalizedString value) => model.Name = value)));

        Assert.That(component.FindAll(".badge").Select(badge => badge.TextContent), Is.EqualTo(new[] { "en", "vi" }));
        Assert.That(component.FindAll("input").Select(input => input.Id), Is.EqualTo(new[] { "Name", "Name_vi" }));
        Assert.That(component.Find("#Name").GetAttribute("value"), Is.EqualTo("Armor"));
        Assert.That(component.Find("#Name_vi").GetAttribute("value"), Is.EqualTo("Áo Giáp"));
        component.Find("#Name_vi").Change("Giáp Mới");
        Assert.That(model.Name.GetOwnTranslation(CultureInfo.GetCultureInfo("vi")), Is.EqualTo("Giáp Mới"));
        Assert.That(model.Name.GetOwnTranslation(CultureInfo.GetCultureInfo("zh-CN")), Is.EqualTo("铠"));
        Assert.That(model.Name.GetOwnTranslation(CultureInfo.GetCultureInfo("zh-TW")), Is.EqualTo("鎧"));
        Assert.That(model.Name.ValueInNeutralLanguage, Is.EqualTo("Armor"));
    }

    /// <summary>AdminPanel restricts supported cultures and UI cultures strictly to <c>en</c> and <c>vi</c>.</summary>
    [Test]
    public void AdminPanelSupportedCulturesAreStrictlyEnAndVi()
    {
        var builder = WebApplication.CreateBuilder();
        builder.AddAdminPanel();
        using var provider = builder.Services.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptions<RequestLocalizationOptions>>().Value;

        Assert.That(
            options.SupportedCultures?.Select(c => c.Name).ToArray(),
            Is.EqualTo(new[] { "en", "vi" }));
        Assert.That(
            options.SupportedUICultures?.Select(c => c.Name).ToArray(),
            Is.EqualTo(new[] { "en", "vi" }));
    }

    /// <summary>
    /// <see cref="LocalizedStringField"/> renders only <c>en</c> and <c>vi</c> inputs even for Classic items
    /// with pre-existing <c>de</c>/<c>zh-CN</c>/<c>pt-BR</c> translations, and editing preserves those hidden translations.
    /// </summary>
    [Test]
    public void ClassicItemPreservesHiddenDeZhAndPtBrWhenEditingEnAndViOnly()
    {
        using var context = new BunitContext();
        context.Services.Configure<RequestLocalizationOptions>(options =>
            options.AddSupportedUICultures("en", "vi", "de", "zh-CN", "pt-BR"));
        context.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();

        var classicItem = new BasicModel.ItemDefinition
        {
            Group = 0,
            Number = 4,
            IntroducedIn = HNMO.DataModel.Configuration.GameVersion.Version097d,
            Name = new LocalizedString("Sword of Assassin||vi=Kiếm Sát Thủ||de=Schwert des Assassinen||zh-CN=刺客之剑||pt-BR=Espada do Assassino||@src=Classic/097d"),
        };

        var component = context.Render<CascadingValue<EditContext>>(parameters => parameters
            .Add(p => p.Value, new EditContext(classicItem))
            .AddChildContent<LocalizedStringField>(field => field
                .Add(p => p.Value, classicItem.Name)
                .Add(p => p.ValueExpression, () => classicItem.Name)
                .Add(p => p.ValueChanged, (LocalizedString value) => classicItem.Name = value)));

        Assert.That(component.FindAll(".badge").Select(b => b.TextContent), Is.EqualTo(new[] { "en", "vi" }));
        Assert.That(component.FindAll("input").Select(i => i.Id), Is.EqualTo(new[] { "Name", "Name_vi" }));

        component.Find("#Name").Change("Assassin Sword");
        component.Find("#Name_vi").Change("Kiếm Sát Thủ Classic");

        Assert.That(classicItem.Name.ValueInNeutralLanguage, Is.EqualTo("Assassin Sword"));
        Assert.That(classicItem.Name.GetOwnTranslation(CultureInfo.GetCultureInfo("vi")), Is.EqualTo("Kiếm Sát Thủ Classic"));
        Assert.That(classicItem.Name.GetOwnTranslation(CultureInfo.GetCultureInfo("de")), Is.EqualTo("Schwert des Assassinen"));
        Assert.That(classicItem.Name.GetOwnTranslation(CultureInfo.GetCultureInfo("zh-CN")), Is.EqualTo("刺客之剑"));
        Assert.That(classicItem.Name.GetOwnTranslation(CultureInfo.GetCultureInfo("pt-BR")), Is.EqualTo("Espada do Assassino"));
        Assert.That(classicItem.Name.SourceKey, Is.EqualTo("Classic/097d"));
    }

    /// <summary><see cref="CashShopSwitch"/> renders strictly EN/VI text and never German or Chinese fallback variants.</summary>
    [Test]
    public void CashShopSwitchDoesNotRenderGermanOrChinese()
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            foreach (var cultureName in new[] { "de", "zh-CN" })
            {
                CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(cultureName);
                using var context = new BunitContext();
                context.Services.AddSingleton(Mock.Of<IPersistenceContextProvider>());
                context.Services.AddSingleton(new PluginWriteOperations(
                    Mock.Of<IPersistenceContextProvider>(),
                    Mock.Of<IDataSource<HNMO.DataModel.Configuration.GameConfiguration>>(),
                    new HNMO.PlugIns.PlugInManager([], Microsoft.Extensions.Logging.Abstractions.NullLoggerFactory.Instance, null, null),
                    AdminOperationTestServices.CreateExecutor(),
                    new HNMO.Web.AdminPanel.Operations.AdminChangeConfirmation(TimeProvider.System),
                    new HNMO.Web.AdminPanel.Operations.AdminWriteSettings()));
                context.Services.AddSingleton(Mock.Of<IToastService>());
                context.Services.AddSingleton(Mock.Of<ILogger<CashShopSwitch>>());

                var cut = context.Render<CashShopSwitch>();
                cut.WaitForAssertion(() => Assert.That(cut.Find("#cash-shop-state").TextContent, Is.Not.Empty));

                Assert.That(cut.Markup, Does.Contain("Off: classic"));
                Assert.That(cut.Markup, Does.Not.Contain("Aus: klassisch"));
                Assert.That(cut.Markup, Does.Not.Contain("关：经典"));
                Assert.That(cut.Markup, Does.Not.Contain("klassische Season"));
                Assert.That(cut.Markup, Does.Not.Contain("经典赛季"));
            }
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
