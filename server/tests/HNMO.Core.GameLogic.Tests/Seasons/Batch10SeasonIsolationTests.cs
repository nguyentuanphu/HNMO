// <copyright file="Batch10SeasonIsolationTests.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Tests.Seasons;

using HNMO.Core.PlugIns;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Administration;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.PlayerActions.ItemConsumeActions;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Tests.Actions;
using HNMO.GameLogic.Tests.Players;
using Model = HNMO.Persistence.BasicModel;

/// <summary>Verifies feature, cap, class, map, window, crafting, and event isolation across Classic, SeasonSix, SeasonNine, and Arena.</summary>
[TestFixture]
internal sealed class Batch10SeasonIsolationTests : ActionTestBase
{
    /// <summary>Enforces effective MasterLevelMaxCap in GameMasterActions across Classic, SeasonSix, and SeasonNine.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MasterLevelCapEnforcedAcrossRealmsAsync()
    {
        // Classic has MaximumMasterLevel = 0.
        this.World.Realm = RealmKind.Classic;
        this.World.Leveling = new(LevelingRules.ForRealm(RealmKind.Classic));
        Assert.Multiple(() =>
        {
            Assert.That(this.World.Leveling.Rules.MaximumLevel, Is.EqualTo(350));
            Assert.That(this.World.Leveling.Rules.MaximumMasterLevel, Is.Zero);
        });
        var classicResult = await GameMasterActions.SetLevelAsync(this.Player, 1, master: true).ConfigureAwait(false);
        Assert.That(classicResult.Succeeded, Is.False);

        // SeasonSix uses realm leveling cap (200).
        this.World.Realm = RealmKind.SeasonSix;
        this.World.Leveling = new(LevelingRules.ForRealm(RealmKind.SeasonSix));
        var s6Fail = await GameMasterActions.SetLevelAsync(this.Player, 201, master: true).ConfigureAwait(false);
        Assert.That(s6Fail.Succeeded, Is.False);

        // SeasonNine with SeasonNineSystemsPlugIn clamps to MasterLevelMaxCap (120 < 400).
        this.World.Realm = RealmKind.SeasonNine;
        this.World.Leveling = new(new LevelingRules(400, 400, 95));
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, SeasonNineSystemsPlugIn>();
        var plugIn = new FeaturePlugInContainer(this.World.PlugInManager).GetPlugIn<SeasonNineSystemsPlugIn>()!;
        plugIn.Configuration = new() { Enabled = true, SeasonNineOnly = true, MasterLevelMaxCap = 120 };

        var s9Fail = await GameMasterActions.SetLevelAsync(this.Player, 121, master: true).ConfigureAwait(false);
        Assert.That(s9Fail.Succeeded, Is.False);
        Assert.That(SeasonNineSystemsPlugIn.GetEffectiveMasterLevelCap(this.Player, 400), Is.EqualTo(120));
    }

    /// <summary>Classic allows only 0.97d classes and maps; SelectCharacterAction disconnects disallowed class or map.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task SelectCharacterRejectsNonClassicClassAndMapAsync()
    {
        this.World.Realm = RealmKind.Classic;
        var darkLord = new Model.CharacterClass { Id = Guid.NewGuid(), Number = 16, Name = "DL", IsActive = true };
        var allowedClass = new Model.CharacterClass { Id = Guid.NewGuid(), Number = 0, Name = "DW", IsActive = true };
        var badMap = new Model.GameMapDefinition { Id = Guid.NewGuid(), Number = 31, Name = "LandOfTrials", IsActive = true };

        Assert.Multiple(() =>
        {
            Assert.That(CharacterRules.Instance.IsClassAllowed(RealmKind.Classic, allowedClass), Is.True);
            Assert.That(CharacterRules.Instance.IsClassAllowed(RealmKind.Classic, darkLord), Is.False);
            Assert.That(CharacterRules.Instance.IsClassAllowed(RealmKind.SeasonSix, darkLord), Is.True);
            Assert.That(CharacterRules.Instance.IsClassAllowed(RealmKind.SeasonNine, darkLord), Is.True);
            Assert.That(CharacterRules.Instance.IsClassAllowed(RealmKind.Arena, darkLord), Is.True);
            Assert.That(CharacterRules.Instance.IsMapAllowed(RealmKind.Classic, badMap), Is.False);
        });

        // Disallowed class on Classic triggers disconnect during SelectCharacterAsync.
        var (player1, _) = await this.World.LogInAsync().ConfigureAwait(false);
        await using (player1.ConfigureAwait(false))
        {
            var c1 = this.World.Character();
            c1.Name = "BadClass";
            c1.CharacterClass = darkLord;
            player1.Account!.Characters.Add(c1);
            await new SelectCharacterAction().SelectCharacterAsync(player1, "BadClass").ConfigureAwait(false);
            Assert.That(player1.PlayerState.CurrentState, Is.EqualTo(PlayerState.Disconnected).Or.EqualTo(PlayerState.Finished));
        }

        // Disallowed map on Classic triggers disconnect during SelectCharacterAsync.
        var (player2, _) = await this.World.LogInAsync().ConfigureAwait(false);
        await using (player2.ConfigureAwait(false))
        {
            var c2 = this.World.Character();
            c2.Name = "BadMap";
            c2.CharacterClass = allowedClass;
            c2.CurrentMap = badMap;
            player2.Account!.Characters.Add(c2);
            await new SelectCharacterAction().SelectCharacterAsync(player2, "BadMap").ConfigureAwait(false);
            Assert.That(player2.PlayerState.CurrentState, Is.EqualTo(PlayerState.Disconnected).Or.EqualTo(PlayerState.Finished));
        }
    }

