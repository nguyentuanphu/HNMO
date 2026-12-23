// <copyright file="CreateCharacterAction.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlayerActions.Character;

using System.Globalization;
using System.Text.RegularExpressions;
using HNMO.AttributeSystem;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.Properties;
using HNMO.GameLogic.Views.Character;
using HNMO.Pathfinding;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;
using Character = HNMO.DataModel.Entities.Character;

/// <summary>Makes a new character for the account.</summary>
public class CreateCharacterAction
{
    private const int MaximumNameLength = 10;
    private const int MaximumCharacters = 5;

    /// <summary>Checks whether an account can choose a class for a new character.</summary>
    /// <param name="account">The account.</param>
    /// <param name="characterClass">The class.</param>
    /// <returns><c>true</c> if the class needs no level, or if the account or one of its characters has reached it.</returns>
    public static bool IsAvailable(Account account, CharacterClass characterClass)
        => characterClass.LevelRequirementByCreation <= 0
            || account.UnlockedCharacterClasses.Contains(characterClass)
            || account.Characters.Any(x => x.Attributes.FirstOrDefault(stat => stat.Definition == Stats.Level)?.Value >= characterClass.LevelRequirementByCreation);

    /// <summary>Makes a character.</summary>
    /// <param name="player">The player.</param>
    /// <param name="characterName">The name.</param>
    /// <param name="characterClassId">The number of the class.</param>
    /// <returns>The task.</returns>
    /// <remarks>
    /// Unconfirmed: the character starts at a random place of a spawn gate of its first map; two draws select them. Which items and skills
    /// it gets is up to the plug-ins.
    /// </remarks>
    public ValueTask CreateCharacterAsync(Player player, string characterName, int characterClassId) => player.RunPersistenceExclusiveAsync(async () =>
    {
        if (player.PlayerState.CurrentState != PlayerState.CharacterSelection)
        {
            return;
        }

        if (await TryCreateAsync(player, characterName, characterClassId).ConfigureAwait(false) is { } character)
        {
            await player.InvokeViewPlugInAsync<IShowCreatedCharacterPlugIn>(x => x.ShowCreatedCharacterAsync(character)).ConfigureAwait(false);
        }
        else
        {
            await player.InvokeViewPlugInAsync<IShowCharacterCreationFailedPlugIn>(x => x.ShowCharacterCreationFailedAsync()).ConfigureAwait(false);
        }
    });

    private static async ValueTask<Character?> TryCreateAsync(Player player, string name, int classNumber)
    {
        var (context, configuration, rules) = (player.PersistenceContext, player.GameContext.Configuration, player.GameContext.CharacterRules);
        if (player.Account is not { } account || !IsValidName(player, name, configuration.CharacterNameRegex) || !await rules.IsNameAllowedAsync(name).ConfigureAwait(false))
        {
            return null;
        }

        if (await context.CharacterNameExistsAsync(name).ConfigureAwait(false))
        {
            player.ShowMessage(string.Format(CultureInfo.InvariantCulture, PlayerMessage.CharacterWithNameAlreadyExists, name));
            return null;
        }

        var slot = Enumerable.Range(0, Math.Min((int)configuration.MaximumCharactersPerAccount, MaximumCharacters)).Select(x => (byte)x)
            .Except(account.Characters.Select(x => x.CharacterSlot)).Cast<byte?>().FirstOrDefault();
        var realm = player.GameContext.Realm;
        if (slot is null
            || configuration.CharacterClasses.FirstOrDefault(x => x.Number == classNumber) is not { CanGetCreated: true, IsActive: true, HomeMap: { IsActive: true } home } characterClass
            || !rules.IsClassAllowed(realm, characterClass)
            || !rules.IsMapAllowed(realm, home))
        {
            return null;
        }

        if (!IsAvailable(account, characterClass))
        {
            player.ShowMessage(string.Format(CultureInfo.InvariantCulture, PlayerMessage.CharacterClassNeedsLevel, characterClass.LevelRequirementByCreation));
            return null;
        }

        if (home.ExitGates.Where(x => x.IsSpawnGate).ToList().SelectRandom(player.Random) is not { } gate
            || await player.SelectPlaceAsync(gate).ConfigureAwait(false) is not { } place)
        {
            player.Logger.LogError("There is no place for new characters on the map {Map}.", home.Number);
            return null;
        }

        var character = Create(player, name, characterClass, slot.Value, home, place.Position);
        account.Characters.Add(character);
        if (player.GameContext.PlugInManager.GetPlugInPoint<ICharacterCreatedPlugIn>() is { } plugIn)
        {
            await player.RunLoggedAsync(() => plugIn.CharacterCreatedAsync(player, character)).ConfigureAwait(false);
        }

        if (await player.SaveProgressAsync().ConfigureAwait(false))
        {
            return character;
        }

        account.Characters.Remove(character);
        await context.DeleteAsync(character).ConfigureAwait(false);
        return null;
    }

    private static Character Create(Player player, string name, CharacterClass characterClass, byte slot, GameMapDefinition map, Point position)
    {
        var context = player.PersistenceContext;
        var result = context.CreateNew<Character>();
        (result.Name, result.CharacterClass, result.CharacterSlot) = (name, characterClass, slot);
        result.CreateDate = player.GameContext.Clock.UtcNow;
        (result.CurrentMap, result.PositionX, result.PositionY) = (map, position.X, position.Y);
        result.Inventory = context.CreateNew<ItemStorage>();
        foreach (var stat in characterClass.StatAttributes)
        {
            result.Attributes.Add(context.CreateNew<StatAttribute>(stat.Attribute, stat.BaseValue));
        }

        return result;
    }

    private static bool IsValidName(Player player, string name, string? pattern)
    {
        if (name.Length is 0 or > MaximumNameLength)
        {
            return false;
        }

        try
        {
            return string.IsNullOrEmpty(pattern) || Regex.IsMatch(name, pattern, RegexOptions.None, TimeSpan.FromSeconds(1));
        }
        catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
        {
            player.Logger.LogError(ex, "The pattern for the names of characters can't be used.");
            return false;
        }
    }
}
