// <copyright file="CloningTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.DataModel.Tests;

using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;
using HNMO.Annotations;
using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Composition;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.ItemCrafting;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Configuration.Quests;
using HNMO.DataModel.Entities;
using HNMO.Interfaces;

[TestFixture]
internal class CloningTests
{
    private static readonly IReadOnlyDictionary<string, string[]> Sources = ContractTests.ReadCatalog("enumerables.contract");

    private static IEnumerable<Type> CloneableTypes => typeof(Item).Assembly.GetExportedTypes().Where(x => x.IsDefined(typeof(CloneableAttribute), false));

    [Test]
    public void AllConfigurationTypesCanBeCloned()
    {
        Assert.That(CloneableTypes.Count(), Is.EqualTo(84));
    }

    /// <summary>
    /// Values are copied, references are looked up in the configuration, collections are compared.
    /// This also replaces what a filled target had before, even by <c>null</c>.
    /// The text does not say whether a clone shares the terrain data of a map with the original or gets a copy. Here only the content is compared, so that stays open.
    /// </summary>
    /// <param name="type">The type.</param>
    [TestCaseSource(nameof(CloneableTypes))]
    public void AssigningFollowsTheRuleOfEachProperty(Type type)
    {
        var properties = type.GetProperties().Where(x => x.SetMethod is not null).ToList();
        var single = properties.Where(x => ElementOf(x) is null).ToList();
        var defaults = RandomModel.CreateEmpty(type);
        var (found, changed, emptied, lost) = (new HashSet<PropertyInfo>(), new HashSet<PropertyInfo>(), new HashSet<PropertyInfo>(), new HashSet<PropertyInfo>());
        var reset = new HashSet<PropertyInfo>();
        for (var seed = 0u; seed < 24; seed++)
        {
            var graph = new RandomModel(seed);
            var source = graph.Create(type);
            var target = seed % 2 == 0 ? RandomModel.CreateEmpty(type) : graph.CreateFilled(type);
            foreach (var property in single.Where(x => seed % 8 == 7 && RandomModel.CanBeNull(x)))
            {
                property.SetValue(source, null);
            }

            // Defaults have to replace other values, too.
            foreach (var property in single.Where(x => seed % 8 == 3 && !IsReference(x) && (RandomModel.CanBeNull(x) || x.GetValue(defaults) is not null)))
            {
                property.SetValue(source, property.GetValue(defaults));
            }

            // Whether an object is not found must not depend on the random numbers.
            foreach (var property in single.Where(x => seed % 8 == 5 && IsReference(x)))
            {
                property.SetValue(source, RandomModel.CreateEmpty(property.PropertyType));
            }

            var before = properties.ToDictionary(x => x, x => ElementOf(x) is null ? x.GetValue(target) : ((IEnumerable)x.GetValue(target)!).Cast<object>().ToList());

            ((IAssignable)target).AssignValuesOf(source, graph.Configuration);

            CheckProperties(source, target, graph, properties, found, before);
            foreach (var property in single)
            {
                var value = property.GetValue(source);
                if (!Equals(value, before[property]))
                {
                    changed.Add(property);
                    if (Equals(value, property.GetValue(defaults)))
                    {
                        reset.Add(property);
                    }
                }

                if (before[property] is not null && value is null)
                {
                    emptied.Add(property);
                }
                else if (before[property] is not null && IsReference(property) && !graph.IsInConfiguration(value))
                {
                    lost.Add(property);
                }
            }
        }

        Assert.That(properties.Except(found), Is.EquivalentTo(properties.Where(IsNeverFound)));
        Assert.That(changed, Is.EquivalentTo(single), "These must have had another value.");
        Assert.That(single.Where(x => x.PropertyType == typeof(bool) || x.PropertyType.IsEnum).Except(reset), Is.Empty, "These must have been replaced by their defaults.");
        Assert.That(emptied, Is.EquivalentTo(single.Where(RandomModel.CanBeNull)), "These must have been replaced by null.");
        Assert.That(lost, Is.EquivalentTo(single.Where(IsReference)), "These must have been replaced by an object which is not found.");
    }

    /// <summary>The classes with collections need the collections of an inherited class, which has to override the method.</summary>
    /// <param name="type">The type.</param>
    [TestCaseSource(nameof(CloneableTypes))]
    public void TypesWithoutCollectionsCloneThemselves(Type type)
    {
        if (type.GetProperties().Any(x => ElementOf(x) is not null))
        {
            return;
        }

        for (var seed = 0u; seed < 10; seed++)
        {
            var graph = new RandomModel(seed);
            var source = graph.Create(type);
            var expected = RandomModel.CreateEmpty(type);
            ((IAssignable)expected).AssignValuesOf(source, graph.Configuration);

            var clone = type.GetMethod("Clone", [typeof(GameConfiguration)])!.Invoke(source, [graph.Configuration])!;

            Assert.That(clone, Is.Not.SameAs(source).And.TypeOf(type));
            foreach (var property in type.GetProperties())
            {
                Assert.That(property.GetValue(clone), Is.EqualTo(property.GetValue(expected)), property.Name);
            }
        }
    }

    /// <summary>
    /// Clones lose objects which they own, even within the same configuration.
    /// For the simple settings of a crafting, the area settings and the master definition of a skill, the ground and the goals
    /// of a battle zone, the item of a reward and the areas of the castle siege in which players appear again, this is always so,
    /// because the configuration has no list of their types. For the same reason the clone of a configuration loses its duels,
    /// its castle siege and its cash shop, and the definitions of servers and endpoints lose the client and the configuration of the server.
    /// The effect of a buff is lost if it belongs only to the buff, because only the effects of the configuration are listed.
    /// The author of the spec confirmed that the server does the same (question 42).
    /// </summary>
    [Test]
    public void SomeOwnedObjectsAreNotTakenOver()
    {
        var configuration = new TestConfiguration();
        var effect = new MagicEffectDefinition();
        var buff = new Buff { MagicEffectDefinition = effect, MinimumLevel = 7 };
        var clone = buff.Clone(configuration);
        Assert.That((clone.MagicEffectDefinition, clone.MinimumLevel), Is.EqualTo(((MagicEffectDefinition?)null, (int?)7)));
        configuration.MagicEffects.Add(effect);
        Assert.That(buff.Clone(configuration).MagicEffectDefinition, Is.SameAs(effect));

        var lost = CloneableTypes.SelectMany(x => x.GetProperties()).Where(x => x.DeclaringType == x.ReflectedType && IsNeverFound(x));
        Assert.That(lost.Select(x => $"{x.DeclaringType!.Name}.{x.Name}"), Is.EquivalentTo(new[]
        {
            "BattleZoneDefinition.Ground", "BattleZoneDefinition.LeftGoal", "BattleZoneDefinition.RightGoal",
            "CastleSiegeConfiguration.AttackRespawnArea", "CastleSiegeConfiguration.DefenseRespawnArea",
            "ConnectServerDefinition.Client", "GameConfiguration.CashShopConfiguration", "GameConfiguration.CastleSiegeConfiguration",
            "GameConfiguration.DuelConfiguration", "GameServerDefinition.ServerConfiguration",
            "ServerEndpoint.Client",
            "ItemCrafting.SimpleCraftingSettings", "QuestReward.ItemReward", "Skill.AreaSkillSettings", "Skill.MasterDefinition",
        }));
    }

