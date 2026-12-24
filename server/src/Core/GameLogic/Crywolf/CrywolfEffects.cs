// <copyright file="CrywolfEffects.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Crywolf;

using HNMO.GameLogic.NPC;
using HNMO.GameLogic.Views.World;

/// <summary>Shows the effects on the altars and the characters to everybody who sees them, also to those who come later.</summary>
internal sealed class CrywolfEffects
{
    private readonly Dictionary<NonPlayerCharacter, Shown> _shown = [];

    /// <summary>Shows the present effects. What had one before and isn't named any more loses it.</summary>
    /// <param name="effects">The effects.</param>
    /// <returns>The task.</returns>
    public async ValueTask UpdateAsync(IReadOnlyDictionary<NonPlayerCharacter, CrywolfEffect> effects)
    {
        foreach (var (npc, old) in this._shown.Where(x => !effects.ContainsKey(x.Key)).ToList())
        {
            this._shown.Remove(npc);
            await ChangeAsync(npc, old, CrywolfEffect.None).ConfigureAwait(false);
        }

        foreach (var (npc, effect) in effects)
        {
            this._shown[npc] = await ChangeAsync(npc, this._shown.GetValueOrDefault(npc) ?? new(effect, []), effect).ConfigureAwait(false);
        }
    }

    private static async ValueTask<Shown> ChangeAsync(NonPlayerCharacter npc, Shown old, CrywolfEffect effect)
    {
        var observers = await npc.GetObserversAsync().ConfigureAwait(false);
        foreach (var observer in observers)
        {
            var isKnown = old.Observers.Contains(observer);
            if (isKnown && old.Effect != effect)
            {
                Show(observer, npc, old.Effect, false);
            }

            if (effect != CrywolfEffect.None && (!isKnown || old.Effect != effect))
            {
                Show(observer, npc, effect, true);
            }
        }

        return new(effect, [.. observers]);
    }

    private static void Show(IWorldObserver observer, NonPlayerCharacter npc, CrywolfEffect effect, bool isActive)
        => (observer as Player)?.Show<ICrywolfEventViewPlugIn>(x => x.ShowEffectAsync(npc, effect, isActive));

    private sealed record Shown(CrywolfEffect Effect, HashSet<IWorldObserver> Observers);
}
