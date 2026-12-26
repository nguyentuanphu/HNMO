// <copyright file="BotTestKillCounter.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots.TestRuns;

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using HNMO.GameLogic.NPC;
using HNMO.GameLogic.PlugIns;

/// <summary>
/// Counts the monsters which the bots of a test run killed. It is only known to the world of its run.
/// </summary>
[Guid("7C0C8B0E-2E2C-4F0B-9C52-5B1B0B9C6D21")]
internal sealed class BotTestKillCounter : IAttackableGotKilledPlugIn
{
    private readonly ConcurrentDictionary<string, StrongCount> _killsByCharacter = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets how many monsters a character killed.
    /// </summary>
    /// <param name="characterName">The name of the character.</param>
    /// <returns>The number of monsters.</returns>
    public int GetKills(string characterName)
        => this._killsByCharacter.TryGetValue(characterName, out var count) ? Volatile.Read(ref count.Value) : 0;

    /// <inheritdoc />
    public ValueTask AttackableGotKilledAsync(IAttackable killed, IAttacker? killer)
    {
        if (killed is Monster && ((killer as Player) ?? (killer as Monster)?.SummonedBy)?.Name is { } name)
        {
            Interlocked.Increment(ref this._killsByCharacter.GetOrAdd(name, static _ => new StrongCount()).Value);
        }

        return ValueTask.CompletedTask;
    }

    private sealed class StrongCount
    {
        public int Value;
    }
}