    /// <summary>
    /// The power-ups of maps and the buffs of monsters are not listed, so they are cloned. The clones lose the parts which they own.
    /// The map and the monster are in the configuration, so that this happens even there. The rule is confirmed (question 42).
    /// </summary>
    [Test]
    public void PartsOfMapsAndMonstersLoseWhatTheyOwn()
    {
        var attribute = new AttributeDefinition(Guid.NewGuid(), "Attribute", null);
        var (map, monster) = ((GameMapDefinition)RandomModel.CreateEmpty(typeof(GameMapDefinition)), (MonsterDefinition)RandomModel.CreateEmpty(typeof(MonsterDefinition)));
        map.CharacterPowerUpDefinitions.Add(new() { TargetAttribute = attribute, Boost = new TestPowerUpValue(null) });
        monster.Buffs.Add(new() { MagicEffectDefinition = new(), MaximumLevel = 7 });
        var configuration = new TestConfiguration();
        configuration.Attributes.Add(attribute);
        configuration.Maps.Add(map);
        configuration.Monsters.Add(monster);

        var newMap = (GameMapDefinition)RandomModel.CreateEmpty(typeof(GameMapDefinition));
        newMap.AssignValuesOf(map, configuration);
        var newMonster = (MonsterDefinition)RandomModel.CreateEmpty(typeof(MonsterDefinition));
        newMonster.AssignValuesOf(monster, configuration);

        var powerUp = newMap.CharacterPowerUpDefinitions.Single();
        Assert.That((powerUp.TargetAttribute, powerUp.Boost), Is.EqualTo((attribute, (PowerUpDefinitionValue?)null)));
        var buff = newMonster.Buffs.Single();
        Assert.That((buff.MaximumLevel, buff.MagicEffectDefinition), Is.EqualTo(((int?)7, (MagicEffectDefinition?)null)));
    }

    /// <summary>The products and zones are not listed, so they are cloned. They refer to the objects of the configuration.</summary>
    [Test]
    public void ShopAndSiegeAreAssignedWithTheirParts()
    {
        var item = new ItemDefinition();
        var monster = new MonsterDefinition();
        var configuration = new TestConfiguration();
        configuration.Items.Add(item);
        configuration.Monsters.Add(monster);
        var package = new TestPackage { Name = "Package A", PackageSequence = 7 };
        package.Products.Add(new() { ItemDefinition = item, Quantity = 5 });
        var shop = (CashShopConfiguration)RandomModel.CreateEmpty(typeof(CashShopConfiguration));
        shop.Packages.Add(package);
        var siege = (CastleSiegeConfiguration)RandomModel.CreateEmpty(typeof(CastleSiegeConfiguration));
        siege.NpcDefinitions.Add(new() { MonsterDefinition = monster, InstanceId = 8 });
        siege.AttackMachineZones.Add(new() { X1 = 9 });

        var newShop = (CashShopConfiguration)RandomModel.CreateEmpty(typeof(CashShopConfiguration));
        newShop.AssignValuesOf(shop, configuration);
        var newSiege = (CastleSiegeConfiguration)RandomModel.CreateEmpty(typeof(CastleSiegeConfiguration));
        newSiege.AssignValuesOf(siege, configuration);

        var newPackage = newShop.Packages.Single();
        Assert.That(newPackage, Is.Not.SameAs(package));
        Assert.That((newPackage.Name.Value, newPackage.PackageSequence), Is.EqualTo(("Package A", 7)));
        var newProduct = newPackage.Products.Single();
        Assert.That(newProduct, Is.Not.SameAs(package.Products.Single()));
        Assert.That((newProduct.ItemDefinition, newProduct.Quantity), Is.EqualTo((item, 5)));
        var newNpc = newSiege.NpcDefinitions.Single();
        Assert.That(newNpc, Is.Not.SameAs(siege.NpcDefinitions.Single()));
        Assert.That((newNpc.MonsterDefinition, newNpc.InstanceId), Is.EqualTo((monster, (byte)8)));
        Assert.That(newSiege.AttackMachineZones.Single(), Is.Not.SameAs(siege.AttackMachineZones.Single()).And.Property("X1").EqualTo(9));
        Assert.That(newSiege.DefenseMachineZones, Is.Empty);
    }

    /// <summary>
    /// DM-053. A clone of an endpoint would be of the base type, so the endpoint of a chat server stays the same object.
    /// </summary>
    [Test]
    public void OnlyEndpointsOfGameServersAreCloned()
    {
        var gameServer = (GameServerDefinition)RandomModel.CreateEmpty(typeof(GameServerDefinition));
        gameServer.Endpoints.Add(new() { NetworkPort = 1234, AlternativePublishedPort = 2345 });
        var newGameServer = (GameServerDefinition)RandomModel.CreateEmpty(typeof(GameServerDefinition));
        newGameServer.AssignValuesOf(gameServer, new TestConfiguration());
        Assert.That(newGameServer.Endpoints.Single(), Is.Not.SameAs(gameServer.Endpoints.Single()).And.TypeOf<GameServerEndpoint>());
        Assert.That((newGameServer.Endpoints.Single().NetworkPort, newGameServer.Endpoints.Single().AlternativePublishedPort), Is.EqualTo((1234, 2345)));

        var chatServer = (ChatServerDefinition)RandomModel.CreateEmpty(typeof(ChatServerDefinition));
        chatServer.Endpoints.Add(new() { NetworkPort = 3456 });
        var newChatServer = (ChatServerDefinition)RandomModel.CreateEmpty(typeof(ChatServerDefinition));
        newChatServer.AssignValuesOf(chatServer, new TestConfiguration());
        Assert.That(newChatServer.Endpoints.Single(), Is.SameAs(chatServer.Endpoints.Single()));
        Assert.That(chatServer.Endpoints.Single().Clone(new TestConfiguration()), Is.TypeOf<ServerEndpoint>().And.Property("NetworkPort").EqualTo(3456));
    }

