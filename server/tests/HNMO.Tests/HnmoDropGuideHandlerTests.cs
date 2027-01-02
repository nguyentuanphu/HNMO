// <copyright file="HnmoDropGuideHandlerTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.GameServer.MessageHandler;
using NUnit.Framework;

/// <summary>
/// Unit tests for <see cref="HnmoDropGuideHandlerPlugIn"/> verifying live <see cref="GameConfiguration"/> lookup.
/// </summary>
[TestFixture]
public sealed class HnmoDropGuideHandlerTests
{
    [Test]
    public void BuildResponse_ByItemAndSearchQuery_ReturnsLiveMonsterMapAndWorldPoolSources()
    {
        var config = new HNMO.Persistence.BasicModel.GameConfiguration();
        var item = new HNMO.Persistence.BasicModel.ItemDefinition
        {
            Group = 14,
            Number = 13,
            Name = "Jewel of Bless",
            IsActive = true,
        };
        config.Items.Add(item);

        var monsterGroup = new HNMO.Persistence.BasicModel.DropItemGroup { Description = "Monster Bless Drop" };
        monsterGroup.PossibleItems.Add(item);
        var monster = new HNMO.Persistence.BasicModel.MonsterDefinition
        {
            Number = 41,
            Designation = "Death Cow",
            ObjectKind = NpcObjectKind.Monster,
            IsActive = true,
        };
        monster.Attributes.Add(new HNMO.Persistence.BasicModel.MonsterAttribute { AttributeDefinition = Stats.Level, Value = 57 });
        monster.DropItemGroups.Add(monsterGroup);

        var map = new HNMO.Persistence.BasicModel.GameMapDefinition { Number = 4, Name = "Lost Tower", IsActive = true };
        map.MonsterSpawns.Add(new HNMO.Persistence.BasicModel.MonsterSpawnArea { MonsterDefinition = monster, Quantity = 5 });
        config.Maps.Add(map);

        var worldGroup = new HNMO.Persistence.BasicModel.DropItemGroup
        {
            Description = "World Bless Pool",
            MinimumMonsterLevel = 25,
            MaximumMonsterLevel = 150,
        };
        worldGroup.PossibleItems.Add(item);
        config.DropItemGroups.Add(worldGroup);

        var byQuery = HnmoDropGuideHandlerPlugIn.BuildResponse(config, new HnmoDropGuideHandlerPlugIn.DropGuideRequestDto { Query = "bless" });
        Assert.Multiple(() =>
        {
            Assert.That(byQuery.Enabled, Is.True);
            Assert.That(byQuery.Results, Has.Count.EqualTo(1));
            Assert.That(byQuery.Item?.Group, Is.EqualTo(14));
            Assert.That(byQuery.Item?.Number, Is.EqualTo(13));
            Assert.That(byQuery.Sources, Has.Count.EqualTo(1));
            Assert.That(byQuery.Sources[0].MapEn, Is.EqualTo("Lost Tower"));
            Assert.That(byQuery.Sources[0].MonsterEn, Is.EqualTo("Death Cow"));
            Assert.That(byQuery.Sources[0].Level, Is.EqualTo(57));
            Assert.That(byQuery.Sources[0].MonsterPool, Is.True);
            Assert.That(byQuery.WorldPools, Has.Count.EqualTo(1));
            Assert.That(byQuery.WorldPools[0].MinLevel, Is.EqualTo(25));
            Assert.That(byQuery.WorldPools[0].MaxLevel, Is.EqualTo(150));
        });

        var empty = HnmoDropGuideHandlerPlugIn.BuildResponse(config, null);
        Assert.Multiple(() =>
        {
            Assert.That(empty.Enabled, Is.True);
            Assert.That(empty.Item, Is.Null);
            Assert.That(empty.Sources, Is.Empty);
            Assert.That(empty.WorldPools, Is.Empty);
        });
    }

    [Test]
    public void SubCodes_UseReservedF5_89_And_8A()
    {
        Assert.Multiple(() =>
        {
            Assert.That(HnmoDropGuideHandlerPlugIn.RequestSubCode, Is.EqualTo(0x89));
            Assert.That(HnmoDropGuideHandlerPlugIn.ResponseSubCode, Is.EqualTo(0x8A));
        });
    }

    [Test]
    public void IsItemGuideEnabled_FollowsWebsitePlugInActiveAndFlag()
    {
        var emptyConfig = new HNMO.Persistence.BasicModel.GameConfiguration();
        Assert.That(HnmoDropGuideHandlerPlugIn.IsItemGuideEnabled(emptyConfig), Is.False);

        var plugInConfig = new HNMO.Persistence.BasicModel.PlugInConfiguration
        {
            TypeId = typeof(HNMO.GameLogic.PlugIns.WebsitePlugIn).GUID,
            IsActive = true,
            CustomConfiguration = "{\"ItemGuideEnabled\":false}",
        };
        var disabledConfig = new HNMO.Persistence.BasicModel.GameConfiguration();
        disabledConfig.PlugInConfigurations.Add(plugInConfig);
        Assert.That(HnmoDropGuideHandlerPlugIn.IsItemGuideEnabled(disabledConfig), Is.False);

        plugInConfig.CustomConfiguration = "{\"ItemGuideEnabled\":true}";
        Assert.That(HnmoDropGuideHandlerPlugIn.IsItemGuideEnabled(disabledConfig), Is.True);

        plugInConfig.IsActive = false;
        Assert.That(HnmoDropGuideHandlerPlugIn.IsItemGuideEnabled(disabledConfig), Is.False);
    }
}
