// <copyright file="IdGenerator.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Collections.Concurrent;
using System.Threading;

/// <summary>Gives increasing numbers as identifiers and takes them back. Several threads can use it at the same time.</summary>
/// <remarks>It doesn't notice when an identifier is returned twice or when it is smaller than the first one.</remarks>
/// <param name="firstValue">The first identifier.</param>
/// <param name="maxValue">The last identifier.</param>
public class IdGenerator(int firstValue, int maxValue)
{
    private readonly ConcurrentQueue<int> _returned = new();
    private int _latest = unchecked(firstValue - 1);

    /// <summary>Gets or sets when returned identifiers are used again.</summary>
    public ReUsePolicy ReUseSetting { get; set; }

    /// <summary>Gets an identifier.</summary>
    /// <returns>The identifier.</returns>
    /// <exception cref="InvalidOperationException">All identifiers are used.</exception>
    public int GenerateId()
    {
        if (this.ReUseSetting == ReUsePolicy.ReUseOnNextRetrieve && this._returned.TryDequeue(out var returned))
        {
            return returned;
        }

        var latest = Volatile.Read(ref this._latest);
        while (latest < maxValue)
        {
            var found = Interlocked.CompareExchange(ref this._latest, latest + 1, latest);
            if (found == latest)
            {
                return latest + 1;
            }

            latest = found;
        }

        return this._returned.TryDequeue(out returned) ? returned : throw new InvalidOperationException("Maximum object id exceeded");
    }

    /// <summary>Takes an identifier back.</summary>
    /// <param name="id">The identifier. It is ignored, if it is greater than the last one.</param>
    public void GiveBack(int id)
    {
        if (id <= maxValue)
        {
            this._returned.Enqueue(id);
        }
    }
}