    /// <summary>A configuration finds itself, so a game server which belongs to it still does so after cloning.</summary>
    [Test]
    public void GameServerKeepsItsConfiguration()
    {
        var configuration = new TestConfiguration();
        var server = (GameServerDefinition)RandomModel.CreateEmpty(typeof(GameServerDefinition));
        (server.GameConfiguration, server.ServerConfiguration) = (configuration, new());
        var copy = (GameServerDefinition)RandomModel.CreateEmpty(typeof(GameServerDefinition));

        copy.AssignValuesOf(server, configuration);
        Assert.That((copy.GameConfiguration, copy.ServerConfiguration), Is.EqualTo((configuration, (GameServerConfiguration?)null)));

        copy.AssignValuesOf(server, new TestConfiguration());
        Assert.That(copy.GameConfiguration, Is.Null);
    }

    /// <summary>
    /// Clones a whole configuration of inherited classes, which can clone themselves. For the same configuration the clone shares
    /// the listed objects. For an empty one it gets new objects without references, because nothing is found there.
    /// The rule is confirmed (question 42).
    /// </summary>
    /// <param name="seed">The seed.</param>
    [Test]
    public void WholeConfigurationIsCloned([Range(0u, 5u)] uint seed)
    {
        var graph = new RandomModel(seed, InheritedTypes.Create);
        var source = graph.Configuration;
        var properties = typeof(GameConfiguration).GetProperties();

        var shared = source.Clone(source);
        Assert.That(shared, Is.Not.SameAs(source).And.TypeOf(source.GetType()));
        CheckProperties(source, shared, graph, properties, []);
        Assert.That(shared.Items, Is.EqualTo(source.Items));
        Assert.That((shared.DuelConfiguration, shared.CastleSiegeConfiguration, shared.CashShopConfiguration), Is.EqualTo(((DuelConfiguration?)null, (CastleSiegeConfiguration?)null, (CashShopConfiguration?)null)));

        graph.Forget();
        var copy = source.Clone(new TestConfiguration());
        CheckProperties(source, copy, graph, properties, []);
        Assert.That(copy.Items, Has.Count.EqualTo(2).And.None.SameAs(source.Items.First()));
        Assert.That(copy.Items.Select(x => x.Name.Value), Is.EqualTo(source.Items.Select(x => x.Name.Value)));
    }

    /// <summary>Clones refer to the objects of the new configuration, not to those of the old one.</summary>
    [Test]
    public void ReferencesAreLookedUpInTheConfiguration()
    {
        var attribute = new AttributeDefinition(Guid.NewGuid(), "Strength", null);
        var sameAttribute = new AttributeDefinition(attribute.Id, "Other label", null);
        var optionType = new ItemOptionType { Id = ItemOptionTypes.Luck.Id };
        var configuration = new TestConfiguration();
        configuration.Attributes.Add(new());
        configuration.Attributes.Add(sameAttribute);
        configuration.ItemOptionTypes.Add(optionType);

        Assert.That(new AttributeRequirement { Attribute = attribute }.Clone(configuration).Attribute, Is.SameAs(sameAttribute));
        Assert.That(new CombinationBonusRequirement { OptionType = ItemOptionTypes.Luck }.Clone(configuration).OptionType, Is.SameAs(optionType));
        Assert.That(new CombinationBonusRequirement { OptionType = ItemOptionTypes.Excellent }.Clone(configuration).OptionType, Is.Null);
    }

    [Test]
    public void InheritedOptionIsClonedAsAWhole()
    {
        var configuration = new TestConfiguration();
        ItemOption option = new TestOption((2, null)) { Number = 7, SubOptionType = 3, Weight = 9, LevelType = LevelType.ItemLevel };
        var clone = (IncreasableItemOption)((ICloneable<ItemOption>)option).Clone(configuration);

        Assert.That((clone.Number, clone.SubOptionType, clone.Weight, clone.LevelType), Is.EqualTo((7, 3, (byte)9, LevelType.ItemLevel)));
        Assert.That(clone.LevelDependentOptions.Single().Level, Is.EqualTo(2));
    }

    /// <summary>A gate refers to the map and the gate of the new configuration.</summary>
    [Test]
    public void InheritedGatesAreClonedAsAWhole()
    {
        var map = (GameMapDefinition)RandomModel.CreateEmpty(typeof(GameMapDefinition));
        var target = new ExitGate { X1 = 1, Y1 = 2, X2 = 3, Y2 = 4, Direction = Direction.East, Map = map, IsSpawnGate = true };
        map.ExitGates.Add(target);
        var configuration = new TestConfiguration();
        configuration.Maps.Add(map);
        Gate enter = new EnterGate { X1 = 5, Y1 = 6, X2 = 7, Y2 = 8, Number = 9, LevelRequirement = 10, TargetGate = target };

        var clone = (EnterGate)((ICloneable<Gate>)enter).Clone(configuration);
        Assert.That(clone, Is.Not.SameAs(enter));
        Assert.That((clone.X1, clone.Y1, clone.X2, clone.Y2), Is.EqualTo(((byte)5, (byte)6, (byte)7, (byte)8)));
        Assert.That((clone.Number, clone.LevelRequirement, clone.TargetGate), Is.EqualTo(((short)9, (short)10, target)));

        var exit = target.Clone(configuration);
        Assert.That(exit, Is.Not.SameAs(target));
        Assert.That((exit.Direction, exit.IsSpawnGate, exit.Map, exit.ToString()), Is.EqualTo((Direction.East, true, map, target.ToString())));
        Assert.That(exit.Clone(new TestConfiguration()).Map, Is.Null);
    }

    [Test]
    public void InheritedDropGroupIsClonedAsAWhole()
    {
        var item = new ItemDefinition();
        var configuration = new TestConfiguration();
        configuration.Items.Add(item);
        DropItemGroup group = new TestItemDropGroup
        {
            Description = "Box",
            Chance = 0.25,
            ItemType = SpecialItemType.Money,
            SourceItemLevel = 8,
            MoneyAmount = 10_000,
            DropEffect = ItemDropEffect.Swirl,
        };
        group.PossibleItems.Add(item);

        var clone = (ItemDropItemGroup)((ICloneable<DropItemGroup>)group).Clone(configuration);

        Assert.That(clone, Is.Not.SameAs(group));
        Assert.That((clone.Description.Value, clone.Chance, clone.ItemType), Is.EqualTo(("Box", 0.25, SpecialItemType.Money)));
        Assert.That((clone.SourceItemLevel, clone.MoneyAmount, clone.DropEffect), Is.EqualTo(((byte)8, 10_000, ItemDropEffect.Swirl)));
        Assert.That(clone.PossibleItems.Single(), Is.SameAs(item));

        // A plain group can take over the common values of an inherited one.
        var plain = (DropItemGroup)RandomModel.CreateEmpty(typeof(DropItemGroup));
        ((IAssignable)plain).AssignValuesOf(group, configuration);
        Assert.That((plain.Description.Value, plain.Chance, plain.PossibleItems.Count), Is.EqualTo(("Box", 0.25, 1)));
    }