    /// <summary>PlayerRestrictions blocks S6/S9-only NPC windows and post-0.97d Chaos mixes in Classic while allowing them in other realms.</summary>
    /// <param name="realm">The realm to check.</param>
    /// <param name="expectedS6Allowed">Whether S6/S9 windows and mixes are allowed.</param>
    [TestCase(RealmKind.Classic, false)]
    [TestCase(RealmKind.SeasonSix, true)]
    [TestCase(RealmKind.SeasonNine, true)]
    [TestCase(RealmKind.Arena, true)]
    public void WindowsAndCraftingIsolationByRealm(RealmKind realm, bool expectedS6Allowed)
    {
        var restrictions = PlayerRestrictions.Instance;
        NpcWindow[] s6Windows =
        [
            NpcWindow.ElphisRefinery,
            NpcWindow.SeedMaster,
            NpcWindow.SeedResearcher,
            NpcWindow.Lahap,
            NpcWindow.IllusionTemple,
            NpcWindow.LugardDoppelgangerEntry,
            NpcWindow.JerintGaionEvententry,
            NpcWindow.CastleSeniorNPC,
        ];
        foreach (var window in s6Windows)
        {
            Assert.That(restrictions.IsWindowAllowed(realm, window), Is.EqualTo(expectedS6Allowed), $"{realm}: {window}");
        }

        Assert.Multiple(() =>
        {
            Assert.That(restrictions.IsWindowAllowed(realm, NpcWindow.VaultStorage), Is.True);
            Assert.That(restrictions.IsWindowAllowed(realm, NpcWindow.ChaosMachine), Is.True);
            Assert.That(restrictions.IsCraftingAllowed(realm, new Model.ItemCrafting { Number = 1 }), Is.True);
            Assert.That(restrictions.IsCraftingAllowed(realm, new Model.ItemCrafting { Number = 11 }), Is.True);
            Assert.That(restrictions.IsCraftingAllowed(realm, new Model.ItemCrafting { Number = 42 }), Is.EqualTo(expectedS6Allowed));
        });
    }

    /// <summary>Pentagram slot and Season 9 systems are restricted to SeasonNine only across all 4 realms.</summary>
    /// <param name="realm">The realm to check.</param>
    /// <param name="expectedS9Active">Whether Season 9 systems are allowed.</param>
    [TestCase(RealmKind.Classic, false)]
    [TestCase(RealmKind.SeasonSix, false)]
    [TestCase(RealmKind.SeasonNine, true)]
    [TestCase(RealmKind.Arena, false)]
    public void PentagramAndMuunIsolatedToSeasonNine(RealmKind realm, bool expectedS9Active)
    {
        this.World.Realm = realm;
        this.World.PlugInManager.RegisterPlugIn<IFeaturePlugIn, SeasonNineSystemsPlugIn>();
        var plugIn = new FeaturePlugInContainer(this.World.PlugInManager).GetPlugIn<SeasonNineSystemsPlugIn>()!;
        plugIn.Configuration = new() { Enabled = true, SeasonNineOnly = true, MuunEnabled = true, PentagramEnabled = true };

        Assert.Multiple(() =>
        {
            Assert.That(PentagramSlotRules.Accepts(realm, 12, 200), Is.EqualTo(expectedS9Active));
            Assert.That(PentagramSlotRules.Accepts(realm, 12, 214), Is.EqualTo(expectedS9Active));
            Assert.That(PentagramSlotRules.Accepts(realm, 12, 199), Is.False);
            Assert.That(plugIn.IsActiveFor(this.Player), Is.EqualTo(expectedS9Active));
            Assert.That(plugIn.Muuns.IsEnabledFor(this.Player), Is.EqualTo(expectedS9Active));
        });
    }

