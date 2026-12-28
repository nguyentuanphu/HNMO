// <copyright file="AdminPanelTruthTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.IO;
using System.Reflection;
using Bunit;
using HNMO.DataModel;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.Properties;
using HNMO.Web.AdminPanel.Components.Layout;
using HNMO.Web.AdminPanel.Properties;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

/// <summary>
/// Regression tests for i529 ("the admin panel tells the truth"): accurate descriptions,
/// restart notices, Classic rule notice, GiftBox class filter, and client-split warnings.
/// </summary>
[TestFixture]
[NonParallelizable]
public class AdminPanelTruthTests
{
    private static string RepoRoot
    {
        get
        {
            var dir = new DirectoryInfo(NUnit.Framework.TestContext.CurrentContext.TestDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "server", "src", "Web", "Shared", "wwwroot", "css", "forms.css")))
            {
                dir = dir.Parent;
            }

            return dir?.FullName ?? throw new DirectoryNotFoundException("Could not locate repository root.");
        }
    }

    /// <summary>1. GiftBox passes CharacterClasses to ItemPicker so the class dropdown is not stuck on All.</summary>
    [Test]
    public void Item1_GiftBoxPassesClassesToItemPicker()
    {
        var razor = File.ReadAllText(Path.Combine(RepoRoot, "server", "src", "Web", "AdminPanel", "Pages", "GiftBox.razor"));
        var cs = File.ReadAllText(Path.Combine(RepoRoot, "server", "src", "Web", "AdminPanel", "Pages", "GiftBox.razor.cs"));

        Assert.Multiple(() =>
        {
            Assert.That(razor, Does.Contain("<ItemPicker").And.Contain("Classes=\"this._characterClasses\""));
            Assert.That(cs, Does.Contain("_characterClasses"));
            Assert.That(cs, Does.Contain("cfg.CharacterClasses"));
        });
    }

    /// <summary>2. Classic ContentActivation description explains that Classic 0.97d rules block post-0.97d entries on purpose.</summary>
    [Test]
    public void Item2_ClassicContentActivationDescriptionMentionsIntentionalRuleBlocksInEnAndVi()
    {
        var en = Resources.ResourceManager.GetString(nameof(Resources.ContentActivationClassicDescription), CultureInfo.InvariantCulture) ?? string.Empty;
        var vi = Resources.ResourceManager.GetString(nameof(Resources.ContentActivationClassicDescription), CultureInfo.GetCultureInfo("vi")) ?? string.Empty;

        Assert.Multiple(() =>
        {
            Assert.That(en, Does.Contain("block").IgnoreCase.And.Contain("on purpose").IgnoreCase);
            Assert.That(vi, Does.Contain("chặn").IgnoreCase.And.Contain("Classic 0.97d"));
        });
    }

    /// <summary>3, 5, 6. ModelResources descriptions explain S9 overwrite, restart-only settings, and ticket recipe prices in EN and VI.</summary>
    [TestCase(typeof(GameConfiguration), nameof(GameConfiguration.MaximumMasterLevel), "/s9-systems", "/s9-systems")]
    [TestCase(typeof(GameConfiguration), nameof(GameConfiguration.MaximumPartySize), "restart", "khởi động lại")]
    [TestCase(typeof(GameConfiguration), nameof(GameConfiguration.ItemDropDuration), "restart", "khởi động lại")]
    [TestCase(typeof(GameConfiguration), nameof(GameConfiguration.MaximumItemOptionLevelDrop), "restart", "khởi động lại")]
    [TestCase(typeof(SimpleCraftingSettings), nameof(SimpleCraftingSettings.Money), "Blood Castle", "Huyết Lâu")]
    public void Items3_5_6_ModelResourcesDescriptionsArePresentInEnAndVi(Type modelType, string propertyName, string expectedEn, string expectedVi)
    {
        var en = modelType.GetPropertyDescription(propertyName, CultureInfo.InvariantCulture);
        var vi = modelType.GetPropertyDescription(propertyName, CultureInfo.GetCultureInfo("vi"));

        Assert.Multiple(() =>
        {
            Assert.That(en, Does.Contain(expectedEn).IgnoreCase);
            Assert.That(vi, Does.Contain(expectedVi).IgnoreCase);
        });
    }

    /// <summary>4. RateTuningConfiguration.ZenTableEnabled carries EN and VI Display descriptions noting no table exists in the panel.</summary>
    [Test]
    public void Item4_ZenTableEnabledDisplayDescriptionExplainsMissingTableInEnAndVi()
    {
        var prop = typeof(RateTuningConfiguration).GetProperty(nameof(RateTuningConfiguration.ZenTableEnabled))!;
        var attr = prop.GetCustomAttribute<DisplayAttribute>();
        Assert.That(attr, Is.Not.Null);

        var en = PlugInResources.ResourceManager.GetString(nameof(PlugInResources.RateTuning_ZenTableEnabled_Description), CultureInfo.InvariantCulture) ?? string.Empty;
        var vi = PlugInResources.ResourceManager.GetString(nameof(PlugInResources.RateTuning_ZenTableEnabled_Description), CultureInfo.GetCultureInfo("vi")) ?? string.Empty;

        Assert.Multiple(() =>
        {
            Assert.That(attr!.Description, Is.EqualTo(nameof(PlugInResources.RateTuning_ZenTableEnabled_Description)));
            Assert.That(en, Does.Contain("no Zen-per-map table").IgnoreCase);
            Assert.That(vi, Does.Contain("chưa có bảng").IgnoreCase);
        });
    }

    /// <summary>5. EditItemDrops includes restart notes at itemDropDuration and maximumItemOptionLevelDrop.</summary>
    [Test]
    public void Item5_EditItemDropsShowsRestartNotes()
    {
        var razor = File.ReadAllText(Path.Combine(RepoRoot, "server", "src", "Web", "AdminPanel", "Pages", "EditItemDrops.razor"));

        Assert.Multiple(() =>
        {
            Assert.That(razor, Does.Contain("itemDropDurationRestartNote"));
            Assert.That(razor, Does.Contain("maximumItemOptionLevelDropRestartNote"));
            Assert.That(razor, Does.Contain("Takes effect after the next server restart."));
        });
    }

    /// <summary>8. RawEditorBanner and ItemDefinitions show the installed-vs-web and item-size bag-view note.</summary>
    [TestCase(typeof(Skill))]
    [TestCase(typeof(ItemDefinition))]
    [TestCase(typeof(WarpInfo))]
    [TestCase(typeof(MiniGameDefinition))]
    public void Item8_RawEditorBannerShowsClientSplitNoteForTargetTypes(Type modelType)
    {
        using var ctx = new BunitContext();
        ctx.Services.AddSingleton<IServiceProvider>(ctx.Services);
        var cut = ctx.Render<RawEditorBanner>(p => p
            .Add(x => x.ModelType, modelType)
            .Add(x => x.ShowWarning, true));

        var note = cut.Find("[data-raw-editor-client-sync-note]");
        Assert.That(note.TextContent, Does.Contain("installed game and the web game keep their own numbers"));
        Assert.That(note.TextContent, Does.Contain("vanish from the bag view"));
    }

    /// <summary>8. ItemDefinitions page includes the installed-vs-web and item-size bag-view note.</summary>
    [Test]
    public void Item8_ItemDefinitionsIncludesClientSplitNote()
    {
        var razor = File.ReadAllText(Path.Combine(RepoRoot, "server", "src", "Web", "AdminPanel", "Pages", "ItemDefinitions.razor"));

        Assert.Multiple(() =>
        {
            Assert.That(razor, Does.Contain("item-definitions-client-sync-note"));
            Assert.That(razor, Does.Contain("installed game and the web game keep their own numbers"));
            Assert.That(razor, Does.Contain("vanish from the bag view"));
        });
    }
}
