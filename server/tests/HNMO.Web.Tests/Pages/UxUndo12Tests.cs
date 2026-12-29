// <copyright file="UxUndo12Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.Bots;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.GameplayRules;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// UX-UNDO-12: Snapshot capture and Undo/Restore verification across 5 more editable AdminPanel pages
/// (50-page milestone): /bots, /gift-codes, /website-appearance, /vault-chaos-rewards, /bank-topups.
/// </summary>
[TestFixture]
[NonParallelizable]
public sealed class UxUndo12Tests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Verifies /bots captures a pre-save snapshot, renders EN/VI undo labels, and reverts cleanly.
    /// </summary>
    /// <param name="language">The UI culture.</param>
    /// <param name="expectedUndoLabel">The expected localized button text.</param>
    [TestCase("en", "Undo the last save")]
    [TestCase("vi", "Hoàn tác lần lưu cuối")]
    public void BotsSettingsCapturesSnapshotAndRestores(string language, string expectedUndoLabel)
    {
        using var page = new EasyPageHarness<IFeaturePlugIn, BotFeaturePlugIn, BotConfiguration>(
            _ => new() { Enabled = true, NumberOfAccounts = 12 },
            language);

        var cut = page.Render<BotsSettings>("#bots-accounts");
        var before = (page.PlugIn.IsActive, page.PlugIn.CustomConfiguration);
        Assert.That(cut.FindAll("#settings-undo"), Is.Empty);

        cut.Find("#bots-accounts").Change("7");
        cut.Find("#bots-save").Click();

        var undo = cut.WaitForElement("#settings-undo", Timeout);
        Assert.That(undo.TextContent, Does.Contain(expectedUndoLabel));
        Assert.That(page.PlugIn.CustomConfiguration, Is.Not.EqualTo(before.CustomConfiguration));

        undo.Click();
        cut.WaitForElement("#settings-tools-yes", Timeout).Click();
        cut.WaitForState(() => cut.FindAll("#settings-undo").Count == 0, Timeout);
        Assert.That((page.PlugIn.IsActive, page.PlugIn.CustomConfiguration), Is.EqualTo(before));
    }

    /// <summary>
    /// Verifies /gift-codes captures a pre-save snapshot, renders EN/VI undo labels, and reverts cleanly.
    /// </summary>
    /// <param name="language">The UI culture.</param>
    /// <param name="expectedUndoLabel">The expected localized button text.</param>
    [TestCase("en", "Undo the last save")]
    [TestCase("vi", "Hoàn tác lần lưu cuối")]
    public void GiftCodesCapturesSnapshotAndRestores(string language, string expectedUndoLabel)
    {
        using var page = new EasyPageHarness<IPlayerStateChangedPlugIn, GiftCodesPlugIn, GiftCodesConfiguration>(
            file => new() { FileName = file, WrongTriesLimit = 6 },
            language);

        var cut = page.Render<GiftCodes>("#gift-codes-tries");
        var before = (page.PlugIn.IsActive, page.PlugIn.CustomConfiguration);
        Assert.That(cut.FindAll("#settings-undo"), Is.Empty);

        cut.Find("#gift-codes-tries").Change("8");
        cut.Find("#gift-codes-save-settings").Click();

        var undo = cut.WaitForElement("#settings-undo", Timeout);
        Assert.That(undo.TextContent, Does.Contain(expectedUndoLabel));
        Assert.That(page.PlugIn.CustomConfiguration, Is.Not.EqualTo(before.CustomConfiguration));

        undo.Click();
        cut.WaitForElement("#settings-tools-yes", Timeout).Click();
        cut.WaitForState(() => cut.FindAll("#settings-undo").Count == 0, Timeout);
        Assert.That((page.PlugIn.IsActive, page.PlugIn.CustomConfiguration), Is.EqualTo(before));
    }

    /// <summary>
    /// Verifies /website-appearance captures a pre-save snapshot, renders EN/VI undo labels, and reverts cleanly.
    /// </summary>
    /// <param name="language">The UI culture.</param>
    /// <param name="expectedUndoLabel">The expected localized button text.</param>
    [TestCase("en", "Undo the last save")]
    [TestCase("vi", "Hoàn tác lần lưu cuối")]
    public void WebsiteAppearanceCapturesSnapshotAndRestores(string language, string expectedUndoLabel)
    {
        using var page = new EasyPageHarness<IFeaturePlugIn, WebsitePlugIn, WebsiteConfiguration>(
            _ => new() { Theme = WebsiteTheme.Azure, AdminPath = "secret-path", GoogleClientId = "client-1" },
            language);
        page.Context.Services.AddSingleton(new WebsiteThemePictures(null));

        var cut = page.Render<WebsiteAppearance>("#wa-theme-jade");
        var before = (page.PlugIn.IsActive, page.PlugIn.CustomConfiguration);
        Assert.That(cut.FindAll("#settings-undo"), Is.Empty);

        cut.Find("#wa-theme-jade").Change(true);
        cut.Find("#wa-save").Click();

        var undo = cut.WaitForElement("#settings-undo", Timeout);
        Assert.That(undo.TextContent, Does.Contain(expectedUndoLabel));
        Assert.That(page.PlugIn.CustomConfiguration, Is.Not.EqualTo(before.CustomConfiguration));

        undo.Click();
        cut.WaitForElement("#settings-tools-yes", Timeout).Click();
        cut.WaitForState(() => cut.FindAll("#settings-undo").Count == 0, Timeout);
        Assert.That((page.PlugIn.IsActive, page.PlugIn.CustomConfiguration), Is.EqualTo(before));
    }

    /// <summary>
    /// Verifies /vault-chaos-rewards captures a pre-save snapshot, renders EN/VI undo labels, and reverts cleanly.
    /// </summary>
    /// <param name="language">The UI culture.</param>
    /// <param name="expectedUndoLabel">The expected localized button text.</param>
    [TestCase("en", "Undo the last save")]
    [TestCase("vi", "Hoàn tác lần lưu cuối")]
    public void VaultChaosRewardsCapturesSnapshotAndRestores(string language, string expectedUndoLabel)
    {
        using var page = new EasyPageHarness<IFeaturePlugIn, ChaosRatesPlugIn, ChaosRatesConfiguration>(
            _ => new() { Enabled = true, ServerWideMultiplier = 1.25 },
            language);
        page.Context.Services.AddSingleton(provider => new EventRewardsOperations(
            provider.GetRequiredService<IPersistenceContextProvider>(),
            provider.GetRequiredService<IDataSource<GameConfiguration>>(),
            provider.GetRequiredService<AdminOperationExecutor>()));

        var cut = page.Render<VaultChaosRewards>("#vcr-chaos-mult");
        var before = (page.PlugIn.IsActive, page.PlugIn.CustomConfiguration);
        Assert.That(cut.FindAll("#settings-undo"), Is.Empty);

        cut.Find("#vcr-chaos-mult").Change("1.5");
        cut.Find("#vcr-chaos-save").Click();

        var undo = cut.WaitForElement("#settings-undo", Timeout);
        Assert.That(undo.TextContent, Does.Contain(expectedUndoLabel));
        Assert.That(page.PlugIn.CustomConfiguration, Is.Not.EqualTo(before.CustomConfiguration));

        undo.Click();
        cut.WaitForElement("#settings-tools-yes", Timeout).Click();
        cut.WaitForState(() => cut.FindAll("#settings-undo").Count == 0, Timeout);
        Assert.That((page.PlugIn.IsActive, page.PlugIn.CustomConfiguration), Is.EqualTo(before));
    }

    /// <summary>
    /// Verifies /bank-topups captures a pre-save snapshot, renders EN/VI undo labels, and reverts cleanly.
    /// </summary>
    /// <param name="language">The UI culture.</param>
    /// <param name="expectedUndoLabel">The expected localized button text.</param>
    [TestCase("en", "Undo the last save")]
    [TestCase("vi", "Hoàn tác lần lưu cuối")]
    public void BankTopUpsCapturesSnapshotAndRestores(string language, string expectedUndoLabel)
    {
        using var page = new EasyPageHarness<IFeaturePlugIn, BankTopUpPlugIn, BankTopUpConfiguration>(
            _ => new()
            {
                AccountName = "NGUYEN VAN A",
                Accounts = [new() { Bin = "970407", Number = "1903" }],
                VndPerCoin = 100,
                CassoSecureToken = WebhookSecretProtection.ProtectedPrefix + "kept",
            },
            language);
        page.Context.Services.AddSingleton(services => new BankTopUpService(
            new CashShopCoinService(services.GetRequiredService<IPersistenceContextProvider>(), services.GetRequiredService<IDataSource<GameConfiguration>>()),
            NullLogger<BankTopUpService>.Instance,
            BankTopUpPendingStore.Open(page.File)));

        var cut = page.Render<BankTopUps>("#bank-rate");
        var before = (page.PlugIn.IsActive, page.PlugIn.CustomConfiguration);
        Assert.That(cut.FindAll("#settings-undo"), Is.Empty);

        cut.Find("#bank-rate").Change("200");
        cut.Find("#bank-save").Click();

        var undo = cut.WaitForElement("#settings-undo", Timeout);
        Assert.That(undo.TextContent, Does.Contain(expectedUndoLabel));
        Assert.That(page.PlugIn.CustomConfiguration, Is.Not.EqualTo(before.CustomConfiguration));

        undo.Click();
        cut.WaitForElement("#settings-tools-yes", Timeout).Click();
        cut.WaitForState(() => cut.FindAll("#settings-undo").Count == 0, Timeout);
        Assert.That((page.PlugIn.IsActive, page.PlugIn.CustomConfiguration), Is.EqualTo(before));
    }
}
