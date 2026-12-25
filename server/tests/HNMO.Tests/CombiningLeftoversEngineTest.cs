// <copyright file="CombiningLeftoversEngineTest.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Tests;

using System.IO;
using HNMO.GameLogic.PlugIns.CombiningLeftovers;
using HNMO.GameLogic.PlugIns.GiftCodes;

/// <summary>
/// Unit tests for <see cref="CombiningLeftoversEngine"/> and <see cref="CombiningLeftoversStore"/>.
/// </summary>
[TestFixture]
public class CombiningLeftoversEngineTest
{
    private string _tempDir = string.Empty;

    /// <summary>Creates temp directory.</summary>
    [SetUp]
    public void SetUp()
    {
        this._tempDir = Path.Combine(Path.GetTempPath(), $"hnmo-lo-{Guid.NewGuid():N}");
        Directory.CreateDirectory(this._tempDir);
    }

    /// <summary>Deletes temp directory.</summary>
    [TearDown]
    public void TearDown()
    {
        if (Directory.Exists(this._tempDir))
        {
            Directory.Delete(this._tempDir, recursive: true);
        }
    }

    /// <summary>Combine selects exact unlocked bag slots, checks Zen and season box cap, and respects locked items.</summary>
    [Test]
    public void PlanCombineRespectsSeasonCapZenLocksAndIngredients()
    {
        var cfg = new CombiningLeftoversConfiguration { MaxBoxLevel = 5 };
        var store = CombiningLeftoversStore.Open(Path.Combine(this._tempDir, "state.json"));
        var engine = new CombiningLeftoversEngine(cfg, store, enabled: true);

        var bag = new List<BagItemDescriptor>
        {
            new(12, 14, 11, 9, Locked: true),  // locked Box+2 ignored
            new(13, 14, 11, 9, Locked: false), // unlocked Box+2
            new(14, 14, 11, 9, Locked: false), // unlocked Box+2
            new(15, 14, 16, 0, Locked: false), // JoL
            new(16, 14, 22, 0, Locked: false), // JoC
        };

        Assert.That(engine.PlanCombine("box-2-to-3", bag, 2_000_000, seasonCapOverride: 2, out _), Is.EqualTo(LeftoversCheckResult.BlockedBySeasonStage));
        Assert.That(engine.PlanCombine("box-2-to-3", bag, 500_000, seasonCapOverride: 3, out _), Is.EqualTo(LeftoversCheckResult.NotEnoughZen));

        var ok = engine.PlanCombine("box-2-to-3", bag, 2_000_000, seasonCapOverride: 3, out var picked);
        Assert.That(ok, Is.EqualTo(LeftoversCheckResult.Ok));
        Assert.That(picked, Is.EquivalentTo(new byte[] { 13, 14, 15, 16 }));

        // Removing one unlocked Box+2 fails even though locked slot 12 has Box+2.
        bag.RemoveAt(1);
        Assert.That(engine.PlanCombine("box-2-to-3", bag, 2_000_000, seasonCapOverride: 3, out _), Is.EqualTo(LeftoversCheckResult.MissingIngredients));
    }

    /// <summary>The desktop window's tests read this answer: a recipe which works, locked and incomplete ones, two offers.</summary>
    /// <returns>Async task.</returns>
    [Test]
    public async Task TheDesktopGameReadsThisAnswer()
    {
        var configuration = new CombiningLeftoversConfiguration { MaxBoxLevel = 4 };
        configuration.ExchangeOffers.RemoveRange(2, configuration.ExchangeOffers.Count - 2);
        var engine = new CombiningLeftoversEngine(configuration, CombiningLeftoversStore.Open(Path.Combine(this._tempDir, "state.json")), enabled: true);
        var player = await PlayerTestHelper.CreatePlayerAsync().ConfigureAwait(false);
        player.Account = new HNMO.Persistence.BasicModel.Account { LoginName = "alice", VaultPassword = string.Empty };
        player.Money = 2_000_000;
        var offer = configuration.ExchangeOffers[0];
        List<BagItemDescriptor> bag =
        [
            new(13, 14, 11, 9), new(14, 14, 11, 9), new(15, 14, 16, 0), new(16, 14, 22, 0),
            new(17, offer.InputGroup, offer.InputNumber, (byte)Math.Max(0, offer.InputLevel), false, offer.InputCount),
        ];
        DesktopAnswerFiles.Check("leftovers", CombiningLeftoversStateWriter.WriteForPlayer(engine, player, bag, 3, ("ok", "Combined.", "Đã ghép.")));
    }

