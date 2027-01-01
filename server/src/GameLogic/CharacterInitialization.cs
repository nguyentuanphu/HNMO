// <copyright file="CharacterInitialization.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Text.RegularExpressions;
using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.Discord;
using HNMO.Persistence;

/// <summary>
/// Initializes the data of newly created characters, so that they are playable right away.
/// </summary>
/// <remarks>
/// It's shared by every place which creates characters - the character creation in the game,
/// the bots and the admin panel - so that they all end up with the same data.
/// </remarks>
public static class CharacterInitialization
{
    /// <summary>
    /// Determines whether the name is valid for a character, according to the <see cref="GameConfiguration.CharacterNameRegex"/>.
    /// </summary>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="name">The name of the character.</param>
    /// <returns><c>true</c>, if the name is valid; otherwise, <c>false</c>.</returns>
    public static bool IsValidCharacterName(this GameConfiguration configuration, string name)
    {
        return IsValidCharacterName(name, configuration.CharacterNameRegex);
    }

    /// <summary>
    /// Determines whether the name is valid for a character, according to a regular expression.
    /// The prefix of bridged chat senders is never allowed, whatever the regular expression allows,
    /// so that a character can't be mistaken for a Discord user.
    /// </summary>
    /// <param name="name">The name of the character.</param>
    /// <param name="nameRegex">The regular expression, see <see cref="GameConfiguration.CharacterNameRegex"/>.</param>
    /// <returns><c>true</c>, if the name is valid; otherwise, <c>false</c>.</returns>
    public static bool IsValidCharacterName(string name, string? nameRegex)
    {
        if (!BridgedChatSender.IsAllowedInCharacterName(name))
        {
            return false;
        }

        return string.IsNullOrWhiteSpace(nameRegex) || Regex.IsMatch(name, nameRegex);
    }

    private sealed class RefCountedLock
    {
        public System.Threading.SemaphoreSlim Gate { get; } = new(1, 1);

        public int RefCount { get; set; }
    }

    private sealed class AccountSlotLockLease(Guid accountId, RefCountedLock entry) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (this._disposed)
            {
                return;
            }

