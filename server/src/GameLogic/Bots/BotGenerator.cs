// <copyright file="BotGenerator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.Linq;
using System.Threading;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Bots.TestRuns;
using HNMO.GameLogic.Resets;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>
/// Generates and maintains the persistent population of bot accounts and their characters.
/// </summary>
/// <remarks>
/// Accounts are flagged with <see cref="Account.IsBot"/> so they can be reliably reloaded on
/// startup (instead of being regenerated) and purged on request. The account login names follow
/// a deterministic, internal scheme (<see cref="GetLoginName"/>) which is never shown to other
/// players; the player-visible character names are realistic and unique (see <see cref="BotNameGenerator"/>).
/// Generation is idempotent: only the missing accounts are created, so it is safe to run on every start.
/// </remarks>
internal sealed class BotGenerator
{
    private const string LoginPrefix = "bot";

    /// <summary>
    /// BCrypt work factor for a bot account's password. The password is a random <see cref="Guid"/>
    /// which is discarded immediately and never used to log in - a bot is a connection-less
    /// <c>OfflinePlayer</c>, so no client ever authenticates against it. A minimal factor is therefore
    /// safe (a 128-bit random secret is infeasible to brute-force regardless of the factor) and keeps
    /// generating a large population from becoming a multi-minute BCrypt bottleneck, while still storing
    /// a valid BCrypt hash. The default factor is kept for real accounts.
    /// </summary>
    private const int BotPasswordWorkFactor = 4;

    private const int StartMoney = 100000;

    /// <summary>Number of inventory extensions (each 4 rows of 8 slots) a bot gets, so loot does not clog its backpack.</summary>
    private const int BotInventoryExtensions = 4;

    private readonly IGameContext _gameContext;
    private readonly ILogger _logger;
    private readonly BotNameGenerator _nameGenerator = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="BotGenerator"/> class.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <param name="logger">The logger.</param>
    public BotGenerator(IGameContext gameContext, ILogger logger)
    {
        this._gameContext = gameContext;
        this._logger = logger;
    }

    /// <summary>
    /// The outcome of deleting a single bot account.
    /// </summary>
    private enum BotAccountDeleteOutcome
    {
        /// <summary>
        /// The account was deleted.
        /// </summary>
        Deleted,

        /// <summary>
        /// The account was already gone; nothing had to be deleted.
        /// </summary>
        NotFound,

        /// <summary>
        /// The account could not be deleted.
        /// </summary>
        Failed,
    }

    /// <summary>
    /// Gets the deterministic, internal login name of the bot account with the given one-based index.
    /// </summary>
    /// <param name="index">The one-based account index.</param>
    /// <returns>The login name, e.g. <c>bot0001</c> (kept within the 10-character account name limit).</returns>
    public static string GetLoginName(int index) => $"{LoginPrefix}{index:D4}";