    /// <summary>The parts of the settings are cloned, but the items and option types come from the configuration.</summary>
    [Test]
    public void CraftingSettingsAreAssignedWithTheirParts()
    {
        var item = new ItemDefinition();
        var luck = new ItemOptionType { Id = ItemOptionTypes.Luck.Id };
        var configuration = new TestConfiguration();
        configuration.Items.Add(item);
        configuration.ItemOptionTypes.Add(luck);
        var required = new TestRequiredItem { MinimumAmount = 2, FailResult = MixResult.ThirdWingsDowngradedRandom };
        required.PossibleItems.Add(item);
        required.RequiredItemOptions.Add(ItemOptionTypes.Luck);
        var result = new ItemCraftingResultItem { ItemDefinition = item, AddLevel = 1 };
        var settings = new TestCraftingSettings { SuccessPercent = 80, ResultItemSelect = ResultItemSelection.All };
        settings.RequiredItems.Add(required);
        settings.ResultItems.Add(result);

        var target = new TestCraftingSettings { SuccessPercent = 5 };
        target.RequiredItems.Add(new TestRequiredItem());
        target.AssignValuesOf(settings, configuration);

        Assert.That((target.SuccessPercent, target.ResultItemSelect), Is.EqualTo(((byte)80, ResultItemSelection.All)));
        var newRequired = target.RequiredItems.Single();
        Assert.That(newRequired, Is.Not.SameAs(required));
        Assert.That((newRequired.MinimumAmount, newRequired.FailResult), Is.EqualTo(((byte)2, MixResult.ThirdWingsDowngradedRandom)));
        Assert.That(newRequired.PossibleItems.Single(), Is.SameAs(item));
        Assert.That(newRequired.RequiredItemOptions.Single(), Is.SameAs(luck));
        var newResult = target.ResultItems.Single();
        Assert.That(newResult, Is.Not.SameAs(result));
        Assert.That((newResult.ItemDefinition, newResult.AddLevel), Is.EqualTo((item, (byte)1)));
    }

    /// <summary>DM-033 for the clone.</summary>
    [Test]
    public void ClonedItemKeepsItsPentagram()
    {
        var item = new TestItem { PentagramElement = 1, PentagramErrtels = "221=1=0:1,1:2|231=1=0:3|||" };
        var clone = item.Clone(new TestConfiguration());

        Assert.That(clone.PentagramElement, Is.EqualTo(1));
        Assert.That(clone.PentagramErrtels, Is.EqualTo(item.PentagramErrtels));
        Assert.That(clone.PentagramErrtels!.Split('|'), Has.Length.EqualTo(5));

        item.PentagramErrtels = "0:1,1:3,2:5";
        Assert.That(item.Clone(new TestConfiguration()).PentagramErrtels, Is.EqualTo("0:1,1:3,2:5"));
    }

    /// <summary>A clone takes over the values which <see cref="Item.AssignValues"/> leaves out.</summary>
    [Test]
    public void ClonedItemHasSlotAndPrice()
    {
        var clone = new TestItem { ItemSlot = 15, StorePrice = 50000, StorePriceCoinType = CashShopCoinType.WCoinP }.Clone(new TestConfiguration());
        Assert.That((clone.ItemSlot, clone.StorePrice, clone.StorePriceCoinType), Is.EqualTo(((byte)15, 50000, CashShopCoinType.WCoinP)));
    }

    /// <summary>DM-051.</summary>
    [Test]
    public void ValuesAreReplaced()
    {
        var target = new List<int> { 0, 1, 2 };
        target.AssignCollection([1, 3]);
        Assert.That(target, Is.EqualTo(new[] { 1, 3 }));
    }

    /// <summary>Compares both kinds of collections with a simple model.</summary>
    [Test]
    public void CollectionsBecomeEqualSets()
    {
        var input = new Random(51);
        var objects = Enumerable.Range(0, 8).Select(_ => new object()).ToArray();
        for (var i = 0; i < 1000; i++)
        {
            var before = Enumerable.Range(0, input.Next(8)).Select(_ => input.Next(8)).ToList();
            var source = Enumerable.Range(0, input.Next(8)).Select(_ => input.Next(8)).ToList();
            var expected = before.Where(source.Contains).ToList();
            foreach (var value in source.Where(x => !expected.Contains(x)))
            {
                expected.Add(value);
            }

            var values = before.ToList();
            values.AssignCollection(source);
            Assert.That(values, Is.EqualTo(expected));

            var references = before.Select(x => objects[x]).ToList();
            references.AssignCollection(source.Select(x => objects[x]).ToList(), new TestConfiguration());
            Assert.That(references, Is.EqualTo(expected.Select(x => objects[x])));
        }
    }

    /// <summary>DM-052.</summary>
    [Test]
    public void ElementsAreLookedUpThenClonedThenShared()
    {
        var known = new ItemOptionType { Id = Guid.NewGuid() };
        var configuration = new TestConfiguration();
        configuration.ItemOptionTypes.Add(known);
        var types = new List<ItemOptionType>();
        ItemOptionType[] sources = [new() { Id = known.Id }, new() { Id = Guid.NewGuid(), IsVisible = true }];

        types.AssignCollection(sources, configuration);

        Assert.That(types, Has.Count.EqualTo(2));
        Assert.That(types[0], Is.SameAs(known));
        Assert.That(types[1], Is.Not.SameAs(sources[1]).And.EqualTo(sources[1]).And.Property(nameof(ItemOptionType.IsVisible)).True);

        var plain = new List<object>();
        object[] others = [new(), new OldCloneable(new object()), new OldCloneable(null)];
        plain.AssignCollection(others, configuration);
        Assert.That(plain[0], Is.SameAs(others[0]));
        Assert.That(plain[1], Is.SameAs(((OldCloneable)others[1]).Copy));
        Assert.That(plain[2], Is.SameAs(others[2]));

        var shared = new List<AttributeRelationship>();
        var relationship = new AttributeRelationship();
        shared.AssignCollection([relationship], configuration);
        Assert.That(shared.Single(), Is.SameAs(relationship));
    }