    /// <summary>Classic blocks learning master skills from scrolls/orbs and blocks Jewel of Harmony upgrades.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task ClassicBlocksMasterSkillScrollAndHarmonyUpgradeAsync()
    {
        this.World.Realm = RealmKind.Classic;

        var masterSkill = new Model.Skill
        {
            Id = Guid.NewGuid(),
            Number = 300,
            Name = "MasterSkill",
            MasterDefinition = new Model.MasterSkillDefinition { Id = Guid.NewGuid(), Rank = 1, Root = new Model.MasterSkillRoot { Id = Guid.NewGuid() } },
        };
        var scrollDef = this.Kind();
        scrollDef.Group = 15;
        scrollDef.Number = 50;
        scrollDef.Skill = masterSkill;
        var scroll = await this.AddAsync(12, scrollDef).ConfigureAwait(false);
        var learnHandler = new LearnablesConsumeHandlerPlugIn();
        Assert.That(await learnHandler.ConsumeItemAsync(this.Player, scroll, null, FruitUsage.Undefined).ConfigureAwait(false), Is.False);

        var harmonyDef = this.Kind();
        harmonyDef.Group = 14;
        harmonyDef.Number = 42;
        var jewel = await this.AddAsync(13, harmonyDef).ConfigureAwait(false);
        var target = await this.AddAsync(14, this.Kind(0)).ConfigureAwait(false);
        target.Definition!.PossibleItemOptions.Add(new Model.ItemOptionDefinition { Id = Guid.NewGuid(), PossibleOptions = { new Model.IncreasableItemOption { Id = Guid.NewGuid(), OptionType = ItemOptionTypes.HarmonyOption } } });
        var harmonyHandler = new HarmonyJewelConsumeHandlerPlugIn();
        Assert.That(await harmonyHandler.ConsumeItemAsync(this.Player, jewel, target, FruitUsage.Undefined).ConfigureAwait(false), Is.False);
    }

    /// <summary>MiniGameRules allows only BC 1-6 and DS 1-4 on Classic; Arena refuses non-craft restricted actions.</summary>
    /// <returns>The task.</returns>
    [Test]
    public async Task MiniGamesOnClassicAndRestrictedActionsOnArenaAsync()
    {
        Assert.Multiple(() =>
        {
            Assert.That(MiniGameRules.Instance.IsMiniGameAllowed(RealmKind.Classic, new Model.MiniGameDefinition { Type = MiniGameType.BloodCastle, GameLevel = 6 }), Is.True);
            Assert.That(MiniGameRules.Instance.IsMiniGameAllowed(RealmKind.Classic, new Model.MiniGameDefinition { Type = MiniGameType.BloodCastle, GameLevel = 7 }), Is.False);
            Assert.That(MiniGameRules.Instance.IsMiniGameAllowed(RealmKind.Classic, new Model.MiniGameDefinition { Type = MiniGameType.DevilSquare, GameLevel = 4 }), Is.True);
            Assert.That(MiniGameRules.Instance.IsMiniGameAllowed(RealmKind.Classic, new Model.MiniGameDefinition { Type = MiniGameType.DevilSquare, GameLevel = 5 }), Is.False);
            Assert.That(MiniGameRules.Instance.IsMiniGameAllowed(RealmKind.Classic, new Model.MiniGameDefinition { Type = MiniGameType.ChaosCastle, GameLevel = 1 }), Is.False);
            Assert.That(MiniGameRules.Instance.IsMiniGameAllowed(RealmKind.Classic, new Model.MiniGameDefinition { Type = MiniGameType.IllusionTemple, GameLevel = 1 }), Is.False);
            Assert.That(MiniGameRules.Instance.IsMiniGameAllowed(RealmKind.Classic, new Model.MiniGameDefinition { Type = MiniGameType.Doppelganger, GameLevel = 1 }), Is.False);
            Assert.That(MiniGameRules.Instance.IsMiniGameAllowed(RealmKind.Classic, new Model.MiniGameDefinition { Type = MiniGameType.ImperialGuardian, GameLevel = 1 }), Is.False);
            Assert.That(MiniGameRules.Instance.IsMiniGameAllowed(RealmKind.SeasonSix, new Model.MiniGameDefinition { Type = MiniGameType.ChaosCastle, GameLevel = 1 }), Is.True);
        });

        this.World.Realm = RealmKind.Arena;
        foreach (var action in new[] { RestrictedAction.CashShop, RestrictedAction.Command, RestrictedAction.Drop, RestrictedAction.PickUp, RestrictedAction.Store, RestrictedAction.Trade, RestrictedAction.Vault, RestrictedAction.Warp })
        {
            Assert.That(await PlayerRestrictions.Instance.RefuseInRealmAsync(this.Player, action).ConfigureAwait(false), Is.True, action.ToString());
        }

        Assert.That(await PlayerRestrictions.Instance.RefuseInRealmAsync(this.Player, RestrictedAction.Craft).ConfigureAwait(false), Is.False);
    }
}
