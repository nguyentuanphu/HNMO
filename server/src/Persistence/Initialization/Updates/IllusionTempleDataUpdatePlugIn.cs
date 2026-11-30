// <copyright file="IllusionTempleDataUpdatePlugIn.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Initialization.Updates;

using System.Runtime.InteropServices;
using HNMO.AttributeSystem;
using HNMO.DataModel.Attributes;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Configuration.Items;
using HNMO.GameLogic.Attributes;
using HNMO.Interfaces;
using HNMO.Persistence.Initialization.Properties;
using HNMO.Persistence.Initialization.VersionSeasonSix.Events;
using HNMO.PlugIns;

/// <summary>
/// The illusion temple update plugin. Brings an existing database up to date with everything the event
/// needs, without requiring a full reinstall: the mini game definitions, the statue/guardian/relic-box
/// spawns and the roaming arena monsters on the six temple maps, the sacred relic and ticket items, the
/// two special-skill magic effects, and a couple of fields on already-existing rows that a plain data
/// migration (EF migration) can add as a column but not populate with the right value.
/// </summary>
[PlugIn]
[Display(Name = PlugInName, Description = PlugInDescription)]
[Guid("032FECC5-932E-4161-A50A-DF7D07AF3866")]
public class IllusionTempleDataUpdatePlugIn : UpdatePlugInBase, IUpdatePreflight
{
    /// <summary>
    /// The plug in name.
    /// </summary>
    internal const string PlugInName = "Illusion Temple Data";

    /// <summary>
    /// The plug in description.
    /// </summary>
    internal const string PlugInDescription = "This update creates the configuration data for the illusion temple event and assigns the event dialog to the Mirage NPC.";

    /// <summary>
    /// The number of the Mirage NPC, which opens the illusion temple dialog.
    /// </summary>
    private const short MirageNpcNumber = 385;

    /// <summary>
    /// The number of the Stone Statue NPC, which holds the sacred relic during a match.
    /// </summary>
    private const short StoneStatueNumber = 380;

    /// <summary>
    /// The number of the MU Allies General NPC (decorative team guardian).
    /// </summary>
    private const short AllianceGuardianNumber = 381;

    /// <summary>
    /// The number of the Illusion Elder NPC (decorative team guardian).
    /// </summary>
    private const short IllusionGuardianNumber = 382;

    /// <summary>
    /// The number of the Alliance Item Storage NPC, to which the allied forces carry the relic to score.
    /// </summary>
    private const short AllianceItemStorageNumber = 383;

    /// <summary>
    /// The number of the Illusion Item Storage NPC, to which the illusion forces carry the relic to score.
    /// </summary>
    private const short IllusionItemStorageNumber = 384;

    /// <summary>
    /// The lowest NPC number of the obsolete "Cursed Statue" / "Captured Stone Statue" spawns, which
    /// this update removes from the temple maps.
    /// </summary>
    private const short ObsoleteStatueRangeStart = 658;

    /// <summary>
    /// The highest NPC number of the obsolete "Cursed Statue" / "Captured Stone Statue" spawns.
    /// </summary>
    private const short ObsoleteStatueRangeEnd = 668;

    /// <summary>
    /// The lowest NPC number of the roaming "Illusion Sorc. Spirit" arena monsters, across all temples.
    /// </summary>
    private const short ArenaMonsterRangeStart = 386;

    /// <summary>
    /// The highest NPC number of the roaming "Illusion Sorc. Spirit" arena monsters, across all temples.
    /// </summary>
    private const short ArenaMonsterRangeEnd = 399;

    /// <summary>
    /// The default minimum player count for an illusion temple match, if the definition doesn't already
    /// have one configured through the admin panel.
    /// </summary>
    private const int DefaultMinimumPlayerCount = 2;

    /// <summary>
    /// The map numbers of the six illusion temples, and the arena monster NPC number range (base id and
    /// how many ids to cycle through) which each of them roams with - temple 6 has none.
    /// </summary>
    private static readonly (byte MapNumber, short ArenaMonsterBase, int ArenaMonsterCycleLength)[] Temples =
    {
        (45, 386, 3),
        (46, 389, 3),
        (47, 392, 3),
        (48, 395, 3),
        (49, 398, 2),
        (50, 0, 0),
    };