    [Test]
    public void EqualElementsAreNotAddedAgain()
    {
        var kept = new ItemOptionType { Id = ItemOptionTypes.Luck.Id };
        var types = new List<ItemOptionType> { kept };

        types.AssignCollection([ItemOptionTypes.Luck], new TestConfiguration());

        Assert.That(types, Has.Count.EqualTo(1));
        Assert.That(types[0], Is.SameAs(kept));
    }

    /// <summary>The clone of an element refers to the configuration which was given for the collection.</summary>
    [Test]
    public void ElementsAreClonedForTheConfiguration()
    {
        var luck = new ItemOptionType { Id = ItemOptionTypes.Luck.Id };
        var configuration = new TestConfiguration();
        configuration.ItemOptionTypes.Add(luck);
        var requirement = new CombinationBonusRequirement { OptionType = ItemOptionTypes.Luck, SubOptionType = 4, MinimumCount = 3 };
        var requirements = new List<CombinationBonusRequirement>();

        requirements.AssignCollection([requirement], configuration);

        var clone = requirements.Single();
        Assert.That(clone, Is.Not.SameAs(requirement));
        Assert.That(clone.OptionType, Is.SameAs(luck));
        Assert.That((clone.SubOptionType, clone.MinimumCount), Is.EqualTo((4, 3)));
    }

    [Test]
    public void CloneForTheConfigurationComesFirst()
    {
        var configuration = new TestConfiguration();
        var element = new CloneableInBothWays();
        var elements = new List<CloneableInBothWays>();

        elements.AssignCollection([element], configuration);

        Assert.That(elements.Single(), Is.SameAs(element.CopyForConfiguration));
        Assert.That(element.UsedConfiguration, Is.SameAs(configuration));
    }

    /// <summary>A path which is in the catalog, and can be followed with the types which exist, must be searched.</summary>
    [Test]
    public void ConfigurationIsSearchedAsTheCatalogSays()
    {
        var compared = 0;
        for (var seed = 0u; seed < 20; seed++)
        {
            var configuration = new RandomModel(seed).Configuration;
            var expected = Sources.Keys.Select(x => (Name: x, Objects: Follow(configuration, x))).Where(x => x.Objects is not null).ToList();

            Assert.That(GameConfigurationHelper.Enumerables.Keys.Select(x => x.Name), Is.EquivalentTo(expected.Select(x => x.Name)));
            foreach (var (type, objects) in GameConfigurationHelper.Enumerables)
            {
                var actual = objects(configuration).Cast<object>().ToList();
                var wanted = expected.Single(x => x.Name == type.Name).Objects!;
                Assert.That(actual.SequenceEqual(wanted, ReferenceEqualityComparer.Instance), Is.True, type.Name);
                Assert.That(actual, Has.All.InstanceOf(type));
                compared += actual.Count;
            }
        }

        Assert.That(compared, Is.GreaterThan(1000));
    }

    /// <summary>Here every collection has its first object twice, so the lists have it twice as well.</summary>
    [Test]
    public void NoListLeavesOutRepeatedObjects()
    {
        var repeated = new HashSet<Type>();
        for (var seed = 0u; seed < 8; seed++)
        {
            var configuration = new RandomModel(seed).Configuration;
            RepeatFirstObjects(configuration, new(ReferenceEqualityComparer.Instance));
            foreach (var (type, objects) in GameConfigurationHelper.Enumerables)
            {
                var wanted = Follow(configuration, type.Name)!;
                Assert.That(objects(configuration).Cast<object>().SequenceEqual(wanted, ReferenceEqualityComparer.Instance), Is.True, type.Name);
                if (wanted.Distinct(ReferenceEqualityComparer.Instance).Count() < wanted.Count)
                {
                    repeated.Add(type);
                }
            }
        }

        Assert.That(GameConfigurationHelper.Enumerables.Keys.Except(repeated), Is.EqualTo(new[] { typeof(GameConfiguration) }));
    }

    [Test]
    public void UnknownObjectsAreNotFound()
    {
        var configuration = new TestConfiguration();
        Assert.That(configuration.GetObjectsOf<Item>(), Is.Empty);
        Assert.That(configuration.GetObjectOfConfig(new Item()), Is.Null);
        Assert.That(configuration.GetObjectOfConfig((ItemDefinition?)null), Is.Null);
        Assert.That(configuration.GetObjectOfConfig(new ItemDefinition()), Is.Null);
        Assert.That(configuration.GetObjectOfConfig<GameConfiguration>(configuration), Is.SameAs(configuration));

        ItemDefinition[] definitions = [new(), new(), new()];
        Array.ForEach(definitions, configuration.Items.Add);
        Assert.That(configuration.GetObjectsOf<ItemDefinition>(), Is.EqualTo(definitions));
        Assert.That(configuration.GetObjectOfConfig(definitions[1]), Is.SameAs(definitions[1]));
    }

    /// <summary>Two classes with the same combo list it twice, and the number of an effect does not matter.</summary>
    [Test]
    public void ListsAreNotFiltered()
    {
        var configuration = new TestConfiguration();
        var combo = (SkillComboDefinition)RandomModel.CreateEmpty(typeof(SkillComboDefinition));
        combo.Steps.Add(new());
        configuration.CharacterClasses.Add(new() { ComboDefinition = combo });
        configuration.CharacterClasses.Add(new() { ComboDefinition = combo });
        MagicEffectDefinition[] effects = [new() { Number = -1 }, new(), new() { Number = short.MinValue }, new() { Number = 1234 }];
        Array.ForEach(effects, configuration.MagicEffects.Add);

        Assert.That(configuration.GetObjectsOf<SkillComboDefinition>(), Is.EqualTo(new[] { combo, combo }));
        Assert.That(configuration.GetObjectsOf<SkillComboStep>().Count(), Is.EqualTo(2));
        Assert.That(configuration.GetObjectsOf<MagicEffectDefinition>(), Is.EqualTo(effects));
        Assert.That(new Buff { MagicEffectDefinition = effects[0] }.Clone(configuration).MagicEffectDefinition, Is.SameAs(effects[0]));
    }

