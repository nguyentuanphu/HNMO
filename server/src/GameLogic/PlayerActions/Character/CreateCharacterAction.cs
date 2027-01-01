// <copyright file="CreateCharacterAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Character;

using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.BannedWords;
using HNMO.GameLogic.Views.Character;
using HNMO.Persistence;

/// <summary>
/// Action to create a new character in the character selection screen.
/// </summary>
public class CreateCharacterAction
{
    /// <summary>
    /// Tries to create a new character.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="characterName">Name of the character.</param>
    /// <param name="characterClassId">The character class identifier.</param>
    public async ValueTask CreateCharacterAsync(Player player, string characterName, int characterClassId)
    {
        using var loggerScope = player.Logger.BeginScope(this.GetType());
        if (player.PlayerState.CurrentState != PlayerState.CharacterSelection)
        {
            player.Logger.LogError($"Account {player.Account!.LoginName} not in the right state, but {player.PlayerState.CurrentState}.");
            return;
        }

        var characterClass = player.GameContext.Configuration.CharacterClasses.FirstOrDefault(c => c.Number == characterClassId);
        if (characterClass is not null)
        {
            var character = await this.CreateCharacterAsync(player, characterName, characterClass).ConfigureAwait(false);
            if (character != null)
            {
                if (player.Account is not ({ IsBot: true } or { IsTemplate: true }))
                {
                    HubStatistics.NoteNewCharacter();
                }

                await player.InvokeViewPlugInAsync<IShowCreatedCharacterPlugIn>(p => p.ShowCreatedCharacterAsync(character)).ConfigureAwait(false);
                return;
            }
        }

        await player.InvokeViewPlugInAsync<IShowCharacterCreationFailedPlugIn>(p => p.ShowCharacterCreationFailedAsync()).ConfigureAwait(false);
    }

    /// <summary>
    /// Tells whether the account may create a character of the class: the class needs no level, or it was unlocked
    /// for the account, or a character of the account has the level already (characters which reached it before the
    /// unlock existed never level up to it again).
    /// </summary>
    /// <param name="account">The account.</param>
    /// <param name="characterClass">The character class.</param>
    /// <returns><see langword="true"/> if the class can be created.</returns>
    internal static bool IsClassAvailable(DataModel.Entities.Account account, CharacterClass characterClass)
    {
        if (characterClass.LevelRequirementByCreation <= 0
            || account.UnlockedCharacterClasses.Any(c => c.Number == characterClass.Number))
        {
            return true;
        }

        return account.Characters.Any(c => c.Attributes.FirstOrDefault(a => a.Definition?.Id == Stats.Level.Id)?.Value >= characterClass.LevelRequirementByCreation);
    }

    /// <summary>
    /// The flags of the classes which the account may create, for the character list: the client offers exactly the
    /// classes which the creation accepts.
    /// </summary>
    /// <param name="account">The account.</param>
    /// <param name="configuration">The game configuration.</param>
    /// <returns>The combined <see cref="CharacterClass.CreationAllowedFlag"/>s.</returns>
    public static byte GetCreationFlags(DataModel.Entities.Account account, GameConfiguration configuration)
        => configuration.CharacterClasses
            .Where(c => c.CreationAllowedFlag != 0 && IsClassInGame(c) && IsClassAvailable(account, c))
            .Aggregate((byte)0, (current, c) => (byte)(current | c.CreationAllowedFlag));

    /// <summary>
    /// Whether the class can be created on this server at all. The character starts on the home map, so that must be
    /// available in the game, too.
    /// </summary>
    private static bool IsClassInGame(CharacterClass characterClass)
        => characterClass.CanGetCreated
           && characterClass.IsActive
           && PlugIns.ClassicRules.IsClassAllowed(characterClass.Number)
           && characterClass.HomeMap is { IsActive: true } homeMap
           && PlugIns.ClassicRules.IsMapAllowed(homeMap.Number, homeMap.Discriminator);

