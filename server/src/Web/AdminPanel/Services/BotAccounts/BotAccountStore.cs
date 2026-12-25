// <copyright file="BotAccountStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services.BotAccounts;

using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// Makes the accounts for the test with real accounts, reads what is saved of them, and removes them.
/// </summary>
/// <remarks>
/// Their names are written down before they are made. So they can be removed after a crash, too, and the accounts which
/// the host made with the test tools stay. An account without the mark in its mail address is never removed: its name was
/// taken by somebody else.
/// </remarks>
/// <param name="persistence">The data of this season.</param>
/// <param name="sharedPersistence">The accounts of all seasons.</param>
/// <param name="loginServer">Knows who is signed in.</param>
/// <param name="finalDeletion">Removes an account from all seasons; <c>null</c> when the data is only in memory.</param>
/// <param name="registerPath">The file with the names; <c>null</c> for the usual one.</param>
internal sealed class BotAccountStore(
    IPersistenceContextProvider persistence,
    ISharedPersistenceContextProvider? sharedPersistence,
    ILoginServer? loginServer,
    IFinalAccountDeletion? finalDeletion,
    string? registerPath = null)
{
    /// <summary>The end of the mail address of every account made here.</summary>
    internal const string Mark = "@bot-test.invalid";

    /// <summary>The Chaos Goblin.</summary>
    internal const short ChaosGoblin = 238;

    /// <summary>The vault keeper.</summary>
    internal const short VaultKeeper = 240;

    /// <summary>The mix of the ticket for the Devil Square. All seasons have it.</summary>
    internal const byte TicketMix = 2;

    /// <summary>What each of them has in its bag at first.</summary>
    internal static readonly (byte Group, short Number, byte Level)[] StartItems =
    [
        (13, 8, 2), // Ring of Ice
        (14, 13, 0), // Jewel of Bless
        (14, 14, 0), // Jewel of Soul
        (14, 17, 1), // Devil's Eye
        (14, 18, 1), // Devil's Key
        (12, 15, 0), // Jewel of Chaos
    ];

    private const string NameAlphabet = "abcdefghjkmnpqrstuvwxyz23456789";

    private readonly string _registerPath = registerPath
        ?? Path.Combine(Path.GetDirectoryName(TestAccountRegistry.ResolveDefaultPath(AppContext.BaseDirectory))!, "test-bot-accounts.json");

    private readonly ISharedPersistenceContextProvider? _shared =
        sharedPersistence is not null && SharedPersistenceResolver.IsSeparateProvider(persistence, sharedPersistence) ? sharedPersistence : null;

    /// <summary>Gets or sets how long to wait until the server has signed an account off.</summary>
    internal static TimeSpan SignOffTime { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Makes accounts with one character each, next to the Chaos Goblin and the vault keeper.
    /// </summary>
    /// <param name="configuration">The game settings.</param>
    /// <param name="count">How many.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The accounts.</returns>
    public async Task<IReadOnlyList<BotTestAccount>> CreateAsync(GameConfiguration configuration, int count, CancellationToken cancellationToken)
    {
        var (map, x, y) = FindPlace(configuration)
            ?? throw new BotAccountTestException("No map has the Chaos Goblin next to a vault keeper.", "Không có bản đồ nào có Yêu Tinh Hỗn Nguyên đứng gần NPC giữ kho.");
        var characterClass = configuration.CharacterClasses.FirstOrDefault(c => c is { Number: 16, CanGetCreated: true }) ?? configuration.CharacterClasses.First(c => c.CanGetCreated);
        var accounts = new List<BotTestAccount>();
        using var context = persistence.CreateNewPlayerContext(configuration);
        using var shared = this._shared?.CreateSharedPlayerContext(configuration);
        while (accounts.Count < count)
        {
            var name = "qb" + RandomNumberGenerator.GetString(NameAlphabet, 8);
            if (await context.GetAccountByLoginNameAsync(name, cancellationToken).ConfigureAwait(false) is null
                && (shared is null || await shared.GetAccountByLoginNameAsync(name, cancellationToken).ConfigureAwait(false) is null))
            {
                accounts.Add(new(name, RandomNumberGenerator.GetString(NameAlphabet, 14), name));
            }
        }

        this.Register([.. this.GetRegistered(), .. accounts.Select(a => a.LoginName)]);
        TestAccountRegistry.Register(accounts.Select(a => a.LoginName));
        foreach (var item in accounts)
        {
            if (shared is not null)
            {
                FillAccount(shared.CreateNew<Account>(), item);
            }

            var account = context.CreateNew<Account>();
            FillAccount(account, item);
            account.Vault = context.CreateNew<ItemStorage>();
            var character = CreateCharacter(context, configuration, characterClass, item.CharacterName, map, x, y);
            account.Characters.Add(character);
            context.FillVitalAttributes(account, character, configuration);
        }

        if ((shared is not null && !await shared.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
            || !await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            throw new BotAccountTestException("The test accounts couldn't be saved.", "Không lưu được tài khoản thử.");
        }

        return accounts;
    }

    /// <summary>
    /// Reads what is saved of an account.
    /// </summary>
    /// <param name="configuration">The game settings.</param>
    /// <param name="account">The account.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What it owns.</returns>
    public async Task<BotAccountBelongings> ReadAsync(GameConfiguration configuration, BotTestAccount account, CancellationToken cancellationToken)
    {
        using var context = persistence.CreateNewPlayerContext(configuration);
        var saved = await context.GetAccountByLoginNameAsync(account.LoginName, cancellationToken).ConfigureAwait(false);
        var character = saved?.Characters.FirstOrDefault(c => c.Name == account.CharacterName);
        if (saved?.Vault is null || character?.Inventory is null)
        {
            throw new BotAccountTestException("A test account isn't in the saved data.", "Không thấy tài khoản thử trong dữ liệu đã lưu.");
        }

        return new(
            [.. character.Inventory.Items.Select(BotAccountItem.From).OrderBy(i => i.Slot)],
            character.Inventory.Money,
            [.. saved.Vault.Items.Select(BotAccountItem.From).OrderBy(i => i.Slot)],
            saved.Vault.Money);
    }

    /// <summary>
    /// Removes every account which was made here and is still there.
    /// </summary>
    /// <param name="configuration">The game settings.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>How many couldn't be removed; they are tried again next time.</returns>
    public async Task<int> RemoveAllAsync(GameConfiguration configuration, CancellationToken cancellationToken)
    {
        var left = new List<string>();
        var names = this.GetRegistered();
        foreach (var name in names)
        {
            if (!await this.TryRemoveAsync(configuration, name, cancellationToken).ConfigureAwait(false))
            {
                left.Add(name);
            }
        }

        if (names.Count > left.Count)
        {
            TestAccountRegistry.Unregister(names.Except(left));
            this.Register(left);
        }

        return left.Count;
    }

    /// <summary>
    /// Finds a place from which the Chaos Goblin and a vault keeper are both in sight.
    /// </summary>
    /// <param name="configuration">The game settings.</param>
    /// <returns>The place.</returns>
    internal static (GameMapDefinition Map, byte X, byte Y)? FindPlace(GameConfiguration configuration)
    {
        foreach (var map in configuration.Maps.Where(m => m.TerrainData is not null).OrderBy(m => m.Number))
        {
            var goblins = map.MonsterSpawns.Where(s => s.MonsterDefinition?.Number == ChaosGoblin).ToList();
            var keepers = map.MonsterSpawns.Where(s => s.MonsterDefinition?.Number == VaultKeeper).ToList();
            foreach (var goblin in goblins)
            {
                foreach (var keeper in keepers.Where(k => Math.Abs(k.X1 - goblin.X1) <= 12 && Math.Abs(k.Y1 - goblin.Y1) <= 12))
                {
                    var terrain = new GameMapTerrain(map);
                    var (middleX, middleY) = ((goblin.X1 + keeper.X1) / 2, (goblin.Y1 + keeper.Y1) / 2);
                    var place = (from x in Enumerable.Range(Math.Max(0, middleX - 6), 13)
                                 from y in Enumerable.Range(Math.Max(0, middleY - 6), 13)
                                 where x < 256 && y < 256 && terrain.WalkMap[x, y] && terrain.SafezoneMap[x, y]
                                 orderby Math.Abs(x - middleX) + Math.Abs(y - middleY)
                                 select ((byte X, byte Y)?)((byte)x, (byte)y)).FirstOrDefault();
                    if (place is { } found)
                    {
                        return (map, found.X, found.Y);
                    }
                }
            }
        }

        return null;
    }

    /// <summary>Gets the names which are written down.</summary>
    /// <returns>The names.</returns>
    internal IReadOnlyList<string> GetRegistered()
        => File.Exists(this._registerPath) ? JsonSerializer.Deserialize<List<string>>(File.ReadAllText(this._registerPath)) ?? [] : [];

    private static void FillAccount(Account account, BotTestAccount item)
    {
        account.LoginName = item.LoginName;
        account.PasswordHash = BCrypt.Net.BCrypt.HashPassword(item.Password);
        account.EMail = item.LoginName + Mark;
        account.State = AccountState.Normal;
        account.RegistrationDate = DateTime.UtcNow;
    }

    private static Character CreateCharacter(IContext context, GameConfiguration configuration, CharacterClass characterClass, string name, GameMapDefinition map, byte x, byte y)
    {
        var character = context.CreateNew<Character>();
        character.Name = name;
        context.InitializeNewCharacter(character, characterClass);
        character.CurrentMap = map;
        character.PositionX = x;
        character.PositionY = y;
        character.Inventory!.Money = 5_000_000;
        var slot = (byte)(BotAccountClient.FirstBagSlot + BotAccountClient.BagSize - StartItems.Length);
        foreach (var start in StartItems)
        {
            var definition = configuration.Items.FirstOrDefault(i => i.Group == start.Group && i.Number == start.Number)
                ?? throw new BotAccountTestException($"The item {start.Group}:{start.Number} isn't in the game settings.", $"Cài đặt game không có món đồ {start.Group}:{start.Number}.");
            var item = context.CreateNew<Item>();
            item.Definition = definition;
            item.Level = start.Level;
            item.ItemSlot = slot++;
            item.SetFullDurability();
            character.Inventory.Items.Add(item);
        }

        return character;
    }

    private async Task<bool> TryRemoveAsync(GameConfiguration configuration, string name, CancellationToken cancellationToken)
    {
        if (!await this.WaitForSignOffAsync(name, cancellationToken).ConfigureAwait(false))
        {
            return false;
        }

        var hasOwner = false;
        foreach (var isShared in (bool[])[true, false])
        {
            if (isShared && this._shared is null)
            {
                continue;
            }

            using var context = isShared ? this._shared!.CreateSharedPlayerContext(configuration) : persistence.CreateNewPlayerContext(configuration);
            if (await context.GetAccountByLoginNameAsync(name, cancellationToken).ConfigureAwait(false) is not { } account)
            {
                continue;
            }

            if (account.EMail?.EndsWith(Mark, StringComparison.Ordinal) != true)
            {
                hasOwner = true;
                break;
            }

            if (finalDeletion is null)
            {
                await context.DeleteAsync(account).ConfigureAwait(false);
            }
            else
            {
                account.State = AccountState.Banned; // only a locked account can be deleted for good
            }

            if (!await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
            {
                return false;
            }
        }

        return hasOwner
            || finalDeletion is null
            || (await finalDeletion.DeleteAsync(name, cancellationToken).ConfigureAwait(false)).Obstacle is null;
    }

    private async Task<bool> WaitForSignOffAsync(string name, CancellationToken cancellationToken)
    {
        var end = DateTime.UtcNow + SignOffTime;
        while (loginServer is not null && (await loginServer.GetSnapshotAsync().ConfigureAwait(false)).Keys.Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            if (DateTime.UtcNow > end)
            {
                return false;
            }

            await Task.Delay(250, cancellationToken).ConfigureAwait(false);
        }

        return true;
    }

    private void Register(IReadOnlyCollection<string> names)
    {
        if (names.Count == 0)
        {
            File.Delete(this._registerPath);
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(this._registerPath)!);
        var temporary = this._registerPath + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(names));
        File.Move(temporary, this._registerPath, overwrite: true);
    }
}
