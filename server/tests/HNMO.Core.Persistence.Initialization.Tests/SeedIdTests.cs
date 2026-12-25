// <copyright file="SeedIdTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Tests;

using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.DataModel.Entities;

/// <summary>Tests for <see cref="SeedIds"/> and the numbers of the default data.</summary>
[TestFixture]
public class SeedIdTests
{
    /// <summary>The identifiers are those of existing databases.</summary>
    [Test]
    public void IdentifiersAreFixed()
    {
        Assert.Multiple(() =>
        {
            Assert.That(SeedIds.Create<GameConfiguration>(1), Is.EqualTo(new Guid("00000001-0001-0000-0000-000000000000")));
            Assert.That(SeedIds.Create<GameClientDefinition>(75), Is.EqualTo(new Guid("00000002-004b-0000-0000-000000000000")));
            Assert.That(SeedIds.Create<GameClientDefinition>(97), Is.EqualTo(new Guid("00000002-0061-0000-0000-000000000000")));
            Assert.That(SeedIds.Create<GameClientDefinition>(4173), Is.EqualTo(new Guid("00000002-104d-0000-0000-000000000000")));
            Assert.That(SeedIds.Create<GameClientDefinition>(8269), Is.EqualTo(new Guid("00000002-204d-0000-0000-000000000000")));
            Assert.That(SeedIds.Create<ConnectServerDefinition>(6, 3), Is.EqualTo(new Guid("00000006-0006-0003-0000-000000000000")));
            Assert.That(SeedIds.Create<ConnectServerDefinition>(106, 3), Is.EqualTo(new Guid("00000006-006a-0003-0000-000000000000")));
            Assert.That(SeedIds.Create<ConnectServerDefinition>(0, 97), Is.EqualTo(new Guid("00000006-0000-0061-0000-000000000000")));
            Assert.That(SeedIds.Create<GameMapDefinition>(0), Is.EqualTo(new Guid("00000300-0000-0000-0000-000000000000")));
            Assert.That(SeedIds.Create<GameMapDefinition>(265), Is.EqualTo(new Guid("00000300-0109-0000-0000-000000000000")));
            Assert.That(SeedIds.Create<MonsterDefinition>(900), Is.EqualTo(new Guid("00000600-0384-0000-0000-000000000000")));
            Assert.That(SeedIds.Create<MonsterSpawnArea>(4000, 900), Is.EqualTo(new Guid("00000602-0fa0-0384-0000-000000000000")));
            Assert.That(SeedIds.Create<ItemOptionDefinition>((short)ItemOptionDefinitionNumbers.Luck), Is.EqualTo(new Guid("00000083-0001-0000-0000-000000000000")));
            Assert.That(SeedIds.Create<ItemDefinition>(0, 0), Is.EqualTo(new Guid("00000080-0000-0000-0000-000000000000")));
            Assert.That(SeedIds.Create<ItemDefinition>(12, 15), Is.EqualTo(new Guid("00000080-000c-000f-0000-000000000000")));
            Assert.That(SeedIds.Create<Item>(-1, 2, 255), Is.EqualTo(new Guid("00001001-ffff-0002-ff00-000000000000")));
        });
    }

    /// <summary>All 67 kinds have a number of their own.</summary>
    [Test]
    public void EachKindHasItsNumber()
    {
        Assert.That(SeedIds.KnownTypes, Has.Count.EqualTo(67));
        Assert.That(SeedIds.KnownTypes.Values, Is.Unique);
        Assert.That(SeedIds.KnownTypes[typeof(AttributeDefinition)], Is.EqualTo(0x20));
        Assert.That(SeedIds.KnownTypes[typeof(SystemConfiguration)], Is.EqualTo(0x10));
        Assert.That(SeedIds.KnownTypes[typeof(ItemStorage)], Is.EqualTo(0x1000));
    }

    /// <summary>A stored class has the identifiers of the class of the model.</summary>
    [Test]
    public void StoredClassCountsAsItsModel()
        => Assert.That(SeedIds.Create<BasicModel.GameMapDefinition>(3), Is.EqualTo(SeedIds.Create<GameMapDefinition>(3)));

    /// <summary>The second and the third number are 0 if they aren't given.</summary>
    [Test]
    public void MissingNumbersAreZero()
    {
        Assert.That(SeedIds.Create<GameMapDefinition>(3), Is.EqualTo(new Guid("00000300-0003-0000-0000-000000000000")));
        Assert.That(SeedIds.Create(typeof(GameMapDefinition), 3), Is.EqualTo(new Guid("00000300-0003-0000-0000-000000000000")));
    }

    /// <summary>Another kind of object is an error, not a random identifier.</summary>
    [Test]
    public void UnknownKindIsAnError() => Assert.That(() => SeedIds.Create<Account>(1), Throws.InvalidOperationException);

    /// <summary>Checks the number of a kind of item in one value.</summary>
    /// <param name="group">The group.</param>
    /// <param name="number">The number.</param>
    /// <param name="expected">The value.</param>
    [TestCase(0, 0, 0)]
    [TestCase(7, 511, 29183)]
    [TestCase(12, 15, -16369)]
    [TestCase(13, 37, -12251)]
    [TestCase(14, 13, -8179)]
    [TestCase(14, 14, -8178)]
    public void PackedItem(byte group, short number, short expected) => Assert.That(SeedIds.PackItem(group, number), Is.EqualTo(expected));

    /// <summary>Checks the number of a map in one value.</summary>
    /// <param name="number">The number.</param>
    /// <param name="discriminator">Tells maps with the same number apart.</param>
    /// <param name="expected">The value.</param>
    [TestCase(0, 0, 0)]
    [TestCase(9, 1, 265)]
    [TestCase(32, 7, 1824)]
    [TestCase(80, 0, 80)]
    [TestCase(81, 0, 81)]
    public void PackedMap(short number, int discriminator, short expected) => Assert.That(SeedIds.PackMap(number, discriminator), Is.EqualTo(expected));

    /// <summary>The lists of numbers are whole.</summary>
    [Test]
    public void ListsOfNumbers()
    {
        Assert.Multiple(() =>
        {
            Assert.That(Enum.GetValues<ItemGroups>().Select(x => (int)x), Is.EqualTo(Enumerable.Range(0, 16).Append(240)));
            Assert.That(Enum.GetValues<ItemOptionDefinitionNumbers>(), Has.Length.EqualTo(43).And.Unique);
            Assert.That((int)ItemOptionDefinitionNumbers.Horse, Is.EqualTo(0x82));
            Assert.That(MiniGameConstants.EnterDuration, Is.EqualTo(TimeSpan.FromMinutes(5)));
        });
    }
}
