// <copyright file="Player.Visibility.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.AttributeSystem;
using HNMO.GameLogic.Attributes;

/// <summary>How others see a player.</summary>
public partial class Player
{
    private readonly Lock _visibilityLock = new();
    private readonly Dictionary<Disguise, (IAttributeSystem Attributes, IElement Element)> _disguises = [];

    /// <summary>What makes a player look different for others.</summary>
    internal enum Disguise
    {
        /// <summary>A game master hides.</summary>
        Hidden,

        /// <summary>The player watches a duel.</summary>
        Spectator,

        /// <summary>A game master looks like a monster.</summary>
        Skin,
    }

    /// <summary>Hides the player from the others, or shows it again. It stays hidden as long as there is a reason.</summary>
    /// <param name="reason">The reason.</param>
    /// <param name="isHidden">Whether the player is hidden for this reason.</param>
    /// <returns>The task.</returns>
    internal async ValueTask SetHiddenAsync(Disguise reason, bool isHidden)
    {
        this.SetDisguise(reason, Stats.IsInvisible, isHidden ? 1 : 0);
        if (this.CurrentMap is { } map)
        {
            await map.UpdateVisibilityAsync(this).ConfigureAwait(false);
        }
    }

    /// <summary>Lets the player look like a monster.</summary>
    /// <param name="number">The number of the monster; 0 for its own look.</param>
    /// <returns>The task.</returns>
    internal async ValueTask SetSkinAsync(short number)
    {
        void Change() => this.SetDisguise(Disguise.Skin, Stats.TransformationSkin, number);
        if (this.CurrentMap is not { } map || !await map.ReturnAsync(this, Change).ConfigureAwait(false))
        {
            Change();
        }
    }

    private void SetDisguise(Disguise kind, AttributeDefinition target, float value)
    {
        lock (this._visibilityLock)
        {
            if (this._disguises.Remove(kind, out var old))
            {
                old.Attributes.RemoveElement(old.Element, target);
            }

            if (value > 0 && this.Attributes is { } attributes)
            {
                var element = new SimpleElement(value, AggregateType.AddRaw);
                attributes.AddElement(element, target);
                this._disguises.Add(kind, (attributes, element));
            }
        }
    }
}