    /// <summary>Exchange selects surplus items and owed reward queue round-trips cleanly.</summary>
    [Test]
    public void PlanExchangeAndOwedRoundTrip()
    {
        var cfg = new CombiningLeftoversConfiguration();
        var store = CombiningLeftoversStore.Open(Path.Combine(this._tempDir, "state.json"));
        var engine = new CombiningLeftoversEngine(cfg, store, enabled: true);

        var bag = new List<BagItemDescriptor>
        {
            new(12, 14, 21, 0),
            new(13, 14, 21, 0),
            new(14, 14, 21, 0),
            new(15, 14, 21, 0),
            new(16, 14, 21, 0),
        };

        Assert.That(engine.PlanExchange("ex-rena", bag, out var slots), Is.EqualTo(LeftoversCheckResult.Ok));
        Assert.That(slots, Has.Count.EqualTo(5));

        store.AddOwed("char-1", new GiftCodeOwedReward { Reference = "r1", Zen = 100 });
        var taken = store.TakeOwed("char-1");
        Assert.That(taken, Has.Count.EqualTo(1));
        Assert.That(store.TakeOwed("char-1"), Is.Empty);
    }

    /// <summary>The effective cap is the Admin cap lowered by a positive Season cap; a cap derived into the Leftovers state file is ignored.</summary>
    [Test]
    public void EffectiveCapIsAdminCapLoweredBySeasonCapAndIgnoresDerivedStateValues()
    {
        var path = Path.Combine(this._tempDir, "state.json");

        // An old state file with a derived MaxBoxLevel in the Season Plan section must not lower anything.
        File.WriteAllText(path, "{\"seasonPlan\":{\"MaxBoxLevel\":1},\"combiningLeftovers\":{\"MaxBoxLevel\":1}}");
        var store = CombiningLeftoversStore.Open(path);
        CombiningLeftoversEngine Engine(int admin) => new(new CombiningLeftoversConfiguration { MaxBoxLevel = admin, FileName = path }, store, enabled: true);

        Assert.Multiple(() =>
        {
            Assert.That(Engine(5).EffectiveMaxBoxLevel(null), Is.EqualTo(5), "Season Plan off: Admin cap");
            Assert.That(Engine(5).EffectiveMaxBoxLevel(0), Is.EqualTo(5), "no stage cap: Admin cap");
            Assert.That(Engine(5).EffectiveMaxBoxLevel(2), Is.EqualTo(2), "Admin +5, stage +2");
            Assert.That(Engine(2).EffectiveMaxBoxLevel(5), Is.EqualTo(2), "Admin +2, stage +5");
            Assert.That(Engine(0).EffectiveMaxBoxLevel(null), Is.EqualTo(1), "Admin cap is at least 1");
            Assert.That(Engine(0).EffectiveMaxBoxLevel(4), Is.EqualTo(1));
        });
    }

