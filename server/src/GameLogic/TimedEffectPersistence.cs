// <copyright file="TimedEffectPersistence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using HNMO.GameLogic.Attributes;

/// <summary>
/// Keeps the timed effects of consumed items (elixirs, seals, scrolls) of a character across a logout and a server
/// restart, like the period items of the classic game: their end is saved as an absolute time (UTC) in
/// <see cref="Character.TimedEffects"/> and they are given back with the rest of their time when the character
/// enters the world again. The time runs on while the character is offline.
/// </summary>
/// <remarks>
/// Only effects marked with <see cref="MagicEffect.KeepsAcrossLogout"/> are kept; skill buffs end at the logout, as in
/// the classic game.
/// </remarks>
public static class TimedEffectPersistence
{
    /// <summary>
    /// A saved end which differs by less than this from the current one is left as it is, so that saving again and
    /// again doesn't move it by the rounding of the remaining time.
    /// </summary>
    private static readonly TimeSpan Tolerance = TimeSpan.FromSeconds(1);

    /// <summary>
    /// Writes the kept effects which are active on the player to the character: adds or updates their rows and removes
    /// the rows of the effects which ended, were replaced or removed.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="character">The character of the player whose effects were loaded by <see cref="RestoreAsync"/>.</param>
    /// <param name="utcNow">The current time (UTC).</param>
    /// <returns>A task.</returns>
    public static async ValueTask CaptureAsync(Player player, Character character, DateTime utcNow)
    {
        // A character which isn't backed by the persistence model (some tests use mocks) has no collection.
        if (character.TimedEffects is null)
        {
            return;
        }

        var active = player.MagicEffectList.GetActiveEffectsSnapshot()
            .Where(e => e.KeepsAcrossLogout && !e.IsDisposed && !e.IsDisposing && e.TimeLeft > TimeSpan.Zero)
            .GroupBy(e => e.Id)
            .ToDictionary(g => g.Key, g => g.First());

        foreach (var row in character.TimedEffects.ToList())
        {
            if (!active.TryGetValue(row.EffectNumber, out var effect))
            {
                character.TimedEffects.Remove(row);
                await player.PersistenceContext.DeleteAsync(row).ConfigureAwait(false);
                continue;
            }

            active.Remove(row.EffectNumber);
            var expiresAt = utcNow + effect.TimeLeft;
            if ((expiresAt - AsUtc(row.ExpiresAtUtc)).Duration() > Tolerance)
            {
                row.ExpiresAtUtc = expiresAt;
            }

            if (row.Value != effect.Value)
            {
                row.Value = effect.Value;
            }

            if (row.IsPurchased != effect.IsPurchased)
            {
                row.IsPurchased = effect.IsPurchased;
            }
        }

        foreach (var effect in active.Values)
        {
            var row = player.PersistenceContext.CreateNew<CharacterTimedEffect>();
            row.EffectNumber = effect.Id;
            row.ExpiresAtUtc = utcNow + effect.TimeLeft;
            row.Value = effect.Value;
            row.IsPurchased = effect.IsPurchased;
            character.TimedEffects.Add(row);
        }
    }

    /// <summary>
    /// Gives the saved effects of the character back to the player, each with the rest of its time, and removes the
    /// rows of the effects which ended while the character was offline or which are no longer the effect of an item.
    /// An effect which is already active isn't added a second time.
    /// </summary>
    /// <param name="player">The player who enters the world with the character.</param>
    /// <param name="character">The character.</param>
    /// <param name="utcNow">The current time (UTC).</param>
    /// <returns>A task.</returns>
    public static async ValueTask RestoreAsync(Player player, Character character, DateTime utcNow)
    {
        if (player.Attributes is not { } attributes || character.TimedEffects is null)
        {
            return;
        }

        var configuration = player.GameContext.Configuration;
        foreach (var row in character.TimedEffects.OrderByDescending(r => r.IsPurchased).ThenBy(r => r.ExpiresAtUtc).ToList())
        {
            var remaining = AsUtc(row.ExpiresAtUtc) - utcNow;
            var definition = configuration.Items
                .Select(item => item.ConsumeEffect)
                .FirstOrDefault(effect => effect is not null && effect.Number == row.EffectNumber)
                ?? configuration.MagicEffects?.FirstOrDefault(effect => effect.Number == row.EffectNumber);
            if (remaining <= TimeSpan.Zero || definition is null || IsAlreadyActive(player, definition))
            {
                if (remaining > TimeSpan.Zero && definition is not null)
                {
                    // Another effect of the same kind is active, e.g. a second session of the character restored it
                    // already: the row stays for it, and the next save writes its end again.
                    continue;
                }

                character.TimedEffects.Remove(row);
                await player.PersistenceContext.DeleteAsync(row).ConfigureAwait(false);
                continue;
            }

            var boosts = definition.PowerUpDefinitions
                .Where(def => def.Boost is not null && def.TargetAttribute is not null)
                .Select(def => new MagicEffect.ElementWithTarget(attributes.CreateElement(def), def.TargetAttribute!))
                .ToArray();
            if (boosts.Length == 0)
            {
                character.TimedEffects.Remove(row);
                await player.PersistenceContext.DeleteAsync(row).ConfigureAwait(false);
                continue;
            }

            // The whole rest of the time, also beyond the 24.8 days of one timer period: the effect re-arms its timer,
            // so the saved end isn't shortened by the next save.
            var effect = new MagicEffect(remaining, definition, boosts) { KeepsAcrossLogout = true, IsPurchased = row.IsPurchased };
            await player.MagicEffectList.AddEffectAsync(effect).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Returns the time as UTC: a character loaded from PostgreSQL gets it as local time (the JSON of the account has
    /// the time with its offset, which the deserializer converts to the local time of the process), so it has to be
    /// converted before it's compared. This is safe in the ambiguous hour when the clocks go back: a local time made
    /// from an instant keeps which of the two occurrences it is, and <see cref="DateTime.ToUniversalTime"/> uses that
    /// (tested in <c>TimedEffectTimeZoneTests</c>, which runs in a daylight saving zone on every machine, and in
    /// <c>TimedBuffRelogPostgreSqlTests</c>).
    /// </summary>
    internal static DateTime AsUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Local => value.ToUniversalTime(),
        DateTimeKind.Unspecified => DateTime.SpecifyKind(value, DateTimeKind.Utc),
        _ => value,
    };

    private static bool IsAlreadyActive(Player player, MagicEffectDefinition definition)
    {
        return player.MagicEffectList.ContainsEffect(definition.Number)
            || (definition.SubType != 0 && player.MagicEffectList.TryGetActiveEffectOfSubType(definition.SubType) is not null);
    }
}
