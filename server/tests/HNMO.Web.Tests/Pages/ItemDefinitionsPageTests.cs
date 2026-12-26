// <copyright file="ItemDefinitionsPageTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests.Pages;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Persistence.InMemory;
using HNMO.Web.AdminPanel.Pages;
using HNMO.Web.AdminPanel.Services;
using HNMO.Web.Shared.Components.Toast;
using HNMO.Web.Shared.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using NUnit.Framework;

/// <summary>
/// Verifies <see cref="ItemDefinitions"/> shows 72px pictures, chosen-language names, and words instead of codes.
/// </summary>
[TestFixture]
public sealed class ItemDefinitionsPageTests
{
    [Test]
    public void ItemDefinitionsPage_ShowsPictures_ChosenLanguageName_And_WordsInsteadOfCodes()
    {
        var previousUi = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
            var provider = new InMemoryPersistenceContextProvider();
            using var cfgCtx = provider.CreateNewConfigurationContext();
            var config = cfgCtx.CreateNew<GameConfiguration>();

            var kris = cfgCtx.CreateNew<ItemDefinition>();
            kris.Group = 0;
            kris.Number = 0;
            kris.Name = new LocalizedString("Kris");
            kris.Name = kris.Name.WithTranslation(CultureInfo.GetCultureInfo("vi"), "Dao găm Kris");
            kris.Width = 1;
            kris.Height = 2;

            var req1 = cfgCtx.CreateNew<AttributeRequirement>();
            req1.Attribute = HNMO.GameLogic.Attributes.Stats.TotalStrengthRequirementValue;
            req1.MinimumValue = 40;
            kris.Requirements.Add(req1);

            var req2 = cfgCtx.CreateNew<AttributeRequirement>();
            req2.Attribute = HNMO.GameLogic.Attributes.Stats.TotalAgilityRequirementValue;
            req2.MinimumValue = 40;
            kris.Requirements.Add(req2);

            config.Items.Add(kris);

            var hostSettings = new Mock<IHostSettingsService>();
            hostSettings.Setup(s => s.Load()).Returns(new HostSettings());

            using var ctx = new BunitContext();
            ctx.Services.AddSingleton<IDataSource<GameConfiguration>>(new FakeDataSource(config, cfgCtx));
            ctx.Services.AddSingleton(hostSettings.Object);
            ctx.Services.AddSingleton(Mock.Of<IToastService>());
            ctx.Services.AddSingleton<NavigationHistory>();
            ctx.Services.AddSingleton<ILogger<ItemDefinitions>>(NullLogger<ItemDefinitions>.Instance);

            var cut = ctx.Render<ItemDefinitions>();
            Assert.That(cut.Markup, Does.Contain("width:72px;height:72px"));
            Assert.That(cut.Markup, Does.Contain("Dao găm Kris"));
            Assert.That(cut.Markup, Does.Contain("Sức mạnh 40 / Nhanh nhẹn 40"));
            Assert.That(cut.Markup, Does.Not.Contain("<code>0:0</code>"));
            Assert.That(cut.Markup, Does.Not.Contain("Str40"));
            Assert.That(cut.Markup, Does.Not.Contain("Agi40"));
        }
        finally
        {
            CultureInfo.CurrentUICulture = previousUi;
        }
    }

    private sealed class FakeDataSource(GameConfiguration config, IContext context) : IDataSource<GameConfiguration>
    {
        public ValueTask<GameConfiguration> GetOwnerAsync(Guid ownerId = default, CancellationToken cancellationToken = default) => ValueTask.FromResult(config);
        public ValueTask DiscardChangesAsync() => ValueTask.CompletedTask;
        public ValueTask<IContext> GetContextAsync(CancellationToken cancellationToken = default) => ValueTask.FromResult(context);
        public ValueTask ForceDiscardChangesAsync() => ValueTask.CompletedTask;
        ValueTask<object> IDataSource.GetOwnerAsync(Guid ownerId, CancellationToken cancellationToken) => ValueTask.FromResult<object>(config);
        public bool IsSupporting(Type type) => type == typeof(GameConfiguration);
        public ValueTask InvalidateAsync() => ValueTask.CompletedTask;
        IEnumerable<T> IDataSource.GetAll<T>() => [];
        System.Collections.IEnumerable IDataSource.GetAll(Type type) => Array.Empty<object>();
        IIdentifiable? IDataSource.Get(Guid id) => null;
        public void Dispose() { }
    }
}