    /// <summary>
    /// Classes without a combo and effects without values leave no gaps in the lists.
    /// The text does not mention missing objects, so it is unconfirmed that they are left out.
    /// </summary>
    [Test]
    public void MissingObjectsAreNotListed()
    {
        var configuration = new TestConfiguration();
        var combo = (SkillComboDefinition)RandomModel.CreateEmpty(typeof(SkillComboDefinition));
        combo.Steps.Add(new() { Order = 1 });
        configuration.CharacterClasses.Add(new());
        configuration.CharacterClasses.Add(new() { ComboDefinition = combo });
        var effect = (MagicEffectDefinition)RandomModel.CreateEmpty(typeof(MagicEffectDefinition));
        effect.Chance = new TestPowerUpValue(null);
        effect.PowerUpDefinitions.Add(new());
        configuration.MagicEffects.Add(effect);
        configuration.Maps.Add((GameMapDefinition)RandomModel.CreateEmpty(typeof(GameMapDefinition)));
        configuration.Monsters.Add(new());
        var game = (MiniGameDefinition)RandomModel.CreateEmpty(typeof(MiniGameDefinition));
        game.ChangeEvents.Add((MiniGameChangeEvent)RandomModel.CreateEmpty(typeof(MiniGameChangeEvent)));
        configuration.MiniGameDefinitions.Add(game);

        Assert.That(configuration.GetObjectsOf<SkillComboDefinition>(), Is.EqualTo(new[] { combo }));
        Assert.That(configuration.GetObjectsOf<SkillComboStep>(), Is.EqualTo(combo.Steps));
        Assert.That(configuration.GetObjectsOf<PowerUpDefinitionValue>(), Is.EqualTo(new[] { effect.Chance }));
        Assert.That(configuration.GetObjectsOf<SimpleElement>(), Is.Empty);
        Assert.That(configuration.GetObjectsOf<BattleZoneDefinition>(), Is.Empty);
        Assert.That(configuration.GetObjectsOf<ItemStorage>(), Is.Empty);
        Assert.That(configuration.GetObjectsOf<MonsterSpawnArea>(), Is.Empty);
    }

    /// <summary>The areas of the maps come before those of the mini games.</summary>
    [Test]
    public void AreasOfMiniGamesAreListedToo()
    {
        var configuration = new TestConfiguration();
        var ofMap = new MonsterSpawnArea();
        var ofGame = new MonsterSpawnArea();
        var changeEvent = (MiniGameChangeEvent)RandomModel.CreateEmpty(typeof(MiniGameChangeEvent));
        changeEvent.SpawnArea = ofGame;
        var game = (MiniGameDefinition)RandomModel.CreateEmpty(typeof(MiniGameDefinition));
        game.ChangeEvents.Add(changeEvent);
        configuration.MiniGameDefinitions.Add(game);
        var map = (GameMapDefinition)RandomModel.CreateEmpty(typeof(GameMapDefinition));
        map.MonsterSpawns.Add(ofMap);
        configuration.Maps.Add(map);

        Assert.That(configuration.GetObjectsOf<MonsterSpawnArea>(), Is.EqualTo(new[] { ofMap, ofGame }));
        Assert.That(configuration.GetObjectOfConfig(ofGame), Is.SameAs(ofGame));
    }

    /// <summary>The drop groups of the items are apart from those of the configuration.</summary>
    [Test]
    public void DropGroupsOfItemsAreListedApart()
    {
        var configuration = new TestConfiguration();
        var item = (ItemDefinition)RandomModel.CreateEmpty(typeof(ItemDefinition));
        var ofItem = new ItemDropItemGroup();
        var ofConfiguration = new DropItemGroup();
        item.DropItems.Add(ofItem);
        configuration.Items.Add(item);
        configuration.DropItemGroups.Add(ofConfiguration);

        Assert.That(configuration.GetObjectsOf<ItemDropItemGroup>(), Is.EqualTo(new[] { ofItem }));
        Assert.That(configuration.GetObjectsOf<DropItemGroup>(), Is.EqualTo(new[] { ofConfiguration }));
        Assert.That(configuration.GetObjectOfConfig<DropItemGroup>(ofItem), Is.Null);
        Assert.That(configuration.GetObjectOfConfig((object)ofItem), Is.SameAs(ofItem));
    }

    /// <summary>DM-054, with more types which are not registered.</summary>
    [Test]
    public void ObjectsAreFoundByTheirBaseTypeOrTheirOwnType()
    {
        var configuration = new TestConfiguration();
        var inherited = new TestItemDefinition();
        var definition = new ItemDefinition();
        var optionType = new ItemOptionType { Id = ItemOptionTypes.Luck.Id };
        configuration.Items.Add(inherited);
        configuration.Items.Add(definition);
        configuration.ItemOptionTypes.Add(optionType);

        Assert.That(configuration.GetObjectOfConfig((object)inherited), Is.SameAs(inherited));
        Assert.That(configuration.GetObjectOfConfig((object)definition), Is.SameAs(definition));
        Assert.That(configuration.GetObjectOfConfig((object)new OwnOptionType { Id = optionType.Id }), Is.SameAs(optionType));
        Assert.That(configuration.GetObjectOfConfig((object)new ItemDefinition()), Is.Null);
        Assert.That(configuration.GetObjectOfConfig((object)new Item()), Is.Null);
        configuration.DuelConfiguration = new();
        configuration.CastleSiegeConfiguration = new();
        configuration.CashShopConfiguration = new();
        object[] ofConfiguration = [configuration.DuelConfiguration, configuration.CastleSiegeConfiguration, configuration.CashShopConfiguration];
        Assert.That(ofConfiguration.Select(configuration.GetObjectOfConfig), Has.All.Null);
        object[] unregistered = [new DuelArea(), new CashShopPackage(), new CastleSiegeZoneDefinition(), new Buff(), new SimpleCraftingSettings(), new ItemCraftingRequiredItem(), new ItemCraftingResultItem(), new MasterSkillDefinition(), new Rectangle(), new QuestReward()];
        Assert.That(unregistered.Select(configuration.GetObjectOfConfig), Has.All.Null);
        Assert.That(configuration.GetObjectOfConfig((object?)null), Is.Null);
        Assert.That(() => configuration.GetObjectOfConfig(new object()), Throws.TypeOf<NullReferenceException>());
    }

    [Test]
    public void FirstOfEqualObjectsIsFound()
    {
        var configuration = new TestConfiguration();
        ItemOptionType[] types = [new() { Id = Guid.NewGuid() }, new() { Id = ItemOptionTypes.Luck.Id }, new() { Id = ItemOptionTypes.Luck.Id }];
        Array.ForEach(types, configuration.ItemOptionTypes.Add);

        Assert.That(configuration.GetObjectOfConfig(ItemOptionTypes.Luck), Is.SameAs(types[1]));
        Assert.That(configuration.GetObjectOfConfig((object)ItemOptionTypes.Luck), Is.SameAs(types[1]));
    }