    /// <summary>
    /// Ensures that the configured number of bot accounts (each with the configured number of
    /// characters) exists. Only missing accounts are created.
    /// </summary>
    /// <param name="numberOfAccounts">The desired number of bot accounts.</param>
    /// <param name="charactersPerAccount">The desired number of characters per account.</param>
    /// <param name="profile">The startup profile of the generated characters (fresh or veteran).</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of accounts that were newly created.</returns>
    public async ValueTask<int> EnsureBotsAsync(int numberOfAccounts, int charactersPerAccount, BotStartupProfile profile, CancellationToken cancellationToken = default)
    {
        var creatableClasses = this._gameContext.Configuration.CharacterClasses
            .Where(c => c is { CanGetCreated: true, IsActive: true, HomeMap.IsActive: true })
            .ToList();
        if (creatableClasses.Count == 0)
        {
            this._logger.LogWarning("No creatable character classes found - cannot generate bots.");
            return 0;
        }

        var perAccount = BotConfiguration.ClampCharactersPerAccount(
            charactersPerAccount,
            this._gameContext.Configuration.MaximumCharactersPerAccount);

        var experienceTable = this._gameContext.ExperienceTable;
        var tableMaxLevel = Math.Max(1, experienceTable.Length - 1);
        var configuredMaxLevel = this._gameContext.Configuration.MaximumLevel;
        var maxSeasonLevel = configuredMaxLevel > 0 ? Math.Min(configuredMaxLevel, tableMaxLevel) : tableMaxLevel;
        var (minLevel, maxLevel) = profile.ResolveLevelRange(maxSeasonLevel);

        // On servers with the reset feature the existing population has resets, so freshly generated
        // bots get a random reset history too - a visitor should meet believable veterans (even TOP,
        // max-reset characters), not a population uniformly starting from zero. Only possible when the
        // configuration bounds the resets; unlimited-reset servers keep unseeded bots.
        var resetConfiguration = BotResetHandler.GetResetConfiguration(this._gameContext);
        var resetsEnabled = resetConfiguration is not null;
        int? resetLimit = resetConfiguration?.ResetLimit is > 0 ? resetConfiguration.ResetLimit.Value : null;

        using var context = this._gameContext.PersistenceContextProvider.CreateNewPlayerContext(this._gameContext.Configuration);
        var reservedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var created = 0;

        // One buffer per party, so buffers are planned from parties.
        var bufferQuota = BotPartyPolicy.EstimatePartyCount(numberOfAccounts * perAccount);
        var buffersAssigned = 0;

        // Build a balanced, shuffled queue of classes so the whole population is evenly split across
        // all creatable classes. Independent random draws leave visible skew at this scale (e.g. 11
        // Summoners vs 4 Elves for 50 bots); the quota queue guarantees ~even counts, drawn per character.
        var classQueue = BuildBalancedClassQueue(creatableClasses, numberOfAccounts * perAccount);
        if (creatableClasses.FirstOrDefault(c => c.Number == BotClassNumbers.FairyElfNumber) is { } elfClass)
        {
            GrowElfSlots(classQueue, elfClass, bufferQuota);
        }
        else
        {
            bufferQuota = 0;
            this._logger.LogWarning("No creatable elf class found - bot parties cannot have buffers.");
        }

        for (var i = 1; i <= numberOfAccounts; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var loginName = GetLoginName(i);
            var existing = await context.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false);
            if (existing is not null)
            {
                if (existing.IsBot)
                {
                    buffersAssigned += existing.Characters.Count(c => BotBuild.IsSupportElf(c.CharacterClass, c.Name));
                }

                // Skip the slots this account drew when it was created, so new
                // accounts continue the queue instead of redrawing its head.
                for (var slot = 0; slot < perAccount && classQueue.Count > 0; slot++)
                {
                    classQueue.Dequeue();
                }

                continue;
            }

            var account = context.CreateNew<Account>();
            account.LoginName = loginName;
            account.PasswordHash = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString(), BotPasswordWorkFactor);
            account.IsBot = true;
            account.Vault = context.CreateNew<ItemStorage>();

            for (byte slot = 0; slot < perAccount; slot++)
            {
                var characterClass = classQueue.Count > 0 ? classQueue.Dequeue() : creatableClasses.SelectRandom()!;
                var level = profile.GetStartLevel(minLevel, maxLevel);
                var seededResets = profile.GetSeededResets(resetLimit, resetsEnabled);
                var wantSupport = BotBuild.IsElf(characterClass) && buffersAssigned < bufferQuota;
                var name = await this.GenerateBuildNameAsync(context, reservedNames, characterClass, wantSupport, cancellationToken).ConfigureAwait(false);
                if (BotBuild.IsSupportElf(characterClass, name))
                {
                    buffersAssigned++;
                }

                this.CreateCharacter(context, account, name, characterClass, level, slot, experienceTable, seededResets, profile.StarterItemLevel, profile.EquipStarterArmor, resetConfiguration, profile.UseScaledGearAndMap);
            }

            // Save per account so a single failure does not roll back already generated accounts,
            // and re-runs simply resume where they left off (idempotent).
            if (await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
            {
                created++;
                this._logger.LogInformation("Generated bot account '{LoginName}' with {Count} character(s).", loginName, perAccount);
            }
        }

