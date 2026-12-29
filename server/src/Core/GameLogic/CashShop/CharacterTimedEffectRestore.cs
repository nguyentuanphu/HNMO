// <copyright file="CharacterTimedEffectRestore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.CashShop;

using HNMO.DataModel.Entities;

/// <summary>Restores persisted character timed effects onto a player's active magic effect list at login.</summary>
public static class CharacterTimedEffectRestore
{
    /// <summary>Restores non-expired <see cref="Character.TimedEffects"/> ordered by <see cref="CharacterTimedEffect.IsPurchased"/> descending, then <see cref="CharacterTimedEffect.ExpiresAtUtc"/> ascending.</summary>
    /// <param name="player">The entering player.</param>
    /// <param name="utcNow">The current timestamp (normalized to UTC).</param>
    /// <returns>The number of active effects restored.</returns>
    public static async ValueTask<int> RestoreOnLoginAsync(Player player, DateTime utcNow)
    {
        if (player.SelectedCharacter is not { } character)
        {
            return 0;
        }

        var nowUtc = NormalizeUtc(utcNow);
        var definitions = player.GameContext.Configuration.MagicEffects.ToDictionary(x => x.Number);
        var pending = character.TimedEffects
            .Select(row => (Row: row, ExpiresAtUtc: NormalizeUtc(row.ExpiresAtUtc)))
            .Where(x => x.ExpiresAtUtc > nowUtc)
            .OrderByDescending(x => x.Row.IsPurchased)
            .ThenBy(x => x.ExpiresAtUtc)
            .ToList();

        var restored = 0;
        var restoredSubTypes = new HashSet<byte>();
        foreach (var (row, expiresAtUtc) in pending)
        {
            if (!definitions.TryGetValue(row.EffectNumber, out var definition)
                || (definition.SubType != 0 && restoredSubTypes.Contains(definition.SubType)))
            {
                continue;
            }

            var remaining = expiresAtUtc - nowUtc;
            var effect = player.CreateOwnEffect(definition, remaining);
            if (effect is null)
            {
                continue;
            }

            effect.KeepsAcrossLogout = true;
            effect.IsPurchased = row.IsPurchased;
            effect.ExpiresAtUtc = expiresAtUtc;
            await player.MagicEffectList.AddEffectAsync(effect).ConfigureAwait(false);
            if (definition.SubType != 0)
            {
                restoredSubTypes.Add(definition.SubType);
            }

            restored++;
        }

        return restored;
    }

    /// <summary>Synchronously copies active <see cref="MagicEffect.KeepsAcrossLogout"/> timed effects onto <see cref="Character.TimedEffects"/> for normal saves.</summary>
    /// <param name="player">The player being saved.</param>
    /// <param name="utcNow">The current timestamp (normalized to UTC).</param>
    /// <returns>The number of active effects synced.</returns>
    public static int SyncActiveEffects(Player player, DateTime utcNow)
        => SyncActiveEffectsCore(player, NormalizeUtc(utcNow), out _);

    /// <summary>Persists all active <see cref="MagicEffect.KeepsAcrossLogout"/> timed effects onto <see cref="Character.TimedEffects"/> and prunes expired rows.</summary>
    /// <param name="player">The departing player.</param>
    /// <param name="utcNow">The current timestamp (normalized to UTC).</param>
    /// <returns>The number of active effects saved.</returns>
    public static async ValueTask<int> SaveActiveEffectsAsync(Player player, DateTime utcNow)
    {
        if (player.SelectedCharacter is not { } character)
        {
            return 0;
        }

        var nowUtc = NormalizeUtc(utcNow);
        var saved = SyncActiveEffectsCore(player, nowUtc, out var savedIds);

        foreach (var expired in character.TimedEffects.Where(x => !savedIds.Contains(x.EffectNumber) && NormalizeUtc(x.ExpiresAtUtc) <= nowUtc).ToList())
        {
            character.TimedEffects.Remove(expired);
            await player.PersistenceContext.DeleteAsync(expired).ConfigureAwait(false);
        }

        return saved;
    }

    /// <summary>Normalizes a <see cref="DateTime"/> to <see cref="DateTimeKind.Utc"/>.</summary>
    /// <param name="value">The timestamp to normalize.</param>
    /// <returns>The UTC timestamp.</returns>
    internal static DateTime NormalizeUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc),
    };

    private static int SyncActiveEffectsCore(Player player, DateTime nowUtc, out HashSet<short> savedIds)
    {
        savedIds = [];
        if (player.SelectedCharacter is not { } character)
        {
            return 0;
        }

        var saved = 0;
        foreach (var effect in player.MagicEffectList.ActiveEffects)
        {
            if (!effect.KeepsAcrossLogout || !effect.HasEnd)
            {
                continue;
            }

            var expiresAtUtc = effect.ExpiresAtUtc is { } explicitExpiry
                ? NormalizeUtc(explicitExpiry)
                : nowUtc + effect.Duration;
            if (expiresAtUtc <= nowUtc)
            {
                continue;
            }

            var row = character.TimedEffects.FirstOrDefault(x => x.EffectNumber == effect.Id);
            if (row is null)
            {
                row = player.PersistenceContext.CreateNew<CharacterTimedEffect>();
                row.EffectNumber = effect.Id;
                character.TimedEffects.Add(row);
            }

            row.ExpiresAtUtc = expiresAtUtc;
            row.IsPurchased = effect.IsPurchased;
            savedIds.Add(effect.Id);
            saved++;
        }

        return saved;
    }
}
