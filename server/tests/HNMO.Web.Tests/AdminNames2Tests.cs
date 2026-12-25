// <copyright file="AdminNames2Tests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Globalization;
using System.Threading;
using Bunit;
using HNMO.Persistence;
using HNMO.Persistence.BasicModel;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Components.GamePictures;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>Verifies readable names and wrapping behavior for fix/109-admin-names-2.</summary>
[TestFixture]
public class AdminNames2Tests
{
    private CultureInfo _culture = null!;

    /// <summary>Uses English texts by default.</summary>
    [SetUp]
    public void SetUp()
    {
        this._culture = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
    }

    /// <summary>Restores the culture.</summary>
    [TearDown]
    public void TearDown() => CultureInfo.CurrentUICulture = this._culture;

    /// <summary>LookupNumberField shows the name of the object; its tooltip keeps the number, for a host who needs it.</summary>
    [Test]
    public void LookupNumberFieldShowsTheNameAndKeepsTheNumberInTheTooltip()
    {
        var config = new GameConfiguration();
        config.Maps.Add(new GameMapDefinition { Number = 0, Name = "Lorencia" });
        config.Items.Add(new ItemDefinition { Group = 14, Number = 13, Name = "Jewel of Bless" });

        var source = new Mock<IDataSource<HNMO.DataModel.Configuration.GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);

        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(source.Object);

        var mapField = ctx.Render<LookupNumberField>(p => p
            .Add(x => x.Kind, GamePictureKind.Map)
            .Add(x => x.Number, 0));

        var itemField = ctx.Render<LookupNumberField>(p => p
            .Add(x => x.Kind, GamePictureKind.Item)
            .Add(x => x.Group, 14)
            .Add(x => x.Number, 13));

        var missingField = ctx.Render<LookupNumberField>(p => p
            .Add(x => x.Kind, GamePictureKind.Map)
            .Add(x => x.Number, 999));

        Assert.Multiple(() =>
        {
            Assert.That(mapField.Find(".lookup-number__value").TextContent, Does.Contain("Lorencia"));
            Assert.That(itemField.Find(".lookup-number__value").TextContent, Does.Contain("Jewel of Bless"));
            Assert.That(mapField.Find(".lookup-number__value").GetAttribute("title"), Is.EqualTo("Number 0"));
            Assert.That(itemField.Find(".lookup-number__value").GetAttribute("title"), Is.EqualTo("Item group 14, number 13"));
            Assert.That(missingField.Find(".lookup-number__value").GetAttribute("title"), Is.EqualTo("Number 999"));
        });
    }

    /// <summary>LookupNumberField keeps an unknown number in its tooltip, in Vietnamese.</summary>
    [Test]
    public void UnknownNumberStaysInTheVietnameseTooltip()
    {
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("vi");
        var config = new GameConfiguration();
        var source = new Mock<IDataSource<HNMO.DataModel.Configuration.GameConfiguration>>();
        source.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(config);

        using var ctx = new BunitContext();
        ctx.Services.AddSingleton(source.Object);

        var missingField = ctx.Render<LookupNumberField>(p => p
            .Add(x => x.Kind, GamePictureKind.Map)
            .Add(x => x.Number, 999));

        Assert.That(missingField.Find(".lookup-number__value").GetAttribute("title"), Is.EqualTo("Số 999"));
    }
}