    [Test]
    public void OnlyTheExactTypeIsLookedUp()
    {
        var configuration = new TestConfiguration();
        var options = new TestOptionDefinition(new TestOption());
        configuration.ItemOptions.Add(options);

        Assert.That(configuration.GetObjectsOf<IncreasableItemOption>(), Is.EqualTo(options.PossibleOptions));
        Assert.That(configuration.GetObjectsOf(typeof(IncreasableItemOption)), Is.EqualTo(options.PossibleOptions));
        Assert.That(configuration.GetObjectsOf<ItemOption>(), Is.Empty);
        Assert.That(configuration.GetObjectsOf(typeof(ItemOption)), Is.Empty);
        Assert.That(configuration.GetObjectsOf<TestOption>(), Is.Empty);
    }

    private static Type? ElementOf(PropertyInfo property)
    {
        return property.PropertyType.IsGenericType && property.PropertyType.GetGenericTypeDefinition() == typeof(ICollection<>)
            ? property.PropertyType.GenericTypeArguments[0]
            : null;
    }

    private static bool IsReference(PropertyInfo property) => property.GetMethod is { IsVirtual: true, IsFinal: false } && !property.PropertyType.IsValueType;

    private static bool IsNeverFound(PropertyInfo property)
    {
        return property.SetMethod is not null && ElementOf(property) is null && IsReference(property) && !GameConfigurationHelper.Enumerables.ContainsKey(property.PropertyType);
    }

    /// <summary>Adds the properties to <paramref name="found"/> for which there was something to take over.</summary>
    private static void CheckProperties(object source, object target, RandomModel graph, IEnumerable<PropertyInfo> properties, HashSet<PropertyInfo> found, Dictionary<PropertyInfo, object?>? before = null)
    {
        foreach (var property in properties)
        {
            var expected = property.GetValue(source);
            var actual = property.GetValue(target);
            if (ElementOf(property) is { } element)
            {
                // Elements which were already there keep their places.
                var elements = ((IEnumerable)expected!).Cast<object>().ToList();
                var kept = ((IEnumerable<object>?)before?[property] ?? []).Where(elements.Contains).ToList();
                CheckElements([.. kept, .. elements.Except(kept)], [.. ((IEnumerable)actual!).Cast<object>()], graph, element);
                found.Add(property);
            }
            else if (IsReference(property) && !graph.IsInConfiguration(expected))
            {
                Assert.That(actual, Is.Null, property.Name);
            }
            else
            {
                Assert.That(actual, IsReference(property) ? Is.SameAs(expected) : Is.EqualTo(expected), property.Name);
                found.Add(property);
            }
        }
    }

    private static void CheckElements(List<object> expected, List<object> actual, RandomModel graph, Type element)
    {
        Assert.That(expected, graph.IsEmpty ? Is.Not.Null : Is.Not.Empty);
        Assert.That(actual, Has.Count.EqualTo(expected.Count));
        foreach (var (before, after) in expected.Zip(actual))
        {
            if (graph.IsInConfiguration(before) || !element.IsDefined(typeof(CloneableAttribute), false))
            {
                Assert.That(after, Is.EqualTo(before));
                continue;
            }

            Assert.That(after, Is.Not.SameAs(before).And.InstanceOf(element));
            CheckProperties(before, after, graph, element.GetProperties().Where(x => x.SetMethod is not null), []);
        }
    }

    private static void RepeatFirstObjects(object parent, HashSet<object> done)
    {
        if (!done.Add(parent))
        {
            return;
        }

        foreach (var property in parent.GetType().GetProperties().Where(x => x.GetIndexParameters().Length == 0 && x.PropertyType.Assembly == typeof(Item).Assembly))
        {
            if (property.PropertyType.IsClass && property.GetValue(parent) is { } child)
            {
                RepeatFirstObjects(child, done);
            }
        }

        foreach (var property in parent.GetType().GetProperties().Where(x => ElementOf(x) is { IsClass: true }))
        {
            var list = (IList)property.GetValue(parent)!;
            list.Cast<object>().ToList().ForEach(x => RepeatFirstObjects(x, done));
            if (list.Count > 0)
            {
                list.Add(list[0]);
            }
        }
    }

    /// <summary>Follows the paths of a type.</summary>
    /// <returns>The objects, or <c>null</c> if no path can be followed yet.</returns>
    private static List<object>? Follow(GameConfiguration configuration, string typeName)
    {
        var results = Sources[typeName].Select(x => FollowPath(configuration, x)).OfType<List<object>>().ToList();
        return results.Count > 0 ? results.SelectMany(x => x).ToList() : null;
    }

    private static List<object>? FollowPath(GameConfiguration configuration, string path)
    {
        var steps = path.Split('.', StringSplitOptions.RemoveEmptyEntries);
        var type = typeof(GameConfiguration);
        List<object>? objects = [configuration];
        if (path.StartsWith('@'))
        {
            var name = steps[0][1..];
            type = GameConfigurationHelper.Enumerables.Keys.SingleOrDefault(x => x.Name == name);
            objects = Follow(configuration, name);
            steps = steps[1..];
        }

        foreach (var step in steps)
        {
            if (type?.GetProperty(step) is not { } property || objects is null)
            {
                return null;
            }

            type = ElementOf(property) ?? property.PropertyType;
            objects = objects.Select(x => property.GetValue(x)).SelectMany(x => x is IEnumerable many ? many.Cast<object?>() : [x]).OfType<object>().ToList();
        }

        return objects;
    }

    private class OldCloneable(object? copy) : ICloneable
    {
        public object? Copy => copy;

        /// <inheritdoc />
        public object Clone() => copy!;
    }

    private class OwnOptionType : ItemOptionType;

    private class CloneableInBothWays : ICloneable, ICloneable<CloneableInBothWays>
    {
        public CloneableInBothWays? CopyForConfiguration { get; private set; }

        public GameConfiguration? UsedConfiguration { get; private set; }

        /// <inheritdoc />
        public object Clone() => new CloneableInBothWays();

        /// <inheritdoc />
        public CloneableInBothWays Clone(GameConfiguration gameConfiguration)
        {
            this.UsedConfiguration = gameConfiguration;
            return this.CopyForConfiguration = new();
        }
    }

    /// <summary>
    /// Creates objects with random values, and a configuration to which some of them belong.
    /// </summary>
    private class RandomModel
    {
        private static readonly ConcurrentDictionary<PropertyInfo, bool> KnownNullability = new();

        private readonly Random _input;

        private readonly HashSet<object> _known = new(ReferenceEqualityComparer.Instance);

        private readonly Dictionary<Type, List<object>> _knownByType = [];

        private int _depth;

        private bool _withoutNull;

        private readonly Func<Type, object> _createEmpty;

