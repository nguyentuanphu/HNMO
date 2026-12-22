// <copyright file="PlugInActivationQuestionTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.PlugIns;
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
/// Tests the question before a plug-in is switched on or off on the plug-ins page.
/// </summary>
[TestFixture]
[NonParallelizable]
public class PlugInActivationQuestionTests
{
    /// <summary>
    /// The question names the plug-in and what happens, in the language of the page, instead of showing raw data.
    /// </summary>
    /// <param name="language">The language of the page.</param>
    /// <param name="activate">Whether the plug-in is switched on.</param>
    /// <param name="title">The expected title.</param>
    /// <param name="question">The expected question.</param>
    [TestCase("en", true, "Activate plugin", "Do you want to activate the plugin \"Saving\"?")]
    [TestCase("en", false, "Deactivate plugin", "Do you want to deactivate the plugin \"Saving\"?")]
    [TestCase("vi", true, "Bật plugin", "Bạn có muốn bật plugin \"Saving\" không?")]
    [TestCase("vi", false, "Tắt plugin", "Bạn có muốn tắt plugin \"Saving\" không?")]
    public async Task QuestionNamesThePlugInAsync(string language, bool activate, string title, string question)
    {
        var previousCulture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        try
        {
            var provider = new InMemoryPersistenceContextProvider();
            using var setup = provider.CreateNewContext();
            var gameConfiguration = setup.CreateNew<GameConfiguration>();
            var plugIn = setup.CreateNew<PlugInConfiguration>();
            plugIn.TypeId = typeof(PeriodicSaveProgressPlugIn).GUID;
            plugIn.IsActive = !activate;
            gameConfiguration.PlugInConfigurations.Add(plugIn);
            await setup.SaveChangesAsync().ConfigureAwait(false);

            var source = new Mock<IDataSource<GameConfiguration>>();
            source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(gameConfiguration);
            var manager = new PlugInManager([], NullLoggerFactory.Instance, null, null);
            manager.RegisterPlugIn<IPeriodicTaskPlugIn, PeriodicSaveProgressPlugIn>();
            var operations = new PluginWriteOperations(
                provider,
                source.Object,
                manager,
                AdminOperationTestServices.CreateExecutor(),
                new AdminChangeConfirmation(TimeProvider.System),
                new AdminWriteSettings { ReadOnly = false });

            var closed = new Mock<IModalReference>();
            closed.Setup(m => m.Result).Returns(Task.FromResult(ModalResult.Cancel()));
            string? shownTitle = null;
            string? shownQuestion = null;
            var modals = new Mock<IModalService>();
            modals.Setup(m => m.Show<ModalQuestion>(It.IsAny<string>(), It.IsAny<ModalParameters?>(), It.IsAny<ModalOptions?>()))
                .Callback((string shown, ModalParameters? parameters, ModalOptions? _) =>
                {
                    shownTitle = shown;
                    shownQuestion = parameters!.Single(p => p.Key == nameof(ModalQuestion.Question)).Value as string;
                })
                .Returns(closed.Object);
            var toasts = new Mock<IToastService>();
            var controller = new PlugInController(source.Object, modals.Object, provider, operations, toasts.Object);

            var item = new PlugInConfigurationViewItem(plugIn) { TypeId = plugIn.TypeId, PlugInName = "Saving" };
            await (activate ? controller.ActivateAsync(item) : controller.DeactivateAsync(item)).ConfigureAwait(false);

            Assert.That(toasts.Invocations, Is.Empty);
            Assert.That(shownTitle, Is.EqualTo(title));
            Assert.That(shownQuestion, Is.EqualTo(question));
            Assert.That(plugIn.IsActive, Is.EqualTo(!activate), "cancelled");
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousCulture;
        }
    }
}