    /// <summary>Admin +5 with stage +2: +1->+2 combines, +2->+3 is blocked; Admin 5 -> 2 -> 5 with stage +4 follows the lower cap and names the Admin cap first.</summary>
    [Test]
    public void StageCapAndAdminCapBlockRecipesAndTheAdminCapIsNamedFirst()
    {
        var path = Path.Combine(this._tempDir, "state.json");
        var store = CombiningLeftoversStore.Open(path);
        var cfg = new CombiningLeftoversConfiguration { MaxBoxLevel = 5, FileName = path };
        var engine = new CombiningLeftoversEngine(cfg, store, enabled: true);
        var bag = new List<BagItemDescriptor>
        {
            new(12, 14, 11, 8), new(13, 14, 11, 8), new(14, 14, 11, 9), new(15, 14, 11, 9),
            new(16, 14, 16, 0, Quantity: 4), new(17, 14, 22, 0, Quantity: 4),
        };

        Assert.That(engine.PlanCombine("box-1-to-2", bag, 5_000_000, 2, out _), Is.EqualTo(LeftoversCheckResult.Ok));
        Assert.That(engine.PlanCombine("box-2-to-3", bag, 5_000_000, 2, out var none), Is.EqualTo(LeftoversCheckResult.BlockedBySeasonStage));
        Assert.That(none, Is.Empty);

        // Stage +3 opens live: the same engine now allows +2->+3.
        Assert.That(engine.PlanCombine("box-2-to-3", bag, 5_000_000, 3, out _), Is.EqualTo(LeftoversCheckResult.Ok));

        // Admin +5 -> +2 with stage +4: the Admin cap blocks +2->+3 and is named first even where the stage cap would block too.
        cfg.MaxBoxLevel = 2;
        Assert.That(engine.EffectiveMaxBoxLevel(4), Is.EqualTo(2));
        Assert.That(engine.PlanCombine("box-2-to-3", bag, 5_000_000, 4, out _), Is.EqualTo(LeftoversCheckResult.BlockedByAdminCap));
        Assert.That(engine.PlanCombine("box-2-to-3", bag, 5_000_000, 1, out _), Is.EqualTo(LeftoversCheckResult.BlockedByAdminCap));
        Assert.That(engine.PlanCombine("box-1-to-2", bag, 5_000_000, 4, out _), Is.EqualTo(LeftoversCheckResult.Ok));

        // Admin +2 -> +5: +2->+3 works again with stage +4.
        cfg.MaxBoxLevel = 5;
        Assert.That(engine.PlanCombine("box-2-to-3", bag, 5_000_000, 4, out _), Is.EqualTo(LeftoversCheckResult.Ok));

        // A custom recipe without a required stage level (0) is never blocked by a cap.
        cfg.Recipes.Add(new LeftoverRecipe { Id = "free", Enabled = true, RequiredStageBoxLevel = 0, ZenCost = 0, Inputs = [new LeftoverIngredient { Group = 14, Number = 16, ExactLevel = -1, Count = 1 }] });
        cfg.MaxBoxLevel = 1;
        Assert.That(engine.PlanCombine("free", bag, 0, 1, out _), Is.EqualTo(LeftoversCheckResult.Ok));
    }

    /// <summary>The F10 / website payload tells each recipe's lock reason: recipe disabled, Admin cap, Season cap, Zen or materials.</summary>
    [Test]
    public void PayloadNamesWhyEachRecipeIsLocked()
    {
        var path = Path.Combine(this._tempDir, "state.json");
        var cfg = new CombiningLeftoversConfiguration { MaxBoxLevel = 3, FileName = path };
        cfg.Recipes.First(r => r.Id == "box-3-to-4").Enabled = false;
        var engine = new CombiningLeftoversEngine(cfg, CombiningLeftoversStore.Open(path), enabled: true);

        using var doc = System.Text.Json.JsonDocument.Parse(CombiningLeftoversStateWriter.WritePublic(engine, seasonCapOverride: 2));
        var root = doc.RootElement;
        string Reason(string id) => root.GetProperty("recipes").EnumerateArray().First(r => r.GetProperty("id").GetString() == id).GetProperty("lockReason").GetString()!;
        Assert.Multiple(() =>
        {
            Assert.That(root.GetProperty("effectiveMaxBoxLevel").GetInt32(), Is.EqualTo(2));
            Assert.That(root.GetProperty("configuredMaxBoxLevel").GetInt32(), Is.EqualTo(3));
            Assert.That(root.GetProperty("seasonMaxBoxLevel").GetInt32(), Is.EqualTo(2));
            Assert.That(Reason("box-1-to-2"), Is.Empty);
            Assert.That(Reason("box-2-to-3"), Is.EqualTo("seasonCap"));
            Assert.That(Reason("box-3-to-4"), Is.EqualTo("recipeDisabled"));
            Assert.That(Reason("box-4-to-5"), Is.EqualTo("adminCap"));
        });
    }
}
