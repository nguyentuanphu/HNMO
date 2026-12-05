// <copyright file="SettingsListCreateTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using Bunit;
using HNMO.GameLogic.PlugIns;
using HNMO.Persistence;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>
/// "Create" in a list of plug-in settings (the announcements of Server announcements, the maps of Monster strength)
/// adds a new plain settings object; it failed with "Sequence contains no matching element", because the
/// in-memory context claims to support every type but can only create data model types.
/// </summary>
[TestFixture]
public sealed class SettingsListCreateTests
{
    /// <summary>Create adds a row for the per-map list of Monster strength without asking the context.</summary>
    [Test]
    public void CreateAddsAPlainSettingsObject()
    {
        using var context = new BunitContext();
        context.Services.AddSingleton<IChangeNotificationService, ChangeNotificationService>();
        context.Services.AddSingleton(new Mock<IModalService>().Object);
        context.Services.AddSingleton(new Mock<ILookupController>().Object);
        var persistence = new Mock<IContext>();
        persistence.Setup(c => c.IsSupporting(It.IsAny<Type>())).Returns(true);
        var settings = new MonsterAttributeScalerConfiguration();

        var table = context.Render<CascadingValue<EditContext>>(parameters => parameters
            .Add(cascade => cascade.Value, new EditContext(settings))
            .AddChildContent<CascadingValue<IContext>>(inner => inner
                .Add(cascade => cascade.Value, persistence.Object)
                .AddChildContent<ItemTable<MonsterAttributeScalerConfiguration.MonsterMapStrength>>(field => field
                    .Add(value => value.Value, settings.PerMap)
                    .Add(value => value.ValueExpression, () => settings.PerMap)
                    .Add(value => value.ValueChanged, value => settings.PerMap = value))));

        table.Find("button.btn-primary").Click();

        Assert.That(settings.PerMap, Has.Count.EqualTo(1));
        Assert.That(settings.PerMap.Single().Percentage, Is.EqualTo(25.0f));
        persistence.Verify(c => c.CreateNew<MonsterAttributeScalerConfiguration.MonsterMapStrength>(It.IsAny<object[]>()), Times.Never);
    }
}