    /// <summary>
    /// The pool of statue spawn positions, shared by all six illusion temples. Only one of them is
    /// active at a time, randomly picked by the game logic.
    /// </summary>
    private static readonly (byte X, byte Y)[] StatuePositions =
    {
        (207, 047),
        (134, 121),
    };

    /// <summary>
    /// The positions of the decorative team guardians, shared by all six illusion temples.
    /// </summary>
    private static readonly (byte X, byte Y) AllianceGuardianPosition = (139, 046);

    private static readonly (byte X, byte Y) IllusionGuardianPosition = (194, 123);

    /// <summary>
    /// The position of the Alliance Item Storage, close to the allied forces' own spawn area.
    /// </summary>
    private static readonly (byte X, byte Y) AllianceBoxPosition = (141, 059);

    /// <summary>
    /// The position of the Illusion Item Storage, close to the illusion forces' own spawn area.
    /// </summary>
    private static readonly (byte X, byte Y) IllusionBoxPosition = (194, 113);

    /// <summary>
    /// The 32 roaming arena monster spawn positions, shared by all temples that have them - the NPC
    /// number at each position cycles through the temple's arena monster range.
    /// </summary>
    private static readonly (byte X, byte Y)[] ArenaMonsterPositions =
    {
        (131, 93), (131, 89), (131, 85),
        (168, 123), (164, 123), (160, 123),
        (169, 48), (169, 52), (169, 56),
        (206, 85), (206, 81), (206, 77),
        (158, 85), (168, 94), (169, 75),
        (179, 85), (157, 66), (162, 66),
        (150, 78), (150, 73), (176, 103),
        (181, 103), (187, 98), (187, 92),
        (197, 57), (141, 113), (193, 61),
        (145, 109), (189, 65), (149, 105),
        (167, 87), (171, 83),
    };

    /// <summary>
    /// The stats of the 14 "Illusion Sorc. Spirit" arena monster variants (386 to 399), one per temple
    /// level (temples 1 to 4 have three variants each, temple 5 has two, temple 6 has none).
    /// </summary>
    private static readonly (short Number, int Level, int Hp, int MinDmg, int MaxDmg, int Defense, int AttackRate, int DefenseRate, byte AttackRange, short ViewRange, int MoveDelayMs, int AttackDelayMs)[] ArenaMonsterStats =
    {
        (386, 65, 7150, 195, 245, 150, 340, 98, 4, 4, 800, 1600),
        (387, 65, 7150, 215, 265, 170, 380, 110, 4, 4, 800, 1600),
        (388, 67, 7370, 235, 285, 190, 440, 130, 1, 6, 1600, 2000),
        (389, 70, 8680, 280, 330, 210, 500, 150, 4, 4, 800, 1600),
        (390, 70, 8680, 300, 350, 230, 560, 170, 4, 4, 800, 1600),
        (391, 72, 8928, 320, 370, 250, 640, 200, 1, 6, 1600, 2000),
        (392, 75, 15000, 375, 395, 280, 460, 150, 4, 4, 800, 1600),
        (393, 75, 15000, 395, 415, 300, 520, 160, 4, 4, 800, 1600),
        (394, 77, 15400, 415, 435, 320, 580, 195, 1, 6, 1600, 2000),
        (395, 80, 19200, 480, 500, 360, 660, 230, 4, 4, 800, 1600),
        (396, 80, 19200, 500, 520, 380, 720, 260, 4, 4, 800, 1600),
        (397, 82, 19680, 520, 540, 400, 840, 280, 1, 6, 1600, 2000),
        (398, 85, 25500, 595, 615, 450, 760, 275, 4, 4, 800, 1600),
        (399, 85, 25500, 615, 635, 470, 820, 303, 4, 4, 800, 1600),
    };

    /// <inheritdoc />
    public override string DataInitializationKey => VersionSeasonSix.DataInitialization.Id;

    /// <inheritdoc />
    public override string Name => PlugInName;

