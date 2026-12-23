// <copyright file="MiniGameSpawnWaveRunner.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.MiniGames;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.DataModel.Configuration;

/// <summary>Lets the waves of monsters of a mini game begin and end. They can overlap.</summary>
/// <param name="waves">The waves.</param>
/// <param name="clock">The clock.</param>
/// <param name="begin">What happens when a wave begins.</param>
internal sealed class MiniGameSpawnWaveRunner(IEnumerable<MiniGameSpawnWave> waves, IClock clock, Func<MiniGameSpawnWave, ValueTask> begin)
{
    private readonly ConcurrentDictionary<byte, MiniGameSpawnWave> _active = new();

    /// <summary>Determines whether a wave is there now.</summary>
    /// <param name="number">Its number.</param>
    /// <returns><c>true</c> if it is.</returns>
    public bool IsActive(byte number) => this._active.ContainsKey(number);

    /// <summary>Runs until the last wave has ended.</summary>
    /// <param name="cancellationToken">Ends all waves early.</param>
    /// <returns>The task. It doesn't fail when it's cancelled.</returns>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await Task.WhenAll(waves.ToList().Select(x => this.RunWaveAsync(x, cancellationToken))).ConfigureAwait(false);
        }
        finally
        {
            this._active.Clear();
        }
    }

    private async Task RunWaveAsync(MiniGameSpawnWave wave, CancellationToken cancellationToken)
    {
        try
        {
            if (wave.StartTime > TimeSpan.Zero)
            {
                await clock.Delay(wave.StartTime, cancellationToken).ConfigureAwait(false);
            }

            this._active[wave.WaveNumber] = wave;
            await begin(wave).ConfigureAwait(false);
            if (wave.EndTime > wave.StartTime)
            {
                await clock.Delay(wave.EndTime - wave.StartTime, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The game has ended.
        }
        finally
        {
            this._active.TryRemove(new(wave.WaveNumber, wave));
        }
    }
}
