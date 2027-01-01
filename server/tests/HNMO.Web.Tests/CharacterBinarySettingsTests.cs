// <copyright file="CharacterBinarySettingsTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using System.Threading;
using Bunit;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.MuHelper;
using HNMO.GameLogic.PlugIns.UltimateAutoPlay;
using HNMO.Persistence;
using HNMO.Web.Shared.Components.Form;
using HNMO.Web.Shared.Components.Modal;
using HNMO.Web.Shared.Services;
using Microsoft.Extensions.DependencyInjection;
using Moq;

/// <summary>Tests readable editors and codecs for Character.KeyConfiguration and Character.MuHelperConfiguration.</summary>
[TestFixture]
public sealed class CharacterBinarySettingsTests
{
    /// <summary>KeyConfigurationData round-trips skill and potion hotkeys.</summary>
    [Test]
    public void KeyConfigurationRoundTrips()
    {
        var data = new KeyConfigurationData { PotionQ = 3, PotionW = 6, LevelQ = 2 };
        data.SkillHotkeys[0] = 41;
        var bytes = data.ToBytes();
        var parsed = KeyConfigurationData.Parse(bytes);

        Assert.That(parsed.PotionQ, Is.EqualTo(3));
        Assert.That(parsed.PotionW, Is.EqualTo(6));
        Assert.That(parsed.LevelQ, Is.EqualTo(2));
        Assert.That(parsed.SkillHotkeys[0], Is.EqualTo(41));
        Assert.That(parsed.SkillHotkeys[1], Is.EqualTo(0xFFFF));
    }

    /// <summary>MuHelperBlobData round-trips fields matching MuHelperBlobCodec.</summary>
    [Test]
    public void MuHelperBlobDataRoundTripsWithMuHelperBlobCodec()
    {
        var blob = MuHelperBlobCodec.BuildDefaultBlob(new MuHelperConfiguration
        {
            DefaultHuntingRange = 5,
            DefaultPickJewel = true,
        });

        var parsed = MuHelperBlobData.Parse(blob);
        Assert.That(parsed.HuntingRange, Is.EqualTo(5));
        Assert.That(parsed.PickJewel, Is.True);

        parsed.HuntingRange = 4;
        parsed.AutoHeal = true;
        var updated = MuHelperBlobData.Parse(parsed.ToBytes(blob));
        Assert.That(updated.HuntingRange, Is.EqualTo(4));
        Assert.That(updated.AutoHeal, Is.True);
        Assert.That(updated.PickJewel, Is.True);
    }

    /// <summary>AutoForm renders readable editors for Character KeyConfiguration and MuHelperConfiguration.</summary>
    [Test]
    public void AutoFormRendersReadableKeyAndMuHelperEditorsForCharacter()
    {
        using var ctx = new BunitContext();
        ctx.JSInterop.Mode = JSRuntimeMode.Loose;
        ctx.Services.AddSingleton(Mock.Of<IChangeNotificationService>());
        ctx.Services.AddSingleton(Mock.Of<IModalService>());
        ctx.Services.AddSingleton(Mock.Of<ILookupController>());
        var gameSource = new Mock<IDataSource<GameConfiguration>>();
        gameSource.Setup(s => s.GetOwnerAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new GameConfiguration());
        ctx.Services.AddSingleton(gameSource.Object);

        var keyCfg = new KeyConfigurationData { PotionQ = 2 };
        var mhCfg = new MuHelperBlobData { HuntingRange = 6, AutoPotion = true };
        var character = new Character
        {
            Name = "Hero",
            KeyConfiguration = keyCfg.ToBytes(),
            MuHelperConfiguration = mhCfg.ToBytes(),
        };

        var cut = ctx.Render<AutoForm<Character>>(p => p.Add(f => f.Model, character));
        Assert.That(cut.FindAll("#char-key-config-editor"), Has.Count.EqualTo(1));
        Assert.That(cut.FindAll("#char-muhelper-config-editor"), Has.Count.EqualTo(1));

        cut.Find("#key-q").Change("7");
        Assert.That(KeyConfigurationData.Parse(character.KeyConfiguration).PotionQ, Is.EqualTo(7));

        cut.Find("#mh-hunting-range").Change("3");
        Assert.That(MuHelperBlobData.Parse(character.MuHelperConfiguration).HuntingRange, Is.EqualTo(3));
    }
}
