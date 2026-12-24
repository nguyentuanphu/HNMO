// <copyright file="BotGenerator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

using System.Globalization;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlayerActions.Character;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Resets;
using HNMO.Pathfinding;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;
using Character = HNMO.DataModel.Entities.Character;

/// <summary>Makes the accounts and characters of the bots, and deletes them.</summary>
/// <param name="gameContext">The running game.</param>
/// <param name="random">The randomizer.</param>
/// <remarks>
/// Unconfirmed: only names of other bots are compared for being similar, names of players only for being the same; a class which needs a
/// level of the account is possible; and enough of the elves get names with which they help others.
/// </remarks>
public sealed class BotGenerator(IGameContext gameContext, IRandomizer? random = null)
{
    private const int ClassEvolutionLevel = 200;
    private const int PasswordWorkFactor = 4;
    private const int NameTries = 200;
    private const int LongestGap = 100;

    private readonly IRandomizer _random = random ?? Rand.GetRandomizer();
    private readonly ILogger _logger = gameContext.LoggerFactory.CreateLogger<BotGenerator>();

    /// <summary>Gets the login name of a bot account.</summary>
    /// <param name="number">The number of the account, beginning with 1.</param>
    /// <returns>The login name.</returns>
    public static string GetLoginName(int number) => string.Create(CultureInfo.InvariantCulture, $"bot{number:D4}");

    /// <summary>Makes the accounts and characters which are missing. The others stay as they are.</summary>
    /// <param name="accounts">The number of accounts.</param>
    /// <param name="charactersPerAccount">The number of characters of each account.</param>
    /// <param name="profile">How the new ones begin.</param>
    /// <returns>The number of new characters.</returns>
    public async ValueTask<int> EnsureBotsAsync(int accounts, int charactersPerAccount, BotStartupProfile profile)
    {
        var names = new BotNameGenerator(this._random);
        var missing = new List<(string Login, List<byte> Slots)>();
        var supporters = 0;
        for (var i = 1; i <= accounts; i++)
        {
            var login = GetLoginName(i);
            using var context = this.CreateContext();
            var account = await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false);
            if (account is { IsBot: false })
            {
                this._logger.LogWarning("The account {Account} belongs to a player, so there are no bots with it.", login);
                continue;
            }

            var characters = account?.Characters.ToList() ?? [];
            characters.ForEach(x => names.Add(x.Name));
            supporters += characters.Count(x => x.CharacterClass is { } known && BotBuild.Get(x.Name, known.Number).IsSupportElf);
            var slots = Enumerable.Range(0, charactersPerAccount).Select(x => (byte)x).Except(characters.Select(x => x.CharacterSlot)).ToList();
            if (slots.Count > 0)
            {
                missing.Add((account?.LoginName ?? login, slots));
            }
        }

        var needed = Math.Max(0, BotPartyPolicy.EstimatePartyCount(accounts * charactersPerAccount) - supporters);
        var classes = this.DrawClasses(missing.Sum(x => x.Slots.Count), needed);
        var result = 0;
        foreach (var (login, slots) in missing)
        {
            using var context = this.CreateContext();
            var known = await context.GetAccountByLoginNameAsync(login).ConfigureAwait(false);
            var account = known ?? this.CreateAccount(context, login);
            var (created, helping) = (0, 0);
            foreach (var slot in slots)
            {
                if (!classes.TryDequeue(out var characterClass))
                {
                    break;
                }

                var isSupporter = BotBuild.IsElfClass(characterClass.Number) && needed > helping;
                if (await this.TryCreateAsync(context, account, names, characterClass, slot, profile, isSupporter).ConfigureAwait(false))
                {
                    created++;
                    helping += isSupporter ? 1 : 0;
                }
            }

            if (created == 0)
            {
                // Without a database, a new object is there at once.
                if (known is null)
                {
                    await context.DeleteAsync(account).ConfigureAwait(false);
                }

                continue;
            }

            if (await context.SaveChangesAsync().ConfigureAwait(false))
            {
                result += created;
                needed -= helping;
            }
        }

