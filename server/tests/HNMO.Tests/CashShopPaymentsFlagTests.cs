// <copyright file="CashShopPaymentsFlagTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.SeasonNineSystems;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.API;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;

/// <summary>
/// The desktop client shows the cash shop's coins button by the realm state's <c>payments</c>, the web client by the top-up
/// page's <c>enabled</c>. Both must always say the same for a realm.
/// </summary>
[TestFixture]
public class CashShopPaymentsFlagTests
{
    /// <summary>Compares the two answers for every state the settings can have.</summary>
    /// <param name="isActive">Whether the plug-in is switched on.</param>
    /// <param name="settings">The saved settings; null when they were never saved.</param>
    /// <param name="expected">Whether players can top up.</param>
    [TestCase(true, "{\"Accounts\":[{\"Bin\":\"970436\",\"Number\":\"12345678\",\"Active\":true}]}", true, TestName = "Payments_on")]
    [TestCase(false, "{\"Accounts\":[{\"Bin\":\"970436\",\"Number\":\"12345678\",\"Active\":true}]}", false, TestName = "Payments_switched_off")]
    [TestCase(true, "{\"Accounts\":[{\"Bin\":\"970436\",\"Number\":\"12345678\",\"Active\":false}]}", false, TestName = "Payments_only_account_disabled")]
    [TestCase(true, "{\"Accounts\":[{\"Bin\":\"970436\",\"Number\":\"\",\"Active\":true}]}", false, TestName = "Payments_account_without_number")]
    [TestCase(true, "{\"Accounts\":[]}", false, TestName = "Payments_without_account")]
    [TestCase(true, "{\"VietcombankAccount\":\"12345678\"}", true, TestName = "Payments_settings_of_the_first_version")]
    [TestCase(true, "{\"$id\":\"1\",\"Accounts\":{\"$id\":\"2\",\"$values\":[{\"$id\":\"3\",\"Bin\":\"970436\",\"Number\":\"12345678\",\"Active\":true}]}}", true, TestName = "Payments_saved_by_the_admin_panel")]
    [TestCase(true, null, false, TestName = "Payments_never_set_up")]
    public async Task RealmStateAndTopUpPageAgreeAsync(bool isActive, string? settings, bool expected)
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        var saved = context.CreateNew<PlugInConfiguration>();
        saved.TypeId = typeof(BankTopUpPlugIn).GUID;
        saved.IsActive = isActive;
        saved.CustomConfiguration = settings;
        await context.SaveChangesAsync().ConfigureAwait(false);

        var game = GameContextTestHelper.CreateGameContext();
        if (game.FeaturePlugIns.GetPlugIn<BankTopUpPlugIn>() is null)
        {
            game.FeaturePlugIns.AddPlugIn(new BankTopUpPlugIn(), true);
        }

        game.FeaturePlugIns.GetPlugIn<BankTopUpPlugIn>()!.Configuration = saved.GetConfiguration<BankTopUpConfiguration>(ReferenceHandler.Preserve);
        if (!isActive)
        {
            game.PlugInManager.RegisterPlugIn<IFeaturePlugIn, BankTopUpPlugIn>();
            game.PlugInManager.DeactivatePlugIn<BankTopUpPlugIn>();
        }

        using var state = JsonDocument.Parse(SeasonNineSystemsPlugIn.BuildRealmClientStateJson(game));
        Assert.That(state.RootElement.GetProperty("payments").GetBoolean(), Is.EqualTo(expected), "the realm's state");

        using var controller = new TopUpController(provider, null!, NullLogger<TopUpController>.Instance) { ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() } };
        var info = JsonSerializer.SerializeToElement(((JsonResult)await controller.InfoAsync().ConfigureAwait(false)).Value);
        Assert.That(info.GetProperty("enabled").GetBoolean(), Is.EqualTo(expected), "the top-up page");
    }
}