        return created;
    }

    /// <summary>
    /// Creates the account and the character of a bot for a test run. Only for the world of a run: it exists in memory.
    /// </summary>
    /// <param name="world">The world of the run.</param>
    /// <param name="characterClass">The class.</param>
    /// <param name="level">The level it starts with.</param>
    /// <param name="startMap">The map it starts on; <c>null</c> for the home of its class.</param>
    /// <param name="index">The one-based number of the bot in this run.</param>
    /// <param name="reservedNames">The names which are taken in this run; the new one is added.</param>
    /// <param name="wantSupport">Whether an elf helps others instead of fighting.</param>
    /// <param name="wantGearOfLevel">Whether it wears what it could have found until its level, instead of the gear bots start with.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The login name and the name of the character.</returns>
    internal static async ValueTask<(string LoginName, string CharacterName)> CreateForTestAsync(BotTestWorld world, CharacterClass characterClass, int level, GameMapDefinition? startMap, int index, ISet<string> reservedNames, bool wantSupport, bool wantGearOfLevel, CancellationToken cancellationToken)
    {
        var generator = new BotGenerator(world, world.LoggerFactory.CreateLogger<BotGenerator>());
        using var context = world.PersistenceContextProvider.CreateNewPlayerContext(world.Configuration);
        var name = await generator.GenerateBuildNameAsync(context, reservedNames, characterClass, wantSupport, cancellationToken).ConfigureAwait(false);
        var account = context.CreateNew<Account>();
        account.LoginName = GetLoginName(index);
        account.IsBot = true;
        account.PasswordHash = string.Empty;
        account.Vault = context.CreateNew<ItemStorage>();
        var profile = BotStartupProfile.For(startAsFreshCharacters: level <= 1);
        generator.CreateCharacter(context, account, name, characterClass, Math.Clamp(level, 1, world.Configuration.MaximumLevel), 0, world.ExperienceTable, 0, profile.StarterItemLevel, profile.EquipStarterArmor, BotResetHandler.GetResetConfiguration(world));
        if (wantGearOfLevel)
        {
            GiveGearOfLevel(context, world.Configuration, account.Characters.First(), level, profile.StarterItemLevel);
        }

        if (startMap is not null && BotTestWorld.FindStart(startMap) is { } start)
        {
            var character = account.Characters.First();
            character.CurrentMap = startMap;
            (character.PositionX, character.PositionY) = (start.X, start.Y);
        }

        await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        return (account.LoginName, name);
    }

    /// <summary>
    /// Gives a character the gear of a bot of its class, and spends its points for it.
    /// </summary>
    /// <param name="context">The context of the character.</param>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="character">The character, with its class, level and empty inventory.</param>
    /// <param name="level">Its level.</param>
    /// <param name="wantGearOfLevel">Whether it gets what it could have found until its level, instead of the gear bots start with.</param>
    internal static void GiveGear(IPlayerContext context, GameConfiguration configuration, Character character, int level, bool wantGearOfLevel)
    {
        var profile = BotStartupProfile.For(startAsFreshCharacters: level <= 1);
        character.LevelUpPoints = CalculateLevelUpPoints(character.CharacterClass!, level, 0, null);
        var gear = new BotStarterGearEquipper(context, configuration, character, profile.StarterItemLevel);
        gear.EquipWeapon();
        gear.EquipArmorSet();
        DistributeStatPoints(character, character.CharacterClass!, false, configuration, level);
        gear.AddPotions();
        if (wantGearOfLevel)
        {
            GiveGearOfLevel(context, configuration, character, level, profile.StarterItemLevel);
        }
    }

    /// <summary>Result of deleting all bot accounts in one pass.</summary>
    /// <param name="Deleted">Number of deleted bot accounts.</param>
    /// <param name="FailedLoginNames">Login names of accounts that could not be deleted (kept as bots).</param>
    public readonly record struct DeleteAllBotsResult(int Deleted, IReadOnlyList<string> FailedLoginNames);

    /// <summary>
    /// Deletes all bot accounts with their characters, item storages and items.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of deleted bot accounts.</returns>
    /// <exception cref="InvalidOperationException">At least one bot account could not be deleted.</exception>
    public async ValueTask<int> DeleteAllBotsAsync(CancellationToken cancellationToken = default)
    {
        var result = await this.DeleteAllBotsDetailedAsync(cancellationToken).ConfigureAwait(false);
        if (result.FailedLoginNames.Count > 0)
        {
            throw new InvalidOperationException($"{result.FailedLoginNames.Count} of {result.Deleted + result.FailedLoginNames.Count} bot account(s) could not be deleted: {string.Join(", ", result.FailedLoginNames)}.");
        }

        return result.Deleted;
    }

    /// <summary>
    /// Deletes all bot accounts without throwing on individual account failures, returning both the deleted count
    /// and the login names of accounts that could not be deleted.
    /// </summary>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A <see cref="DeleteAllBotsResult"/> detailing deleted count and failed login names.</returns>
    public async ValueTask<DeleteAllBotsResult> DeleteAllBotsDetailedAsync(CancellationToken cancellationToken = default)
    {
        using var context = this._gameContext.PersistenceContextProvider.CreateNewPlayerContext(this._gameContext.Configuration);
        var loginNames = await this.CollectBotLoginNamesAsync(context, cancellationToken).ConfigureAwait(false);

        var deleted = 0;
        var failed = new List<string>();
        foreach (var loginName in loginNames)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var outcome = await this.TryDeleteBotAccountAsync(loginName, context, cancellationToken).ConfigureAwait(false);
            if (outcome == BotAccountDeleteOutcome.Deleted)
            {
                deleted++;
            }
            else if (outcome == BotAccountDeleteOutcome.Failed)
            {
                failed.Add(loginName);
            }
            else
            {
                // NotFound: the account was already gone, nothing to count.
            }
        }

        return new DeleteAllBotsResult(deleted, failed);
    }

    /// <summary>
    /// Grows the elf share of the queue to the buffer quota plus archer keep.
    /// Natural split yields fewer buffers than parties need. Converted slots
    /// are drawn randomly so class and account index stay uncorrelated.
    /// </summary>
    /// <param name="queue">The class queue to grow.</param>
    /// <param name="elfClass">The base elf class to convert slots into.</param>
    /// <param name="bufferQuota">The wanted buffer count.</param>
    internal static void GrowElfSlots(Queue<CharacterClass> queue, CharacterClass elfClass, int bufferQuota)
    {
        var slots = queue.ToList();
        var elfCount = slots.Count(c => c.Number == BotClassNumbers.FairyElfNumber);
        var target = bufferQuota + Math.Max(1, elfCount / 2);
        if (elfCount >= target)
        {
            return;
        }

        var spots = new List<int>();
        for (var n = 0; n < slots.Count; n++)
        {
            if (slots[n].Number != BotClassNumbers.FairyElfNumber)
            {
                spots.Add(n);
            }
        }

        var need = Math.Min(target - elfCount, spots.Count);
        for (var drawn = 0; drawn < need; drawn++)
        {
            var pick = Rand.NextInt(drawn, spots.Count);
            (spots[drawn], spots[pick]) = (spots[pick], spots[drawn]);
            slots[spots[drawn]] = elfClass;
        }

        queue.Clear();
        foreach (var characterClass in slots)
        {
            queue.Enqueue(characterClass);
        }
    }

    /// <summary>
    /// Builds a shuffled queue of character classes with even quotas across <paramref name="classes"/>,
    /// so the generated population is balanced instead of relying on the variance of independent random
    /// draws. The order is randomized so accounts do not get a predictable class pattern.
    /// </summary>
    private static Queue<CharacterClass> BuildBalancedClassQueue(IList<CharacterClass> classes, int total)
    {
        var pool = new List<CharacterClass>(total);
        for (var n = 0; n < total; n++)
        {
            // Even quotas: class index cycles, so each class appears total/count times (+1 for the first remainder classes).
            pool.Add(classes[n % classes.Count]);
        }

        // Fisher-Yates shuffle so the balanced pool is handed out in random order.
        for (var n = pool.Count - 1; n > 0; n--)
        {
            var j = Rand.NextInt(0, n + 1);
            (pool[n], pool[j]) = (pool[j], pool[n]);
        }

        return new Queue<CharacterClass>(pool);
    }

    /// <summary>Puts the gear on for which the points of the character were split: what it could have found until this level.</summary>
    private static void GiveGearOfLevel(IPlayerContext context, GameConfiguration configuration, Character character, int level, byte itemLevel, int seededResets = 0, ResetConfiguration? resetConfiguration = null)
    {
        var points = CalculateLevelUpPoints(character.CharacterClass!, level, seededResets, resetConfiguration);
        var worn = character.Inventory!.Items.Where(item => item.ItemSlot < InventoryConstants.EquippableSlotsCount).ToList();
        new BotStarterGearEquipper(context, configuration, character, itemLevel).Replace(BotGearPlanner.ChooseGear(configuration, character, level, worn, points));
    }

    /// <summary>
    /// Computes the starter item upgrade level when a custom level or reset range is configured.
    /// Keeps fresh level-1 characters at their profile level; scales higher-level or reset bots up gently
    /// while respecting <see cref="BotConfiguration.GetEffectiveMaxWearItemLevel"/>.
    /// </summary>
    /// <param name="profileStarterItemLevel">The base starter item level from the startup profile.</param>
    /// <param name="level">The chosen character level.</param>
    /// <param name="seededResets">The chosen reset count.</param>
    /// <param name="botConfiguration">Optional bot configuration.</param>
    /// <returns>The clamped starter item level.</returns>
    internal static byte ResolveScaledStarterItemLevel(byte profileStarterItemLevel, int level, int seededResets, BotConfiguration? botConfiguration)
    {
        var maxWear = botConfiguration?.GetEffectiveMaxWearItemLevel() ?? 15;
        if (level <= 1 && seededResets <= 0)
        {
            return (byte)Math.Min(profileStarterItemLevel, maxWear);
        }

        var scaled = Math.Max(profileStarterItemLevel, (byte)6);
        if (seededResets >= 15)
        {
            scaled = Math.Max(scaled, (byte)9);
        }
        else if (seededResets >= 5)
        {
            scaled = Math.Max(scaled, (byte)8);
        }
        else if (seededResets >= 1 || level >= 150)
        {
            scaled = Math.Max(scaled, (byte)7);
        }

        return (byte)Math.Min(scaled, maxWear);
    }

    /// <summary>
    /// Picks a legal, allowed spawn gate fitting a newly created bot's plain <paramref name="level"/>.
    /// Always checks <see cref="WarpInfo.LevelRequirement"/> against plain level (never reset-effective level)
    /// so the bot is never stranded on a map it cannot legally enter.
    /// </summary>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="botConfiguration">The bot configuration.</param>
    /// <param name="level">The character's plain level.</param>
    /// <param name="seededResets">The character's seeded reset count.</param>
    /// <returns>A matching spawn gate, or <c>null</c> to keep the class home map.</returns>
    internal static ExitGate? FindLevelAppropriateSpawnGate(GameConfiguration configuration, BotConfiguration? botConfiguration, int level, int seededResets)
    {
        if (level <= 1 && seededResets <= 0)
        {
            return null;
        }

        var eligible = configuration.WarpList
            .Where(w => w.LevelRequirement <= level
                        && w.Gate?.Map is { IsActive: true } map
                        && botConfiguration?.IsMapForbidden(map) != true)
            .ToList();
        if (eligible.Count == 0)
        {
            return null;
        }

        var highestReq = eligible.Max(w => w.LevelRequirement);
        var minBandReq = Math.Max(0, highestReq - Math.Max(40, highestReq / 3));
        var band = eligible.Where(w => w.LevelRequirement >= minBandReq).ToList();
        var picked = band.SelectRandom() ?? eligible.OrderByDescending(w => w.LevelRequirement).First();
        return picked.Gate!.Map!.ExitGates.FirstOrDefault(g => g.IsSpawnGate) ?? picked.Gate;
    }

    /// <summary>
    /// Spends the character's level-up points, so a high-level bot actually has high-level stats.
    /// Without this a generated level-80 bot would fight with level-1 base stats (tiny health and
    /// damage) and die instantly. The split follows the class build in <see cref="BotProgression"/>
    /// - the same split the bot keeps using for points it earns at runtime - and respects each stat's
    /// configured maximum (fun servers) as well as the bot's personal vitality target on reset-meta servers.
    /// The requirements of the starter gear and of the gear the character finds at its level come first
    /// (see <see cref="BotGearPlanner"/>).
    /// </summary>
    private static void DistributeStatPoints(Character character, CharacterClass characterClass, bool resetMeta, GameConfiguration configuration, int level)
    {
        var points = character.LevelUpPoints;
        if (points <= 0)
        {
            return;
        }

        var weights = BotProgression.GetStatWeights(characterClass, character.Name);
        var vitalityTarget = resetMeta ? BotProgression.GetVitalityTarget(character.Name) : (int?)null;

        long InvestedOf(AttributeDefinition stat)
        {
            var attribute = character.Attributes.FirstOrDefault(a => a.Definition == stat);
            var classBase = characterClass.StatAttributes.FirstOrDefault(a => a.Attribute == stat);
            return attribute is null ? 0 : (long)attribute.Value - (long)(classBase?.BaseValue ?? 0f);
        }

        long CapacityOf(AttributeDefinition stat)
        {
            var attribute = character.Attributes.FirstOrDefault(a => a.Definition == stat);
            if (attribute is null)
            {
                return 0;
            }

            var classBase = characterClass.StatAttributes.FirstOrDefault(a => a.Attribute == stat);
            var capacity = long.MaxValue;
            if (classBase?.Attribute?.MaximumValue is { } maximumValue)
            {
                capacity = (long)maximumValue - (long)attribute.Value;
            }

            if (vitalityTarget is { } target && stat == Stats.BaseVitality)
            {
                capacity = Math.Min(capacity, target - InvestedOf(stat));
            }

            return capacity;
        }

        var equippedItems = character.Inventory?.Items.Where(i => i.ItemSlot < InventoryConstants.EquippableSlotsCount) ?? [];
        var minimums = BotGearPlanner.GetStatMinimums(
            configuration,
            characterClass,
            character.Name,
            level,
            equippedItems,
            BotProgression.GetTotalPoints(points, characterClass, InvestedOf));

        foreach (var (stat, amount) in BotProgression.SplitPoints(points, weights, CapacityOf, InvestedOf, minimums))
        {
            var attribute = character.Attributes.FirstOrDefault(a => a.Definition == stat);
            if (attribute is not null)
            {
                attribute.Value += amount;
                character.LevelUpPoints -= amount;
            }
        }
    }

    /// <summary>
    /// Calculates the level-up points a character with the given reset history would have available,
    /// so a seeded bot invests the same total a player of that history would: the points granted by
    /// the resets themselves (looped through <see cref="ResetProgressionCalculator"/>, so tiers,
    /// multipliers and the replace/add mode of the server's configuration all apply) plus the points
    /// earned by leveling. With <see cref="ResetConfiguration.ResetStats"/> the level points of the
    /// finished cycles were invested and wiped again at each reset, so only the current cycle's count;
    /// without it every cycle's investment survived and still counts.
    /// </summary>
    internal static int CalculateLevelUpPoints(CharacterClass characterClass, int level, int seededResets, ResetConfiguration? resetConfiguration)
    {
        var pointsPerLevel = (int)characterClass.StatAttributes.First(a => a.Attribute == Stats.PointsPerLevelUp).BaseValue;
        if (seededResets <= 0 || resetConfiguration is null)
        {
            return (level - 1) * pointsPerLevel;
        }

        var pointsPerResetOverride = (int)(characterClass.StatAttributes.FirstOrDefault(a => a.Attribute == Stats.PointsPerReset)?.BaseValue ?? 0f);
        var resetPoints = 0;
        for (var reset = 0; reset < seededResets; reset++)
        {
            var progression = ResetProgressionCalculator.Calculate(reset, pointsPerResetOverride, resetConfiguration);
            resetPoints = resetConfiguration.ReplacePointsPerReset
                ? progression.TotalPointsAfterReset
                : resetPoints + progression.PointsForReset;
        }

        var currentCyclePoints = Math.Max(0, level - resetConfiguration.LevelAfterReset) * pointsPerLevel;
        if (resetConfiguration.ResetStats)
        {
            return resetPoints + currentCyclePoints;
        }

        var firstCyclePoints = Math.Max(0, resetConfiguration.RequiredLevel - 1) * pointsPerLevel;
        var laterCyclesPoints = (seededResets - 1) * Math.Max(0, resetConfiguration.RequiredLevel - resetConfiguration.LevelAfterReset) * pointsPerLevel;
        return resetPoints + firstCyclePoints + laterCyclesPoints + currentCyclePoints;
    }

    /// <summary>
    /// Draws a name with the wanted elf variant. Other classes keep any name.
    /// </summary>
    private async ValueTask<string> GenerateBuildNameAsync(
        IPlayerContext context,
        ISet<string> reservedNames,
        CharacterClass characterClass,
        bool wantSupport,
        CancellationToken cancellationToken)
    {
        var rejected = new List<string>();
        var name = await this._nameGenerator.GenerateUniqueAsync(context, reservedNames, cancellationToken).ConfigureAwait(false);
        if (BotBuild.IsElf(characterClass))
        {
            var wantVariant = BotBuild.WantedVariant(wantSupport);
            for (var attempt = 0; attempt < 50 && BotBuild.GetVariant(name) != wantVariant; attempt++)
            {
                rejected.Add(name);
                name = await this._nameGenerator.GenerateUniqueAsync(context, reservedNames, cancellationToken).ConfigureAwait(false);
            }
        }

        // Rejected names were verified free, so hand them back for later draws.
        foreach (var free in rejected)
        {
            if (free != name)
            {
                reservedNames.Remove(free);
            }
        }

        return name;
    }

    /// <summary>
    /// Collects the login names of all bot accounts, ordered by login name.
    /// </summary>
    /// <param name="context">The persistence context.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The login names of the bot accounts.</returns>
    /// <remarks>
    /// Collected first, deleted afterwards: the paging query orders by login name, so deleting while
    /// paging would shift the accounts which are not visited yet into the pages already passed.
    /// </remarks>
    private async ValueTask<List<string>> CollectBotLoginNamesAsync(IPlayerContext context, CancellationToken cancellationToken)
    {
        var loginNames = new List<string>();
        const int pageSize = 100;
        var skip = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = (await context.GetAccountsOrderedByLoginNameAsync(skip, pageSize, cancellationToken).ConfigureAwait(false)).ToList();
            if (page.Count == 0)
            {
                break;
            }

            loginNames.AddRange(page.Where(account => account.IsBot).Select(account => account.LoginName));
            skip += page.Count;
        }

        return loginNames;
    }

    /// <summary>
    /// Tries to delete a single bot account with its characters, item storages, and items.
    /// </summary>
    /// <param name="loginName">The login name of the bot account.</param>
    /// <param name="context">The persistence context.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The outcome of the deletion.</returns>
    /// <remarks>
    /// One bad account returns <see cref="BotAccountDeleteOutcome.Failed"/> instead of aborting the
    /// whole purge; the caller fails the purge as a whole, so the flags stay set and it gets retried
    /// instead of switching the feature off with the bot accounts still in the database.
    /// Cancellation is never swallowed.
    /// </remarks>
    private async ValueTask<BotAccountDeleteOutcome> TryDeleteBotAccountAsync(string loginName, IPlayerContext context, CancellationToken cancellationToken)
    {
        Account? account = null;
        try
        {
            // Load the account again, this time with its whole graph: the paging query returns the
            // accounts untracked and without their characters, and only a loaded member of the
            // aggregate can be deleted with it. DeleteAsync goes through the whole graph now, so the
            // item storages (the vault and the inventories of the characters) are deleted with the
            // account - they are referenced BY their owner, so no delete cascade reaches them.
            account = await context.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false);
            if (account is null)
            {
                return BotAccountDeleteOutcome.NotFound;
            }

            foreach (var character in account.Characters)
            {
                await BotGuildHandler.LeaveAsync(this._gameContext, character.Name).ConfigureAwait(false);
            }

            var deleteQueued = await context.DeleteAsync(account).ConfigureAwait(false);

            // Save per account, so a single failure does not roll back the accounts already deleted.
            // Only counted after the save went through: an account whose save throws must not count as deleted.
            await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            if (!deleteQueued)
            {
                // Not silent: a bot account which survives the purge is spawned again right after it.
                this._logger.LogWarning("Bot account '{LoginName}' could not be deleted.", loginName);
                return BotAccountDeleteOutcome.Failed;
            }

            return BotAccountDeleteOutcome.Deleted;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            this._logger.LogError(ex, "Failed to delete bot account '{LoginName}', skipping it.", loginName);

            if (account is not null)
            {
                // A failed save leaves the account graph in the change tracker as Deleted, which would
                // fail every following save as well - detach it so the next account starts clean.
                context.Detach(account);
            }

            return BotAccountDeleteOutcome.Failed;
        }
    }

    private void CreateCharacter(IPlayerContext context, Account account, string name, CharacterClass characterClass, int level, byte slot, long[] experienceTable, int seededResets, byte starterItemLevel, bool equipStarterArmor, ResetConfiguration? resetConfiguration, bool useScaledGearAndMap = false)
    {
        // A character generated beyond the class evolution level was created as its second-generation
        // class right away - like a player who completed the class quest long ago. Everything downstream
        // (stat weights, skills, gear) keys off the evolved class. A character with a seeded reset
        // history evolved in its first cycle at the latest - provided the reset's required level lies
        // beyond the evolution level (the check below), which makes it pass the evolution on the way
        // to its first reset regardless of its current in-cycle level.
        var passedEvolutionInEarlierCycle = seededResets > 0 && resetConfiguration?.RequiredLevel >= BotProgression.ClassEvolutionLevel;
        if ((level >= BotProgression.ClassEvolutionLevel || passedEvolutionInEarlierCycle)
            && BotProgression.GetEvolutionTarget(characterClass) is { } evolvedClass)
        {
            characterClass = evolvedClass;
        }

        var character = context.CreateNew<Character>();
        character.Name = name;
        character.CharacterSlot = slot;
        context.InitializeNewCharacter(character, characterClass);
        var botConfiguration = BotFeaturePlugIn.GetConfiguration(this._gameContext);
        if (useScaledGearAndMap
            && (level > 1 || seededResets > 0)
            && FindLevelAppropriateSpawnGate(this._gameContext.Configuration, botConfiguration, level, seededResets) is { Map: { } scaledMap } scaledGate)
        {
            character.CurrentMap = scaledMap;
            character.PositionX = (byte)((scaledGate.X1 + scaledGate.X2) / 2);
            character.PositionY = (byte)((scaledGate.Y1 + scaledGate.Y2) / 2);
        }
        else if (botConfiguration?.IsMapForbidden(character.CurrentMap) == true
                 && BotConfiguration.FindAllowedSpawnGate(this._gameContext.Configuration, botConfiguration) is { Map: { } allowedMap } fallbackGate)
        {
            character.CurrentMap = allowedMap;
            character.PositionX = (byte)((fallbackGate.X1 + fallbackGate.X2) / 2);
            character.PositionY = (byte)((fallbackGate.Y1 + fallbackGate.Y2) / 2);
        }

        var levelAttribute = character.Attributes.First(a => a.Definition == Stats.Level);
        levelAttribute.Value = level;
        if (seededResets > 0
            && character.Attributes.FirstOrDefault(a => a.Definition == Stats.Resets) is { } resetsAttribute)
        {
            // Persisted exactly like a real player's resets (a per-character stat attribute), so the
            // reset counter, the effective level and the reset limit all see the seeded history.
            resetsAttribute.Value = seededResets;
        }

        character.Experience = experienceTable[Math.Min(level, experienceTable.Length - 1)];
        character.LevelUpPoints = CalculateLevelUpPoints(characterClass, level, seededResets, resetConfiguration);
        character.InventoryExtensions = BotInventoryExtensions;

        // A fresh character starts like a regular player's new character - weapon only, no armor -
        // and loots its first set like everyone else. Veterans keep the basic set, without which
        // they could not survive the maps their start level puts them on. The gear goes on before the
        // stats are invested, so the investment covers its requirements (see BotGearPlanner).
        var effectiveStarterItemLevel = useScaledGearAndMap
            ? ResolveScaledStarterItemLevel(starterItemLevel, level, seededResets, botConfiguration)
            : starterItemLevel;
        var tierLevel = BotGearTierHandler.RollStarterLevel(botConfiguration, effectiveStarterItemLevel);
        var resolvedItemLevel = tierLevel ?? effectiveStarterItemLevel;
        var effectiveEquipStarterArmor = equipStarterArmor || (useScaledGearAndMap && (level > 1 || seededResets > 0));
        var starterGear = new BotStarterGearEquipper(context, this._gameContext.Configuration, character, resolvedItemLevel);
        starterGear.EquipWeapon();
        if (effectiveEquipStarterArmor)
        {
            starterGear.EquipArmorSet();
        }

        DistributeStatPoints(character, characterClass, resetConfiguration is not null, this._gameContext.Configuration, level);
        if (useScaledGearAndMap && (level > 1 || seededResets > 0))
        {
            GiveGearOfLevel(context, this._gameContext.Configuration, character, level, resolvedItemLevel, seededResets, resetConfiguration);
        }

        if (tierLevel is not null || (useScaledGearAndMap && (level > 1 || seededResets > 0)))
        {
            starterGear.LowerToWearable();
        }

        // Skills survive resets, so a seeded veteran knows everything the highest level of its past
        // cycles unlocked; level-gated skills are checked against that level, not the current one.
        var highestLevelReached = seededResets > 0 && resetConfiguration is not null
            ? Math.Max(level, resetConfiguration.RequiredLevel)
            : level;
        this.LearnClassSkills(context, character, characterClass, highestLevelReached);

        character.Inventory!.Money = StartMoney;
        starterGear.AddPotions();

        account.Characters.Add(character);
    }

    /// <summary>
    /// Teaches the character the class skills appropriate to its level and stats - attack skills as well
    /// as the class's own buffs and heals (e.g. elf Heal/Greater Defense/Greater Damage). Only skills the
    /// class is qualified for are ever learned, gated by the skills' real learn requirements from the game
    /// configuration (total energy, leadership, character level, ...) evaluated against the stats the bot
    /// was just given - exactly the requirements a human player has to meet for the same skill. Item-bound
    /// skills follow the backfill rules (see <see cref="BotProgression.MayBackfillSkill"/>): orb/scroll
    /// skills only when their granting item is obtainable, so a bot cannot learn a scroll before the
    /// monster level where it starts to drop - and never when the skill comes from worn equipment or a
    /// pet, which the server grants temporarily on equip instead.
    /// </summary>
    private void LearnClassSkills(IPlayerContext context, Character character, CharacterClass characterClass, int level)
    {
        float? GetValue(AttributeDefinition attribute)
        {
            if (BotProgression.TotalToBaseStat(attribute) is not { } baseStat)
            {
                return null;
            }

            return baseStat == Stats.Level
                ? level
                : character.Attributes.FirstOrDefault(a => a.Definition == baseStat)?.Value;
        }

        var learnedNumbers = new HashSet<short>(character.LearnedSkills.Select(s => s.Skill!.Number));
        var grantingItems = BotProgression.GetGrantingItems(this._gameContext.Configuration);
        foreach (var skill in this._gameContext.Configuration.Skills)
        {
            if (!BotProgression.MayBotOwnSkill(skill)
                || !BotProgression.IsLearnableByPlayers(skill, this._gameContext)
                || !skill.QualifiedCharacters.Contains(characterClass)
                || !BotProgression.MeetsRequirements(skill, GetValue)
                || !BotProgression.MayBackfillSkill(skill, grantingItems, characterClass, level, GetValue)
                || !learnedNumbers.Add(skill.Number))
            {
                continue;
            }

            var entry = context.CreateNew<SkillEntry>();
            entry.Skill = skill;
            entry.Level = 0;
            character.LearnedSkills.Add(entry);
        }
    }
}