        public RandomModel(uint seed, Func<Type, object>? createEmpty = null)
        {
            this._createEmpty = createEmpty ?? CreateEmpty;

            // Neighbouring seeds give similar numbers, so they are spread first.
            var spread = (seed + 1) * 0x9E3779B97F4A7C15;
            this._input = new((int)(((spread ^ (spread >> 30)) * 0xBF58476D1CE4E5B9) >> 33));
            this.Configuration = (GameConfiguration)this.Create(typeof(GameConfiguration));
            foreach (var objects in GameConfigurationHelper.Enumerables.Keys.Select(x => Follow(this.Configuration, x.Name)!))
            {
                this._known.UnionWith(objects);
            }
        }

        public GameConfiguration Configuration { get; }

        public static object CreateEmpty(Type type)
        {
            var result = type == typeof(ConstValueAttribute) ? new ConstValueAttribute(1, new())
                : type == typeof(Item) ? new TestItem()
                : type == typeof(IncreasableItemOption) ? new TestOption()
                : type == typeof(ItemCraftingRequiredItem) ? new TestRequiredItem()
                : type == typeof(CashShopPackage) ? new TestPackage()
                : Activator.CreateInstance(type, true)!;
            foreach (var property in type.GetProperties())
            {
                if (ElementOf(property) is { } element)
                {
                    property.SetValue(result, Activator.CreateInstance(typeof(List<>).MakeGenericType(element)));
                }
            }

            return result;
        }

        public static bool CanBeNull(PropertyInfo property)
        {
            return KnownNullability.GetOrAdd(property, x => new NullabilityInfoContext().Create(x).WriteState == NullabilityState.Nullable);
        }

        public bool IsEmpty => this._known.Count == 0;

        public bool IsInConfiguration(object? value) => value is not null && this._known.Contains(value);

        /// <summary>From now on no object counts as part of the configuration, as if there was an empty one.</summary>
        public void Forget() => this._known.Clear();

        /// <summary>Creates an object without <c>null</c> and without the defaults of flags and enums.</summary>
        /// <param name="type">The type.</param>
        /// <returns>The object.</returns>
        public object CreateFilled(Type type)
        {
            this._withoutNull = true;
            var result = this.Create(type);
            this._withoutNull = false;
            return result;
        }

        public object Create(Type type)
        {
            var result = this._createEmpty(type);
            foreach (var property in type.GetProperties().Where(x => x.SetMethod is not null && x.GetIndexParameters().Length == 0))
            {
                if (ElementOf(property) is { } element)
                {
                    var collection = property.GetValue(result);
                    var add = property.PropertyType.GetMethod("Add")!;
                    for (var i = 0; i < 2; i++)
                    {
                        if (element == typeof(int))
                        {
                            add.Invoke(collection, [(i * 100) + this._input.Next(100)]);
                        }
                        else if (this.Choose(property, element, true) is { } value)
                        {
                            add.Invoke(collection, [value]);
                        }
                    }
                }
                else if (type != typeof(ConstValueAttribute))
                {
                    var value = this.CreateValue(property, property.GetValue(result));
                    property.SetValue(result, value);
                    if (!Equals(property.GetValue(result), value))
                    {
                        Assert.Fail($"{type.Name}.{property.Name} does not keep {value}.");
                    }
                }
            }

            return result;
        }

        private object? CreateValue(PropertyInfo property, object? before)
        {
            if (!this._withoutNull && CanBeNull(property) && this._input.Next(5) == 0)
            {
                return null;
            }

            var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
            var staysDefault = !this._withoutNull && this._input.Next(4) == 0;
            return true switch
            {
                _ when staysDefault && (type == typeof(bool) || type.IsEnum) => before,
                _ when type == typeof(bool) => !(bool)before!,
                _ when type == typeof(LocalizedString) => new LocalizedString($"text {this._input.Next()}||vi=văn bản {this._input.Next()}"),
                _ when type == typeof(string) => $"text {this._input.Next()}",
                _ when type == typeof(byte[]) => new[] { (byte)this._input.Next(256) },
                _ when type == typeof(Guid) => Guid.NewGuid(),
                _ when type == typeof(TimeSpan) => TimeSpan.FromTicks((long)this.CreateNumber(typeof(long))),
                _ when type == typeof(DateTime) => new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(this._input.Next(1, 1_000_000)),
                _ when type.IsEnum => Enum.GetValues(type).Cast<object>().Where(x => !x.Equals(before)).OrderBy(_ => this._input.Next()).First(),
                _ when type.IsPrimitive => this.CreateNumber(type),
                _ when type.IsValueType => throw new NotSupportedException(type.Name),
                _ => this.Choose(property, type, false),
            };
        }

        /// <summary>Creates usual numbers and those at the limits of the type.</summary>
        private object CreateNumber(Type type)
        {
            object? Limit(string name) => type.GetField(name)!.GetValue(null);
            var isFraction = type == typeof(float) || type == typeof(double);
            var isSigned = Convert.ToDouble(Limit("MinValue")) < 0;
            return this._input.Next(8) switch
            {
                0 => Convert.ChangeType(0, type),
                1 => Limit("MinValue")!,
                2 => Limit("MaxValue")!,
                3 when isSigned => Convert.ChangeType(-this._input.Next(1, 100), type),
                4 or 5 when isFraction => Convert.ChangeType(this._input.NextDouble() * 100, type),
                _ => Convert.ChangeType(this._input.Next(2, 100), type),
            };
        }

        private object? Choose(PropertyInfo property, Type type, bool isElement)
        {
            if (this._known.Count == 0)
            {
                // Only objects which belong to others are created, so that no circles appear.
                return property.IsDefined(typeof(MemberOfAggregateAttribute), false) ? this.Create(type) : null;
            }

            // Classes with collections cannot clone themselves, so elements of a collection have to come from the configuration.
            var known = this.KnownObjects(type);
            var hasCollections = type.GetProperties().Any(x => ElementOf(x) is not null);
            var isKnown = known.Count > 0 && (this._input.Next(2) == 0 || (hasCollections && isElement));
            if (isKnown)
            {
                return known[this._input.Next(known.Count)];
            }

            // Types which are not found in the configuration may refer to each other in circles.
            this._depth++;
            var result = this._depth > 5 || (hasCollections && !isElement) ? this._createEmpty(type) : this.Create(type);
            this._depth--;
            return result;
        }

        private List<object> KnownObjects(Type type)
        {
            if (!this._knownByType.TryGetValue(type, out var result))
            {
                // Objects of derived types are not found when the configuration is asked for this type.
                this._knownByType[type] = result = GameConfigurationHelper.Enumerables.ContainsKey(type) ? Follow(this.Configuration, type.Name)! : [];
            }

            return result;
        }
    }
}