    /// <inheritdoc />
    public override string Description => PlugInDescription;

    /// <inheritdoc />
    public override bool IsMandatory => true;

    /// <inheritdoc />
    public override int Version => 4;

    /// <inheritdoc />
    public override DateTime CreatedAt => new(2026, 07, 29, 20, 0, 0, DateTimeKind.Utc);

    /// <inheritdoc />
    public override DateTime UpdatedAt => new(2026, 11, 29, 8, 0, 0, DateTimeKind.Utc);

    /// <summary>
    /// Gets or sets a value indicating whether items which the server moves to a free slot by itself (because the
    /// Scroll of Blood is bigger than the old ticket) are no reason to stop the move. Off unless the host sets
    /// <c>HNMO_ILLUSION_TICKET_ALLOW_RELOCATION=1</c>; items without any free place always stop it.
    /// </summary>
    internal bool AllowRelocation { get; set; } = Environment.GetEnvironmentVariable("HNMO_ILLUSION_TICKET_ALLOW_RELOCATION") == "1";

    /// <summary>
    /// Gets the report of the last run: what was found, kept as it is, or moved.
    /// </summary>
    internal string LastReport { get; private set; } = string.Empty;

    private TicketRolesAnalysis? _preflightAnalysis;

    /// <summary>
    /// Looks at the players' data with a player context (see <see cref="IUpdatePreflight"/>); <see cref="ApplyAsync(IContext, GameConfiguration, int?)"/>
    /// uses the result, but looks at the definitions again (those are in the same context as its changes).
    /// </summary>
    /// <param name="contextProvider">The context provider.</param>
    /// <param name="gameConfiguration">The game configuration.</param>
    /// <returns>The task.</returns>
    public async ValueTask PreflightAsync(IPersistenceContextProvider contextProvider, GameConfiguration gameConfiguration)
    {
        using var playerContext = contextProvider.CreateNewPlayerContext(gameConfiguration);
        var analysis = await this.AnalyzeAsync(playerContext, gameConfiguration).ConfigureAwait(false);
        this._preflightAnalysis = analysis.IsBlocked ? null : analysis;
        this.LastReport = analysis.BuildReport();
        this.ThrowIfBlocked(analysis);
    }

    /// <inheritdoc />
    protected override async ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration, int? installedVersion)
    {
        // Looks first and only reads: if the data is not in a state which can be moved safely, the update stops here, before
        // anything is changed, so nothing is saved and the version marker is not written (it stays pending).
        // The grids were looked at by the preflight, if the update service made one; else (the in-memory persistence) here.
        var analysis = this._preflightAnalysis ?? await this.AnalyzeAsync(context, gameConfiguration).ConfigureAwait(false);
        this._preflightAnalysis = null;
        this.LastReport = analysis.BuildReport();
        this.ThrowIfBlocked(analysis);

        // Replaying version one's content changes could overwrite owner-customized spawns or safezones.
        if (installedVersion is null or < 1)
        {
            await this.ApplyAsync(context, gameConfiguration).ConfigureAwait(false);
        }

        // Two separate steps, both safe to repeat: the definitions (only in the old roles), then the temple bindings
        // (in any state, so a database which already has the new roles but wrong bindings is repaired, too).
        if (analysis.State == TicketRoleState.LegacySwapped)
        {
            MoveTicketRoles(gameConfiguration, analysis);
            MoveDisplacedShopItems(gameConfiguration, analysis);
        }

        this.RepairTicketBindings(gameConfiguration, analysis);
        this.LastReport = analysis.BuildReport();
    }

    private void ThrowIfBlocked(TicketRolesAnalysis analysis)
    {
        if (analysis.IsBlocked)
        {
            throw new ConfigurationUpdateBlockedException(
                PlugInName,
                analysis.BuildReport() + Environment.NewLine + IllusionTempleTicketRoles.DescribeConflictPolicy(analysis, this.AllowRelocation));
        }
    }

    private async ValueTask<TicketRolesAnalysis> AnalyzeAsync(IContext context, GameConfiguration gameConfiguration)
    {
        var analysis = new TicketRolesAnalysis();
        IllusionTempleTicketRoles.Classify(gameConfiguration, analysis);
        if (analysis.IsBlocked)
        {
            return analysis;
        }

        if (analysis.State == TicketRoleState.LegacySwapped)
        {
            await IllusionTempleTicketRoles.CheckGridsAsync(context, gameConfiguration, analysis, this.AllowRelocation).ConfigureAwait(false);
        }

        return analysis;
    }

    /// <inheritdoc />