            this._disposed = true;
            entry.Gate.Release();
            lock (AccountSlotLocksGuard)
            {
                entry.RefCount--;
                if (entry.RefCount <= 0)
                {
                    AccountSlotLocks.Remove(accountId);
                }
            }
        }
    }

    private static readonly object AccountSlotLocksGuard = new();
    private static readonly Dictionary<Guid, RefCountedLock> AccountSlotLocks = new();

    /// <summary>
    /// Acquires the process-wide per-account lock shared by game-server and admin-panel character creation
    /// so both read persisted slots and allocate the next free slot without racing. Removes the lock entry
    /// once no callers hold or wait on it.
    /// </summary>
    /// <param name="accountId">The account identifier.</param>
    /// <param name="cancellationToken">Optional cancellation token.</param>
    /// <returns>A disposable lease that releases the lock and prunes unused entries.</returns>
    public static async ValueTask<IDisposable> AcquireAccountSlotLockAsync(Guid accountId, System.Threading.CancellationToken cancellationToken = default)
    {
        RefCountedLock entry;
        lock (AccountSlotLocksGuard)
        {
            if (!AccountSlotLocks.TryGetValue(accountId, out entry!))
            {
                entry = new RefCountedLock();
                AccountSlotLocks[accountId] = entry;
            }

            entry.RefCount++;
        }

        try
        {
            await entry.Gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            return new AccountSlotLockLease(accountId, entry);
        }
        catch
        {
            lock (AccountSlotLocksGuard)
            {
                entry.RefCount--;
                if (entry.RefCount <= 0)
                {
                    AccountSlotLocks.Remove(accountId);
                }
            }

            throw;
        }
    }

    /// <summary>
    /// Gets the first character slot of the account which isn't used by a character.
    /// </summary>
    /// <param name="account">The account.</param>
    /// <param name="configuration">The game configuration, which defines the available slots.</param>
    /// <returns>The free slot; or <c>null</c>, if all slots are used.</returns>
    public static byte? GetFreeCharacterSlot(this Account account, GameConfiguration configuration)
        => GetFreeCharacterSlot(account.Characters.Select(c => c.CharacterSlot), configuration);

    /// <summary>
    /// Gets the first free character slot in <c>[0, configuration.MaximumCharactersPerAccount)</c> not present in <paramref name="usedSlots"/>.
    /// </summary>
    /// <param name="usedSlots">The slots already occupied.</param>
    /// <param name="configuration">The game configuration defining <see cref="GameConfiguration.MaximumCharactersPerAccount"/>.</param>
    /// <returns>The lowest free slot; or <c>null</c> when every allowed slot is used.</returns>
    public static byte? GetFreeCharacterSlot(IEnumerable<byte> usedSlots, GameConfiguration configuration)
    {
        var maxSlots = Math.Max(0, (int)configuration.MaximumCharactersPerAccount);
        if (maxSlots <= 0)
        {
            return null;
        }

        var used = new HashSet<int>();
        foreach (var slot in usedSlots)
        {
            used.Add(slot);
        }

        for (var slot = 0; slot < maxSlots && slot <= byte.MaxValue; slot++)
        {
            if (!used.Contains(slot))
            {
                return (byte)slot;
            }
        }

        return null;
    }

    /// <summary>
    /// Initializes a newly created character of the specified class: its stat attributes with the
    /// base values of the class, the home map with a random spawn position, an empty inventory and
    /// the default key configuration.
    /// </summary>
    /// <param name="context">The persistence context which creates the dependent objects.</param>
    /// <param name="character">The new character.</param>
    /// <param name="characterClass">The class of the character.</param>
    public static void InitializeNewCharacter(this IContext context, Character character, CharacterClass characterClass)
    {
        character.CharacterClass = characterClass;
        character.CreateDate = DateTime.UtcNow;
        character.KeyConfiguration = CreateDefaultKeyConfiguration();

        // Distinct, because a character class may define the same stat attribute more than once (data
        // which got duplicated by an update); a character must never hold an attribute twice.
        foreach (var attribute in characterClass.StatAttributes
                     .DistinctBy(a => a.Attribute)
                     .Where(a => character.Attributes.All(existing => existing.Definition != a.Attribute))
                     .Select(a => context.CreateNew<StatAttribute>(a.Attribute, a.BaseValue)))
        {
            character.Attributes.Add(attribute);
        }

        character.CurrentMap = characterClass.HomeMap;
        if (character.CurrentMap?.ExitGates.Where(g => g.IsSpawnGate).SelectRandom() is { } spawnGate)
        {
            var spawnPoint = spawnGate.GetRandomWalkablePoint();
            character.PositionX = spawnPoint.X;
            character.PositionY = spawnPoint.Y;
        }

        character.Inventory ??= context.CreateNew<ItemStorage>();
    }

    /// <summary>
    /// Fills a newly created character's vital attributes (HP, MP, SD, AG) to their computed maximums
    /// so brand-new level 1 characters start at 100% full health instead of e.g. 60/61.
    /// </summary>
    /// <param name="context">The persistence context.</param>
    /// <param name="account">The owning account.</param>
    /// <param name="character">The newly created character.</param>
    /// <param name="configuration">The game configuration.</param>
    public static void FillVitalAttributes(this IContext context, Account account, Character character, GameConfiguration configuration)
    {
        using var attributes = new ItemAwareAttributeSystem(account, character, configuration);
        SetToMax(context, character, Stats.CurrentHealth, attributes[Stats.MaximumHealth]);
        SetToMax(context, character, Stats.CurrentMana, attributes[Stats.MaximumMana]);
        SetToMax(context, character, Stats.CurrentShield, attributes[Stats.MaximumShield]);
        SetToMax(context, character, Stats.CurrentAbility, attributes[Stats.MaximumAbility]);
    }

    private static void SetToMax(IContext context, Character character, AttributeDefinition currentDef, float maxValue)
    {
        if (maxValue <= 0)
        {
            return;
        }

        var existing = character.Attributes.FirstOrDefault(a => a.Definition == currentDef);
        if (existing is not null)
        {
            existing.Value = maxValue;
        }
        else
        {
            character.Attributes.Add(context.CreateNew<StatAttribute>(currentDef, maxValue));
        }
    }

    /// <summary>
    /// Creates the default key configuration for a newly created character.
    /// </summary>
    /// <returns>The default key configuration.</returns>
    /// <remarks>
    /// The key configuration is an opaque blob which is interpreted by the game client. Within it,
    /// the potion quick-slots Q, W, E and R are stored as offsets into the potion item group, at
    /// byte indices 21 (Q), 22 (W), 23 (E) and 25 (R). We bind Q to the healing potion and W to the
    /// mana potion; E and R stay unbound. An all-zero configuration would otherwise make the client
    /// bind offset 0 (the apple, which it treats as a healing item) to all four slots, so each one
    /// would act as a health potion.
    /// </remarks>
    public static byte[] CreateDefaultKeyConfiguration()
    {
        const byte healingPotion = 1;
        const byte manaPotion = 4;
        const byte unbound = 0xFF;

        var keyConfiguration = new byte[30];
        keyConfiguration[21] = healingPotion; // Q
        keyConfiguration[22] = manaPotion; // W
        keyConfiguration[23] = unbound; // E
        keyConfiguration[25] = unbound; // R
        return keyConfiguration;
    }
}