        return result;
    }

    /// <summary>Deletes all accounts of bots with their characters. Nobody may play them meanwhile.</summary>
    /// <returns>The number of deleted accounts.</returns>
    /// <remarks>Unconfirmed: the accounts are found by their login names. The search ends after 100 numbers without an account.</remarks>
    public async ValueTask<int> DeleteAllBotsAsync()
    {
        var result = 0;
        for (var (number, gap) = (1, 0); gap < LongestGap; number++)
        {
            using var context = this.CreateContext();
            if (await context.GetAccountByLoginNameAsync(GetLoginName(number)).ConfigureAwait(false) is not { } account)
            {
                gap++;
                continue;
            }

            gap = 0;
            if (account.IsBot && await context.DeleteAsync(account).ConfigureAwait(false) && await context.SaveChangesAsync().ConfigureAwait(false))
            {
                result++;
            }
        }

        return result;
    }

    private IPlayerContext CreateContext() => gameContext.PersistenceContextProvider.CreateNewPlayerContext(gameContext.Configuration);

    private Account CreateAccount(IContext context, string login)
    {
        var result = context.CreateNew<Account>();
        (result.LoginName, result.IsBot, result.RegistrationDate) = (login, true, gameContext.Clock.UtcNow);

        // Nobody knows the password, so nobody can log in. That's why it needn't be slow to check.
        result.PasswordHash = BCrypt.Net.BCrypt.HashPassword(Guid.NewGuid().ToString(), PasswordWorkFactor);
        return result;
    }

    /// <summary>Selects the classes of the new characters: all in turn, but with enough elves for the parties.</summary>
    private Queue<CharacterClass> DrawClasses(int count, int elves)
    {
        var rules = gameContext.CharacterRules;
        var classes = gameContext.Configuration.CharacterClasses
            .Where(x => x is { CanGetCreated: true, IsActive: true, HomeMap: { IsActive: true } home } && rules.IsClassAllowed(gameContext.Realm, x) && rules.IsMapAllowed(gameContext.Realm, home))
            .ToList();
        if (classes.Count == 0)
        {
            return [];
        }

        this.Shuffle(classes);
        var result = Enumerable.Range(0, count).Select(x => classes[x % classes.Count]).ToList();
        if (classes.Find(x => BotBuild.IsElfClass(x.Number)) is { } elf)
        {
            for (var missing = Math.Min(elves, count) - result.Count(x => x == elf); missing > 0; missing--)
            {
                var most = result.Where(x => x != elf).GroupBy(x => x).MaxBy(x => x.Count())!.Key;
                result[result.LastIndexOf(most)] = elf;
            }
        }

        this.Shuffle(result);
        return new(result);
    }

    private void Shuffle<T>(List<T> list)
    {
        for (var i = list.Count - 1; i > 0; i--)
        {
            var other = this._random.NextInt(0, i + 1);
            (list[i], list[other]) = (list[other], list[i]);
        }
    }

    private async ValueTask<string?> FindNameAsync(IPlayerContext context, BotNameGenerator names, byte classNumber, bool isSupporter)
    {
        for (var i = 0; i < NameTries && names.Next() is { } name; i++)
        {
            if ((!isSupporter || BotBuild.Get(name, classNumber).IsSupportElf)
                && await gameContext.CharacterRules.IsNameAllowedAsync(name).ConfigureAwait(false)
                && !await context.CharacterNameExistsAsync(name).ConfigureAwait(false))
            {
                return name;
            }
        }

        return null;
    }

    private async ValueTask<bool> TryCreateAsync(IPlayerContext context, Account account, BotNameGenerator names, CharacterClass characterClass, byte slot, BotStartupProfile profile, bool isSupporter)
    {
        var home = characterClass.HomeMap!;
        if (home.ExitGates.Where(x => x.IsSpawnGate).ToList().SelectRandom(this._random) is not { } gate
            || (await gameContext.GetMapAsync(home).ConfigureAwait(false))?.Terrain.RandomWalkableCoordinate(new TileArea(gate.X1, gate.Y1, gate.X2, gate.Y2), this._random) is not { } position)
        {
            this._logger.LogError("There is no place for new bots on the map {Map}.", home.Number);
            return false;
        }

        if (await this.FindNameAsync(context, names, characterClass.Number, isSupporter).ConfigureAwait(false) is not { } name)
        {
            this._logger.LogError("There is no free name for a new bot.");
            return false;
        }

        var level = profile.GetLevel(this._random);
        if (level >= ClassEvolutionLevel
            && characterClass.NextGenerationClass is { IsActive: true, IsMasterClass: false } next
            && gameContext.CharacterRules.IsClassAllowed(gameContext.Realm, next))
        {
            characterClass = next;
        }

        var character = CreateCharacterAction.Create(context, gameContext.Clock.UtcNow, name, characterClass, slot);
        (character.CurrentMap, character.PositionX, character.PositionY) = (home, position.X, position.Y);
        this.Develop(context, character, characterClass, profile, level);
        account.Characters.Add(character);
        return true;
    }

    /// <summary>Gives a character its level, its resets, its points and its items.</summary>
    private void Develop(IContext context, Character character, CharacterClass characterClass, BotStartupProfile profile, int level)
    {
        var resets = this.GetResetConfiguration() is null ? 0 : profile.GetResets(this._random);
        this.SetValue(context, character, Stats.Level, level);
        character.Experience = gameContext.Leveling.GetExperienceOfLevel(level, false);
        if (resets > 0)
        {
            this.SetValue(context, character, Stats.Resets, resets);
        }

        var points = this.GetPoints(character, level, resets);
        var build = BotBuild.Get(character.Name, characterClass.Number);
        var gear = new BotStarterGear(gameContext.Configuration, gameContext.ItemStatSettings, characterClass, level, points);
        foreach (var item in gear.Select(build, profile.StarterItemLevel, profile.EquipStarterArmor))
        {
            var stored = context.CreateNew<Item>();
            stored.AssignValues(item);
            stored.ItemSlot = item.ItemSlot;
            character.Inventory!.Items.Add(stored);
        }

        var stats = characterClass.StatAttributes.Where(x => x is { IncreasableByPlayer: true, Attribute: not null }).ToDictionary(x => x.Attribute!);
        var capacities = build.Weights.Select(x => x.Stat).Union(gear.Minimums.Keys).ToDictionary(x => x, x => stats.TryGetValue(x, out var stat) ? this.GetCapacity(character.Name, stat) : 0);
        foreach (var (stat, amount) in BotProgression.SplitPoints(points, build.Weights, new Dictionary<AttributeDefinition, int>(), capacities, gear.Minimums))
        {
            this.SetValue(context, character, stat, stats[stat].BaseValue + amount);
            points -= amount;
        }

        character.LevelUpPoints = points;
    }

    private void SetValue(IContext context, Character character, AttributeDefinition definition, float value)
    {
        if (character.Attributes.FirstOrDefault(x => x.Definition == definition) is { } known)
        {
            known.Value = value;
        }
        else
        {
            character.Attributes.Add(context.CreateNew<StatAttribute>(gameContext.Configuration.Attributes.FirstOrDefault(x => x == definition) ?? definition, value));
        }
    }

    private int GetCapacity(string name, StatAttributeDefinition stat)
    {
        var maximum = stat.Attribute!.MaximumValue is { } value and < int.MaxValue ? (int)value : int.MaxValue;
        if (stat.Attribute == Stats.BaseVitality && this.GetResetConfiguration() is not null)
        {
            maximum = Math.Min(maximum, BotBuild.GetVitalityTarget(name));
        }

        return Math.Max(0, maximum - (int)stat.BaseValue);
    }

    /// <summary>Gets all points which a character would have got on its way.</summary>
    /// <remarks>Unconfirmed: if the points of a reset aren't instead of the earlier ones, those of all resets count, but not those of the levels before.</remarks>
    private int GetPoints(Character character, int level, int resets)
    {
        var inventory = new InventoryStorage(character.Inventory!, 0);
        using var attributes = new ItemAwareAttributeSystem(null, character, gameContext.Configuration, inventory, gameContext.ItemPowerUpFactory, this._logger);
        var points = (level - 1L) * (int)attributes[Stats.PointsPerLevelUp];
        if (resets > 0 && this.GetResetConfiguration() is { } settings)
        {
            var perReset = (int)attributes[Stats.PointsPerReset];
            var first = settings is { ResetStats: true, ReplacePointsPerReset: true } ? resets : 1;
            points += Enumerable.Range(first, resets - first + 1).Sum(x => (long)ResetProgressionCalculator.GetGrantedPoints(settings, x, perReset));
        }

        return (int)Math.Clamp(points, 0, int.MaxValue);
    }

    private ResetConfiguration? GetResetConfiguration() => new FeaturePlugInContainer(gameContext.PlugInManager).GetPlugIn<ResetFeaturePlugIn>()?.Configuration;
}
