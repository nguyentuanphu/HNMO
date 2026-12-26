// <copyright file="PlugInListSwitchTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Text.Json.Nodes;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.TeleportNpc;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.PlugIns;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Models;
using HNMO.Web.Shared.Services;
using HNMO.Web.Tests.Mcp;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

/// <summary>
/// The switches of the plug-in list: they say what the game does, and ask in words.
/// </summary>
[TestFixture]
public class PlugInListSwitchTests
{
    private static readonly Lazy<PlugInManager> Manager = new(() =>
    {
        var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
        manager.DiscoverAndRegisterPlugIns(typeof(TeleportNpcPlugIn).Assembly);
        manager.DiscoverAndRegisterPlugIns(typeof(HNMO.GameServer.GameServer).Assembly);
        return manager;
    });

    /// <summary>A feature which was saved as "off" on its own page can be switched on in the list, and works then.</summary>
    /// <param name="isActive">Whether the plug-in was on.</param>
    /// <param name="settings">The saved settings.</param>
    /// <param name="isOn">What the list has to show before.</param>
    /// <returns>The task.</returns>
    [TestCase(false, """{"$id":"1","Enabled":false,"Destinations":{"$id":"2","$values":[]}}""", false)]
    [TestCase(true, """{"$id":"1","Enabled":false,"Destinations":{"$id":"2","$values":[]}}""", false)]
    [TestCase(false, """{"$id":"1","Enabled":true,"Destinations":{"$id":"2","$values":[]}}""", false)]
    [TestCase(true, """{"$id":"1","Enabled":true,"Destinations":{"$id":"2","$values":[]}}""", true)]
    [TestCase(true, null, true)]
    public async Task OnMeansThatTheFeatureWorksAsync(bool isActive, string? settings, bool isOn)
    {
        var (controller, configuration, questions) = await CreateAsync(isActive, settings).ConfigureAwait(false);
        var item = (await controller.GetAsync(0, 10).ConfigureAwait(false)).Single();
        Assert.That(item.IsActive, Is.EqualTo(isOn), "before");

        await controller.ActivateAsync(item).ConfigureAwait(false);
        item = (await controller.GetAsync(0, 10).ConfigureAwait(false)).Single();
        Assert.Multiple(() =>
        {
            Assert.That(item.IsActive, Is.True, "in the list");
            Assert.That(configuration.IsActive, Is.True);
            Assert.That(settings is null || JsonNode.Parse(configuration.CustomConfiguration!)!["Enabled"]!.GetValue<bool>(), Is.True, "the saved settings");
        });

        await controller.DeactivateAsync(item).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(configuration.IsActive, Is.False);
            Assert.That(questions, Has.Count.EqualTo(2));
            Assert.That(questions[0], Does.StartWith("Switch on").And.Contain(item.PlugInName!));
            Assert.That(questions[1], Does.StartWith("Switch off").And.Contain(item.PlugInName!));
        });
    }

    /// <summary>Each plug-in which has an "Enabled" in its settings, also a new one, can be switched on in the list.</summary>
    /// <param name="plugInType">The type of the plug-in.</param>
    /// <returns>The task.</returns>
    [TestCaseSource(nameof(PlugInsWithEnabled))]
    public async Task EveryPlugInWithEnabledCanBeSwitchedOnAsync(Type plugInType)
    {
        var settings = Activator.CreateInstance(plugInType.GetCustomConfigurationType()!)!;
        settings.GetType().GetProperty("Enabled")!.SetValue(settings, false);
        var saved = new PlugInConfiguration();
        saved.SetConfiguration(settings, null);
        var before = JsonNode.Parse(saved.CustomConfiguration!)!.AsObject();
        var (controller, configuration, _) = await CreateAsync(true, saved.CustomConfiguration, plugInType).ConfigureAwait(false);
        var item = (await controller.GetAsync(0, 10).ConfigureAwait(false)).Single();
        Assert.That(item.IsActive, Is.False, "off by its settings");

        await controller.DeactivateAsync(item).ConfigureAwait(false);
        Assert.That(configuration.CustomConfiguration, Is.EqualTo(saved.CustomConfiguration), "switching off leaves the settings alone");

        await controller.ActivateAsync(item).ConfigureAwait(false);
        Assert.That((await controller.GetAsync(0, 10).ConfigureAwait(false)).Single().IsActive, Is.True);
        before["Enabled"] = true;
        Assert.That(JsonNode.DeepEquals(JsonNode.Parse(configuration.CustomConfiguration!), before), Is.True, "nothing else changed");
    }

    /// <summary>A plug-in whose settings know no "Enabled", or were never saved, keeps them as they are.</summary>
    /// <param name="plugInType">The type of the plug-in.</param>
    /// <param name="settings">The saved settings.</param>
    /// <returns>The task.</returns>
    [TestCase(typeof(MonsterAttributeScaler), """{"DamagePercentage":10}""")]
    [TestCase(typeof(MonsterAttributeScaler), null)]
    [TestCase(typeof(TeleportNpcPlugIn), null)]
    public async Task OtherSettingsAreNotTouchedAsync(Type plugInType, string? settings)
    {
        var (controller, configuration, _) = await CreateAsync(false, settings, plugInType).ConfigureAwait(false);
        await controller.ActivateAsync((await controller.GetAsync(0, 10).ConfigureAwait(false)).Single()).ConfigureAwait(false);
        Assert.Multiple(() =>
        {
            Assert.That(configuration.IsActive, Is.True);
            Assert.That(configuration.CustomConfiguration, Is.EqualTo(settings));
        });
    }

    /// <summary>The filter "Inactive" of the list finds a feature which is off by its settings.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task TheFilterCountsTheSettingsAsync()
    {
        var (controller, _, _) = await CreateAsync(true, """{"Enabled":false}""").ConfigureAwait(false);
        controller.ActiveFilter = PlugInActiveFilter.Active;
        Assert.That(await controller.GetAsync(0, 10).ConfigureAwait(false), Is.Empty);
        controller.ActiveFilter = PlugInActiveFilter.Inactive;
        Assert.That(await controller.GetAsync(0, 10).ConfigureAwait(false), Has.Count.EqualTo(1));
    }

    private static IEnumerable<TestCaseData> PlugInsWithEnabled()
        => new[] { typeof(TeleportNpcPlugIn).Assembly, typeof(HNMO.GameServer.GameServer).Assembly }
            .SelectMany(PlugInManager.DiscoverPlugInTypes)
            .Where(type => type.GetCustomConfigurationType()?.GetProperty("Enabled")?.PropertyType == typeof(bool))
            .Select(type => new TestCaseData(type).SetArgDisplayNames(type.Name));

    private static async Task<(PlugInController Controller, PlugInConfiguration Configuration, List<string> Questions)> CreateAsync(bool isActive, string? settings, Type? plugInType = null)
    {
        var provider = new InMemoryPersistenceContextProvider();
        using var context = provider.CreateNewContext();
        var gameConfiguration = context.CreateNew<GameConfiguration>();
        var configuration = context.CreateNew<PlugInConfiguration>();
        configuration.TypeId = (plugInType ?? typeof(TeleportNpcPlugIn)).GUID;
        configuration.IsActive = isActive;
        configuration.CustomConfiguration = settings;
        gameConfiguration.PlugInConfigurations.Add(configuration);
        await context.SaveChangesAsync().ConfigureAwait(false);

        var source = new Mock<IDataSource<GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfiguration);
        var operations = new PluginWriteOperations(provider, source.Object, Manager.Value, AdminOperationTestServices.CreateExecutor(), new AdminChangeConfirmation(TimeProvider.System), new AdminWriteSettings { ReadOnly = false });

        var questions = new List<string>();
        var modal = new Mock<IModalService>();
        modal.Setup(m => m.Show<ModalQuestion>(It.IsAny<string>(), It.IsAny<ModalParameters>(), It.IsAny<ModalOptions>())).Returns((string _, ModalParameters parameters, ModalOptions _) =>
        {
            questions.Add((string)parameters.Single(parameter => parameter.Key == nameof(ModalQuestion.Question)).Value!);
            return Mock.Of<IModalReference>(reference => reference.Result == Task.FromResult(ModalResult.Ok(true)));
        });
        var toast = new Mock<IToastService>(MockBehavior.Strict);
        return (new PlugInController(source.Object, modal.Object, provider, operations, toast.Object), configuration, questions);
    }
}
