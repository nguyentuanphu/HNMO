// <copyright file="GuildHostilities.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer;

using System.Collections.Concurrent;

/// <summary>Knows which guilds are hostile to each other, so that nobody has to ask the guild server for each hit.</summary>
internal sealed class GuildHostilities
{
    private readonly ConcurrentDictionary<(uint Lower, uint Higher), bool> _pairs = new();

    /// <summary>Changes the relation of the guilds of two alliances. Each one of the first is hostile to each one of the second.</summary>
    /// <param name="guilds">The guilds of the first alliance.</param>
    /// <param name="others">The guilds of the second alliance.</param>
    /// <param name="areRivals">Whether they are hostile from now on.</param>
    public void Update(IReadOnlyCollection<uint> guilds, IReadOnlyCollection<uint> others, bool areRivals)
    {
        foreach (var guild in guilds)
        {
            foreach (var other in others.Where(x => x != guild))
            {
                if (areRivals)
                {
                    this._pairs[GetKey(guild, other)] = true;
                }
                else
                {
                    this._pairs.TryRemove(GetKey(guild, other), out _);
                }
            }
        }
    }

    /// <summary>Forgets a guild which doesn't exist any more.</summary>
    /// <param name="guild">The guild.</param>
    public void Remove(uint guild)
    {
        foreach (var pair in this._pairs.Keys.Where(x => x.Lower == guild || x.Higher == guild))
        {
            this._pairs.TryRemove(pair, out _);
        }
    }

    /// <summary>Determines whether two guilds are hostile.</summary>
    /// <param name="guild">A guild.</param>
    /// <param name="other">Another guild.</param>
    /// <returns><c>true</c> if so.</returns>
    public bool AreRivals(uint guild, uint other) => this._pairs.ContainsKey(GetKey(guild, other));

    private static (uint Lower, uint Higher) GetKey(uint guild, uint other) => guild < other ? (guild, other) : (other, guild);
}