#pragma warning disable CS1998
    protected override async ValueTask ApplyAsync(IContext context, GameConfiguration gameConfiguration)
#pragma warning restore CS1998
    {
        this.AddRelicItem(context, gameConfiguration);
        this.AddArenaMonsterDefinitions(context, gameConfiguration);
        this.AddMapSpawns(context, gameConfiguration);
        this.FixSafezoneMaps(gameConfiguration);

        if (gameConfiguration.MiniGameDefinitions.All(def => def.Type != MiniGameType.IllusionTemple))
        {
            var initializer = new IllusionTempleInitializer(context, gameConfiguration);
            initializer.Initialize();
        }
        else
        {
            foreach (var definition in gameConfiguration.MiniGameDefinitions.Where(def => def.Type == MiniGameType.IllusionTemple && def.MinimumPlayerCount <= 0))
            {
                definition.MinimumPlayerCount = DefaultMinimumPlayerCount;
            }
        }

        // After the initializer: it creates the magic effects along with the definitions, so running
        // this first would add a second copy of each on a database which has neither yet.
        this.AddSpecialSkillEffects(context, gameConfiguration);

        if (gameConfiguration.Monsters.FirstOrDefault(monster => monster.Number == MirageNpcNumber) is { } mirage)
        {
            mirage.NpcWindow = NpcWindow.IllusionTemple;
        }
    }

    /// <summary>
    /// Brings the two Illusion Temple items in line with the client: 13-50 is the "Illusion Sorcerer Covenant" (1x2, the
    /// drop which is combined with an Old Scroll) and 13-51 is the "Scroll of Blood" (2x2, the ticket which is the result
    /// of the combination and opens the temple). Earlier versions had the two roles the other way round (the 1x2 Covenant
    /// was the ticket and had number 51, the 2x2 Scroll of Blood was the ingredient and had number 50).
    /// The item numbers are not touched: every item a player owns, every stored item snapshot and every configured reward
    /// keeps the number the client already knows. Instead the two definitions swap what they are (name, size, drops), so
    /// each owned item keeps its level and its function: an old ticket becomes a Scroll of Blood of the same level, an
    /// old ingredient becomes a Covenant of the same level.
    /// It is only called after the analysis found the old roles and that every grid has room for the bigger item.
    /// </summary>
    private static void MoveTicketRoles(GameConfiguration gameConfiguration, TicketRolesAnalysis analysis)
    {
        // "covenant" (number 51) is the old ticket, "scrollOfBlood" (number 50) the old ingredient: swap what they are.
        var oldTicket = analysis.Covenant!;
        var oldIngredient = analysis.ScrollOfBlood!;
        (oldTicket.Width, oldIngredient.Width) = (oldIngredient.Width, oldTicket.Width);
        (oldTicket.Height, oldIngredient.Height) = (oldIngredient.Height, oldTicket.Height);
        (oldTicket.DropsFromMonsters, oldIngredient.DropsFromMonsters) = (oldIngredient.DropsFromMonsters, oldTicket.DropsFromMonsters);
        (oldTicket.DropLevel, oldIngredient.DropLevel) = (oldIngredient.DropLevel, oldTicket.DropLevel);
        oldTicket.Name = LocalizedString.FromResource(() => ItemNames.ScrollOfBlood);
        oldIngredient.Name = LocalizedString.FromResource(() => ItemNames.IllusionSorcererCovenant);

        // The seeded drops of the Covenant (+1..+6) follow the Covenant. A group of the host's own which names the old
        // ticket is not touched: it keeps dropping the item which opens the temple, which now is the Scroll of Blood.
        foreach (var group in gameConfiguration.DropItemGroups.Where(g => g.PossibleItems.Contains(oldTicket)).ToList())
        {
            if (!IllusionTempleTicketRoles.IsSeededCovenantDropGroup(group, oldTicket))
            {
                analysis.Notes.Add($"Drop group '{group.Description}' names the item 13-{oldTicket.Number}, which now is the Scroll of Blood (the ticket); it is not one of the seeded Covenant groups and was left as it is.");
                continue;
            }

            group.PossibleItems.Remove(oldTicket);
            if (!group.PossibleItems.Contains(oldIngredient))
            {
                group.PossibleItems.Add(oldIngredient);
            }
        }

        // What the shop of Lumen sells under the name "Illusion Sorcerer Covenant" is the Covenant.
        var lumen = gameConfiguration.Monsters.FirstOrDefault(m => m.Number == IllusionTempleTicketRoles.LumenNpcNumber)?.MerchantStore;
        if (lumen is not null)
        {
            foreach (var item in lumen.Items.Where(i => ReferenceEquals(i.Definition, oldTicket)).ToList())
            {
                item.Definition = oldIngredient;
            }
        }
    }

    /// <summary>
    /// Gives the shop items which the bigger Scroll of Blood displaces a free slot. Only the slot changes: the item keeps its
    /// definition, price, level and options. The items are found by id, because the analysis may have been made in another context.
    /// </summary>
    private static void MoveDisplacedShopItems(GameConfiguration gameConfiguration, TicketRolesAnalysis analysis)
    {
        if (analysis.ShopRelocations.Count == 0)
        {
            return;
        }

        var shopItems = gameConfiguration.Monsters
            .Select(monster => monster.MerchantStore)
            .OfType<ItemStorage>()
            .Distinct()
            .SelectMany(store => store.Items)
            .ToDictionary(item => item.GetId(), item => item);
        foreach (var relocation in analysis.ShopRelocations)
        {
            if (shopItems.TryGetValue(relocation.ItemId, out var item) && item.ItemSlot == relocation.FromSlot)
            {
                item.ItemSlot = relocation.ToSlot;
            }
        }
    }

    /// <summary>
    /// Points the seeded temple definitions (and only those which still have their default id, level and ticket level)
    /// at the Scroll of Blood if they ask for the Covenant. The host's own choices (another ticket, another ticket level,
    /// a changed id, no ticket) and the free ticket are kept; they are listed in the report.
    /// </summary>
    private void RepairTicketBindings(GameConfiguration gameConfiguration, TicketRolesAnalysis analysis)
    {
        var covenant = gameConfiguration.Items.FirstOrDefault(item => item is { Group: 13, Number: IllusionTempleTicketRoles.CovenantNumber });
        var scrollOfBlood = gameConfiguration.Items.FirstOrDefault(item => item is { Group: 13, Number: IllusionTempleTicketRoles.ScrollOfBloodNumber });
        if (covenant is null || scrollOfBlood is null)
        {
            return;
        }

        foreach (var definition in gameConfiguration.MiniGameDefinitions.Where(definition => definition.Type == MiniGameType.IllusionTemple))
        {
            var isDefault = definition.GameLevel is >= 1 and <= 6
                            && definition.TicketItemLevel == definition.GameLevel
                            && definition.GetId() == GuidHelper.CreateGuid<MiniGameDefinition>((short)MiniGameType.IllusionTemple, definition.GameLevel);
            if (isDefault && ReferenceEquals(definition.TicketItem, covenant))
            {
                definition.TicketItem = scrollOfBlood;
                analysis.Notes.Add($"Illusion Temple {definition.GameLevel}: the ticket was the Covenant (13-50), it is the Scroll of Blood (13-51) now.");
            }
            else if (!ReferenceEquals(definition.TicketItem, scrollOfBlood))
            {
                analysis.Notes.Add($"Illusion Temple {definition.GameLevel} (default definition: {isDefault}): the ticket is {(definition.TicketItem is { } ticket ? $"13-{ticket.Number}" : "none")}, level {definition.TicketItemLevel}; kept as it is (owner's choice).");
            }
        }
    }

    /// <summary>
    /// Adds the sacred relic item ("Cursed Castle Water", Group 14, Number 64), if it doesn't exist yet -
    /// <see cref="HNMO.GameLogic.MiniGames.IllusionTempleContext.TalkToNpcStoneStatueAsync"/>
    /// looks it up by Group/Number.
    /// </summary>
    private void AddRelicItem(IContext context, GameConfiguration gameConfiguration)
    {
        if (gameConfiguration.Items.Any(item => item.Group == 14 && item.Number == 64))
        {
            return;
        }

        var relic = context.CreateNew<ItemDefinition>();
        gameConfiguration.Items.Add(relic);
        relic.Group = 14;
        relic.Number = 64;
        relic.Name = LocalizedString.FromResource(() => ItemNames.CursedCastleWater);
        relic.Width = 1;
        relic.Height = 1;
        relic.Durability = 1;
        relic.DropsFromMonsters = false;
        relic.SetGuid(relic.Group, relic.Number);
    }

    /// <summary>
    /// Adds the 14 "Illusion Sorc. Spirit" arena monster definitions (386 to 399), if they don't exist
    /// yet.
    /// </summary>
    private void AddArenaMonsterDefinitions(IContext context, GameConfiguration gameConfiguration)
    {
        foreach (var spirit in ArenaMonsterStats)
        {
            if (gameConfiguration.Monsters.Any(monster => monster.Number == spirit.Number))
            {
                continue;
            }

            var def = context.CreateNew<MonsterDefinition>();
            def.Number = spirit.Number;
            def.Designation = LocalizedString.FromResource(() => MonsterNames.IllusionSorcererSpirit);
            def.MoveRange = 3;
            def.AttackRange = spirit.AttackRange;
            def.ViewRange = spirit.ViewRange;
            def.MoveDelay = TimeSpan.FromMilliseconds(spirit.MoveDelayMs);
            def.AttackDelay = TimeSpan.FromMilliseconds(spirit.AttackDelayMs);
            def.RespawnDelay = TimeSpan.FromSeconds(10);
            def.Attribute = 2;
            def.NumberOfMaximumItemDrops = 1;
            var attributes = new Dictionary<AttributeDefinition, float>
            {
                { Stats.Level, spirit.Level },
                { Stats.MaximumHealth, spirit.Hp },
                { Stats.MinimumPhysBaseDmg, spirit.MinDmg },
                { Stats.MaximumPhysBaseDmg, spirit.MaxDmg },
                { Stats.DefenseBase, spirit.Defense },
                { Stats.AttackRatePvm, spirit.AttackRate },
                { Stats.DefenseRatePvm, spirit.DefenseRate },
            };
            def.AddAttributes(attributes, context, gameConfiguration);
            gameConfiguration.Monsters.Add(def);
            def.SetGuid(def.Number);
        }
    }

    /// <summary>
    /// Adds the stone statue, team guardian, relic delivery and arena monster spawn points to the six
    /// illusion temple maps, if they don't have them yet.
    /// </summary>
    /// <remarks>
    /// The maps themselves are usually already present in an existing database (they've been part of the
    /// game data since 2018), but this update is needed to add the previously missing spawns to
    /// them - the game maps aren't recreated by <see cref="IllusionTempleInitializer"/>, only its mini
    /// game definitions are.
    /// </remarks>
    private void AddMapSpawns(IContext context, GameConfiguration gameConfiguration)
    {
        var stoneStatue = gameConfiguration.Monsters.FirstOrDefault(monster => monster.Number == StoneStatueNumber);
        var allianceGuardian = gameConfiguration.Monsters.FirstOrDefault(monster => monster.Number == AllianceGuardianNumber);
        var illusionGuardian = gameConfiguration.Monsters.FirstOrDefault(monster => monster.Number == IllusionGuardianNumber);
        var allianceBox = gameConfiguration.Monsters.FirstOrDefault(monster => monster.Number == AllianceItemStorageNumber);
        var illusionBox = gameConfiguration.Monsters.FirstOrDefault(monster => monster.Number == IllusionItemStorageNumber);
        if (stoneStatue is null || allianceGuardian is null || illusionGuardian is null || allianceBox is null || illusionBox is null)
        {
            return;
        }

        foreach (var temple in Temples)
        {
            var map = gameConfiguration.Maps.FirstOrDefault(m => m.Number == temple.MapNumber);
            if (map is null)
            {
                continue;
            }

            if (map.MonsterSpawns.Any(spawn => spawn.MonsterDefinition == stoneStatue))
            {
                this.RemoveObsoleteStatueSpawns(map);
                continue;
            }

            // The spawn numbers match the ones of the temple map initializers, so an updated database ends
            // up with the same deterministic ids as a fresh installation.
            short spawnNumber = 100;
            foreach (var (x, y) in StatuePositions)
            {
                // Only one of the pool positions is spawned at a time, randomly picked by the game logic.
                this.AddSpawn(context, map, spawnNumber++, stoneStatue, x, y, SpawnTrigger.ManuallyForEvent);
            }

            this.AddSpawn(context, map, 110, allianceGuardian, AllianceGuardianPosition.X, AllianceGuardianPosition.Y, SpawnTrigger.AutomaticDuringEvent);
            this.AddSpawn(context, map, 111, illusionGuardian, IllusionGuardianPosition.X, IllusionGuardianPosition.Y, SpawnTrigger.AutomaticDuringEvent);
            this.AddSpawn(context, map, 112, allianceBox, AllianceBoxPosition.X, AllianceBoxPosition.Y, SpawnTrigger.AutomaticDuringEvent);
            this.AddSpawn(context, map, 113, illusionBox, IllusionBoxPosition.X, IllusionBoxPosition.Y, SpawnTrigger.AutomaticDuringEvent);

            if (temple.ArenaMonsterCycleLength > 0)
            {
                for (var i = 0; i < ArenaMonsterPositions.Length; i++)
                {
                    var monsterNumber = (short)(temple.ArenaMonsterBase + (i % temple.ArenaMonsterCycleLength));
                    var monsterDefinition = gameConfiguration.Monsters.FirstOrDefault(monster => monster.Number == monsterNumber);
                    if (monsterDefinition is null)
                    {
                        continue;
                    }

                    var (x, y) = ArenaMonsterPositions[i];
                    this.AddSpawn(context, map, (short)(120 + i), monsterDefinition, x, y, SpawnTrigger.AutomaticDuringEvent);
                }
            }

            // Only after adding the new spawns: the obsolete ones used the spawn numbers 100 to 110, so the
            // ones whose id got reused by a new spawn have already been overwritten in place.
            this.RemoveObsoleteStatueSpawns(map);
        }
    }

    /// <summary>
    /// Removes the previous "Cursed Statue" / "Captured Stone Statue" spawns (NPC 658 to 668) from a
    /// temple map. They were placeholders based on the wrong NPC numbers - the event actually uses a
    /// single "Stone Statue" (380), which is picked at random from a small pool of positions. Leaving
    /// the old ones in place would litter the arena with statues that have no function.
    /// </summary>
    /// <param name="map">The temple map to clean up.</param>
    private void RemoveObsoleteStatueSpawns(GameMapDefinition map)
    {
        var obsoleteSpawns = map.MonsterSpawns
            .Where(spawn => spawn.MonsterDefinition?.Number is >= ObsoleteStatueRangeStart and <= ObsoleteStatueRangeEnd)
            .ToList();
        foreach (var spawn in obsoleteSpawns)
        {
            map.MonsterSpawns.Remove(spawn);
        }
    }

    /// <summary>
    /// Adds a spawn with a deterministic id to the map. If the map already has a spawn with the same id
    /// (e.g. one of the obsolete statue spawns), it is overwritten instead - creating a second entity with
    /// the same id would fail when saving, because the existing one is already tracked by the context,
    /// even if it got removed from the map.
    /// </summary>
    private void AddSpawn(IContext context, GameMapDefinition map, short spawnNumber, MonsterDefinition monsterDefinition, byte x, byte y, SpawnTrigger spawnTrigger)
    {
        var id = GuidHelper.CreateGuid<MonsterSpawnArea>(map.Number, spawnNumber);
        var area = map.MonsterSpawns.FirstOrDefault(spawn => spawn.GetId() == id);
        if (area is null)
        {
            area = context.CreateNew<MonsterSpawnArea>();
            area.SetGuid(id);
            map.MonsterSpawns.Add(area);
        }

        area.GameMap = map;
        area.MonsterDefinition = monsterDefinition;
        area.Quantity = 1;
        area.Direction = Direction.Undefined;
        area.SpawnTrigger = spawnTrigger;
        area.X1 = x;
        area.X2 = x;
        area.Y1 = y;
        area.Y2 = y;
        area.WaveNumber = 0;
    }

    /// <summary>
    /// The six illusion temple maps have their own spawn gate, so <see cref="BaseMapInitializer.SafezoneMapNumber"/>
    /// used to default to the temple map itself instead of Devias - a player who ends up warped to his
    /// "safezone" (e.g. because too few players entered) would just be sent right back into the arena
    /// instead of actually leaving it.
    /// </summary>
    private void FixSafezoneMaps(GameConfiguration gameConfiguration)
    {
        var devias = gameConfiguration.Maps.FirstOrDefault(map => map.Number == 2);
        if (devias is null)
        {
            return;
        }

        foreach (var temple in Temples)
        {
            var map = gameConfiguration.Maps.FirstOrDefault(m => m.Number == temple.MapNumber);
            if (map is null || map.SafezoneMap == devias)
            {
                continue;
            }

            map.SafezoneMap = devias;
        }
    }

    /// <summary>
    /// Adds the two magic effects used by the event's special skills (210 - Order of Protection and
    /// 211 - Restraint), if they don't exist yet. The other two special skills (212 - Tracking and
    /// 213 - Weaken) act instantly and don't need a magic effect of their own.
    /// </summary>
    private void AddSpecialSkillEffects(IContext context, GameConfiguration gameConfiguration)
    {
        const short protectionEffectNumber = 210;
        const short restraintEffectNumber = 211;

        if (gameConfiguration.MagicEffects.Any(effect => effect.Number == protectionEffectNumber))
        {
            return;
        }

        var protection = context.CreateNew<MagicEffectDefinition>();
        gameConfiguration.MagicEffects.Add(protection);
        protection.Number = protectionEffectNumber;
        protection.Name = LocalizedString.FromResource(() => MagicEffectNames.IllusionTempleOrderOfProtection);
        protection.InformObservers = true;
        protection.StopByDeath = true;
        protection.Duration = context.CreateNew<PowerUpDefinitionValue>();
        protection.Duration.ConstantValue!.Value = 15; // 15 seconds

        var protectionPowerUp = context.CreateNew<PowerUpDefinition>();
        protection.PowerUpDefinitions.Add(protectionPowerUp);
        protectionPowerUp.TargetAttribute = Stats.DamageReceiveDecrement.GetPersistent(gameConfiguration);
        protectionPowerUp.Boost = context.CreateNew<PowerUpDefinitionValue>();
        protectionPowerUp.Boost.ConstantValue.Value = 0.50f; // 50 % damage reduction
        protectionPowerUp.Boost.ConstantValue.AggregateType = AggregateType.Multiplicate;

        var restraint = context.CreateNew<MagicEffectDefinition>();
        gameConfiguration.MagicEffects.Add(restraint);
        restraint.Number = restraintEffectNumber;
        restraint.Name = LocalizedString.FromResource(() => MagicEffectNames.IllusionTempleRestraint);
        restraint.InformObservers = true;
        restraint.StopByDeath = true;
        restraint.Duration = context.CreateNew<PowerUpDefinitionValue>();
        restraint.Duration.ConstantValue!.Value = 15; // 15 seconds

        var restraintPowerUp = context.CreateNew<PowerUpDefinition>();
        restraint.PowerUpDefinitions.Add(restraintPowerUp);
        restraintPowerUp.TargetAttribute = Stats.IsFrozen.GetPersistent(gameConfiguration);
        restraintPowerUp.Boost = context.CreateNew<PowerUpDefinitionValue>();
        restraintPowerUp.Boost.ConstantValue.Value = 1;
    }
}