    private async ValueTask<DataModel.Entities.Character?> CreateCharacterAsync(Player player, string name, CharacterClass characterClass)
    {
        var account = player.Account;
        if (account is null)
        {
            player.Logger.LogWarning("Account Object is null.");
            throw new ArgumentNullException(nameof(player));
        }

        player.Logger.LogDebug("Enter CreateCharacter: {0} {1} {2}", account.LoginName, name, characterClass);
        var isValidName = player.GameContext.Configuration.IsValidCharacterName(name);
        player.Logger.LogDebug("CreateCharacter: Character Name matches = {0}", isValidName);
        if (!isValidName)
        {
            return null;
        }

        if (!await BannedWordsPlugIn.IsCharacterNameAllowedAsync(player, name).ConfigureAwait(false))
        {
            return null;
        }

        if (account.Characters.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase))
            || await player.PersistenceContext.CharacterNameExistsAsync(name).ConfigureAwait(false))
        {
            await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CharacterWithNameAlreadyExists)).ConfigureAwait(false);
            return null;
        }

        if (!IsClassInGame(characterClass))
        {
            return null;
        }

        // Magic Gladiator, Dark Lord and Rage Fighter need a character of the account at a level first (220, 250,
        // 150). The class is unlocked when a character reaches it (UnlockCharacterAtLevelBase), but the creation
        // itself didn't check it, so any account could create them from the start.
        if (!IsClassAvailable(account, characterClass))
        {
            player.Logger.LogInformation("Account {account} can't create {class} yet: it needs a character of level {level}.", account.LoginName, characterClass.Name, characterClass.LevelRequirementByCreation);
            await player.ShowLocalizedBlueMessageAsync(
                nameof(PlayerMessage.CharacterClassRequiresLevelFormat),
                characterClass.Name.GetTranslation(player.Culture) ?? characterClass.Name.ValueInNeutralLanguage,
                characterClass.LevelRequirementByCreation).ConfigureAwait(false);
            return null;
        }

        var slotGate = CharacterInitialization.GetAccountSlotLock(account.GetId());
        await slotGate.WaitAsync().ConfigureAwait(false);
        DataModel.Entities.Character? character = null;
        try
        {
            var persistedSlots = await player.PersistenceContext.GetUsedCharacterSlotsAsync(account.GetId()).ConfigureAwait(false);
            var usedSlots = account.Characters.Select(c => c.CharacterSlot).Concat(persistedSlots).ToList();
            var maxSlots = player.GameContext.Configuration.MaximumCharactersPerAccount;
            var freeSlot = CharacterInitialization.GetFreeCharacterSlot(usedSlots, player.GameContext.Configuration);
            if (freeSlot is null || usedSlots.Count >= maxSlots && persistedSlots.Count >= maxSlots)
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.AccountCharacterSlotsFull)).ConfigureAwait(false);
                return null;
            }

            character = player.PersistenceContext.CreateNew<DataModel.Entities.Character>();
            character.Name = name;
            character.CharacterSlot = freeSlot.Value;
            player.PersistenceContext.InitializeNewCharacter(character, characterClass);
            account.Characters.Add(character);
            player.GameContext.PlugInManager.GetPlugInPoint<ICharacterCreatedPlugIn>()?.CharacterCreated(account, character, player.PersistenceContext, player.GameContext.Configuration, player.Logger);
            PlugIns.Arena.ArenaPlugIn.Get(player.GameContext)?.PrepareNewCharacter(character, player.GameContext.Configuration.MaximumLevel, player.GameContext.ExperienceTable);
            player.PersistenceContext.FillVitalAttributes(account, character, player.GameContext.Configuration);

            if (await player.SaveProgressAsync().ConfigureAwait(false))
            {
                // K4: the starting items exist only now that the character is saved.
                ItemTraceHelper.CommitPendingOrigins(character.Inventory?.Items);
                ItemTraceHelper.CommitPendingOrigins(account.Vault?.Items);
            }
            else
            {
                DiscardCreatedCharacter(account, player, character);
                return null;
            }
        }
        catch (Exception ex)
        {
            if (character is not null)
            {
                DiscardCreatedCharacter(account, player, character);
            }

            player.Logger.LogError(ex, "Error when trying to create character '{0}'", name);
            var message = ex.InnerException?.Message ?? ex.Message;
            if (message.Contains("ux_character_account_slot", StringComparison.OrdinalIgnoreCase))
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.AccountCharacterSlotsFull)).ConfigureAwait(false);
            }
            else if (message.Contains("IX_Character_Name", StringComparison.OrdinalIgnoreCase)
                || message.Contains("ix_character_name_lower", StringComparison.OrdinalIgnoreCase)
                || message.Contains("23505"))
            {
                await player.ShowLocalizedBlueMessageAsync(nameof(PlayerMessage.CharacterWithNameAlreadyExists)).ConfigureAwait(false);
            }

            return null;
        }
        finally
        {
            slotGate.Release();
        }

        player.Logger.LogDebug("Creating Character Complete.");
        return character;
    }

    private static void DiscardCreatedCharacter(Account account, Player player, DataModel.Entities.Character character)
    {
        ItemTraceHelper.DiscardPendingOrigins(character.Inventory?.Items);
        ItemTraceHelper.DiscardPendingOrigins(account.Vault?.Items);
        account.Characters.Remove(character);
        player.PersistenceContext.Detach(character);
    }
}