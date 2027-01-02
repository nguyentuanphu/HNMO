// <copyright file="SavedLootFilterStoreTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Tests;

using HNMO.GameLogic.MuHelper;
using HNMO.Persistence;

[TestFixture]
[NonParallelizable]
public sealed class SavedLootFilterStoreTests
{
    private Guid _charId;
    private string _stateKey = null!;

    [SetUp]
    public void SetUp()
    {
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
        this._stateKey = $"test-loot-filters-{Guid.NewGuid():N}";
        HnmoPlayerStateRowStoreRegistry.RegisterBackend(this._stateKey, new InMemoryHnmoPlayerStateRowBackend());
        this._charId = Guid.NewGuid();
    }

    [TearDown]
    public void TearDown()
    {
        HnmoPlayerStateRowStoreRegistry.ResetForTests();
    }

    [Test]
    public void EnforcesMaxCountAndNameLength_AndWritesOnlyOnRealChange()
    {
        var baseFields = new SavedLootFilterFields(
            ObtainRange: 6,
            PickAllItems: false,
            PickSelectItems: true,
            PickJewel: true,
            PickAncient: true,
            PickExcellent: true,
            PickZen: true,
            PickExtraItems: false,
            ExtraItemNames: []);

        Assert.That(SavedLootFilterStore.SaveFilter(this._charId, "", baseFields, this._stateKey).Ok, Is.False);
        Assert.That(SavedLootFilterStore.SaveFilter(this._charId, new string('a', 33), baseFields, this._stateKey).ErrorCode, Is.EqualTo("invalid_filter_name"));

        var first = SavedLootFilterStore.SaveFilter(this._charId, "Jewels", baseFields, this._stateKey);
        Assert.That(first.Ok && first.Changed, Is.True);

        var sameAgain = SavedLootFilterStore.SaveFilter(this._charId, "Jewels", baseFields, this._stateKey);
        Assert.That(sameAgain.Ok, Is.True);
        Assert.That(sameAgain.Changed, Is.False);

        for (var i = 2; i <= SavedLootFilterStore.MaxFiltersPerCharacter; i++)
        {
            Assert.That(SavedLootFilterStore.SaveFilter(this._charId, $"Filter {i}", baseFields, this._stateKey).Ok, Is.True);
        }

        var overflow = SavedLootFilterStore.SaveFilter(this._charId, "Filter 11", baseFields, this._stateKey);
        Assert.That(overflow.Ok, Is.False);
        Assert.That(overflow.ErrorCode, Is.EqualTo("max_filters_reached"));

        var active = SavedLootFilterStore.SetActiveFilter(this._charId, "Jewels", this._stateKey);
        Assert.That(active.Ok && active.Changed, Is.True);
        var activeAgain = SavedLootFilterStore.SetActiveFilter(this._charId, "Jewels", this._stateKey);
        Assert.That(activeAgain.Ok && !activeAgain.Changed, Is.True);

        var deleted = SavedLootFilterStore.DeleteFilter(this._charId, "Jewels", this._stateKey);
        Assert.That(deleted.Ok && deleted.Changed, Is.True);
        Assert.That(deleted.State.ActiveFilter, Is.Empty);
        Assert.That(deleted.State.Filters, Has.Count.EqualTo(9));
    }

    [Test]
    public void ApplyLootFields_ChangesOnlyLootBytes_AndPreservesCombatAndPotions()
    {
        var original = new byte[MuHelperBlobCodec.BlobLength];
        original[2] = 0x54; // huntingRange = 4, obtainRange = 5
        original[3] = 0x22; // distanceMin
        original[5] = 0x2B; // basicSkill
        original[7] = 0x11; // activationSkill1
        original[17] = 0x33; // buffSkill0
        original[23] = 0x65; // HP potion + heal thresholds
        original[25] = 0x3F; // behavior flags
        original[26] = 0x07; // skill1 / buff flags
        original[27] = 0x61; // skill2 bit 0 + repair bit 5 + pickAll bit 6
        original[29] = 0x0F; // helper flags

        var newLoot = new SavedLootFilterFields(
            ObtainRange: 8,
            PickAllItems: false,
            PickSelectItems: true,
            PickJewel: true,
            PickAncient: false,
            PickExcellent: true,
            PickZen: false,
            PickExtraItems: true,
            ExtraItemNames: ["Chaos", "Bless"]);

        var updated = MuHelperBlobCodec.ApplyLootFields(original, newLoot);

        // Preserved non-loot fields
        Assert.That(updated[2] & 0x0F, Is.EqualTo(0x04), "huntingRange must stay unchanged");
        Assert.That(updated[3], Is.EqualTo(0x22));
        Assert.That(updated[5], Is.EqualTo(0x2B));
        Assert.That(updated[7], Is.EqualTo(0x11));
        Assert.That(updated[17], Is.EqualTo(0x33));
        Assert.That(updated[23], Is.EqualTo(0x65));
        Assert.That(updated[25], Is.EqualTo(0x3F));
        Assert.That(updated[26], Is.EqualTo(0x07));
        Assert.That(updated[27] & 0x3F, Is.EqualTo(0x21), "skill2 & repair bits must stay unchanged");
        Assert.That(updated[29], Is.EqualTo(0x0F));

        // Applied loot fields round-trip
        var readBack = MuHelperBlobCodec.ReadLootFields(updated);
        Assert.That(readBack.ContentEquals(newLoot), Is.True);
    }

    [Test]
    public void Normalize_TruncatesExtraItemNamesToMaxUtf8Bytes()
    {
        var fields = new SavedLootFilterFields(
            ObtainRange: 8,
            PickAllItems: false,
            PickSelectItems: true,
            PickJewel: true,
            PickAncient: true,
            PickExcellent: true,
            PickZen: true,
            PickExtraItems: true,
            ExtraItemNames:
            [
                new string('x', 50),
                "Ngọc Ước Nguyện Đặc Biệt",
            ]);

        var normalized = fields.Normalize();
        Assert.That(normalized.ExtraItemNames, Has.Count.EqualTo(2));
        foreach (var item in normalized.ExtraItemNames)
        {
            Assert.That(System.Text.Encoding.UTF8.GetByteCount(item), Is.LessThanOrEqualTo(SavedLootFilterStore.MaxExtraItemNameBytes));
        }

        Assert.That(normalized.ExtraItemNames[0], Is.EqualTo(new string('x', SavedLootFilterStore.MaxExtraItemNameBytes)));
    }
}
