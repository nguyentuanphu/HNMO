// <copyright file="GremoryCasePageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.Tests.Mcp;
using Microsoft.Extensions.DependencyInjection;

/// <summary>Tests for the page of the Gremory Case.</summary>
[TestFixture]
[NonParallelizable]
public sealed class GremoryCasePageTests
{
    /// <summary>The item is chosen by name, the sentence follows, and only what the item can have is offered.</summary>
    [Test]
    public void TheGiftIsChosenByName()
    {
        using var page = new EasyPageHarness<IPlayerStateChangedPlugIn, JewelBankPlugIn, JewelBankConfiguration>(file => new() { FileName = file });
        page.Context.Services.AddSingleton(services => new GremoryCaseAdminOperations(page.Persistence, services.GetRequiredService<IDataSource<GameConfiguration>>(), AdminOperationTestServices.CreateExecutor(), new(TimeProvider.System), new() { ReadOnly = false }));
        var cut = page.Render<GremoryCase>("#gc-sentence");
        cut.WaitForState(() => cut.Find("#gc-sentence").TextContent.Contains("Jewel of Bless", StringComparison.Ordinal));

        page.Choose(cut, "gc-item", "Kris");
        cut.Find("#gc-login").Change("ann");
        cut.Find("#gc-level").Change("9");
        cut.Find("#gc-days").Change("3");
        Assert.That(cut.Find("#gc-sentence").TextContent, Does.StartWith("ann gets Kris +9 and has 3 days"));
        Assert.That(cut.FindAll("#gc-luck, #gc-skill, #gc-exc, #gc-option"), Is.Empty, "This Kris has no options.");
    }
}
