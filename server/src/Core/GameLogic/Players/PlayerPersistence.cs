// <copyright file="PlayerPersistence.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic;

using System.Threading;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>
/// Lets the changes of a player's stored data and the saves follow each other.
/// </summary>
/// <remarks>
/// Work can contain further work of the same player. Never wait here for another player's turn, unless everybody who needs
/// both turns takes them in the same order.
/// </remarks>
/// <param name="context">The context of the player's data.</param>
/// <param name="logger">The logger.</param>
public sealed class PlayerPersistence(IPlayerContext context, ILogger logger) : IDisposable
{
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly AsyncLocal<Work?> _surroundingWork = new();
    private int _isBlocked;

    /// <summary>Occurs before each save, within the turn, to write what isn't kept in the stored data all the time.</summary>
    public event Action? Saving;

    /// <summary>Gets a value indicating whether nothing is saved any more.</summary>
    public bool SavesDisabled => Volatile.Read(ref this._isBlocked) != 0;

    /// <summary>Does some work while no other work and no save runs.</summary>
    /// <param name="work">The work.</param>
    /// <returns>The task.</returns>
    public async ValueTask RunExclusiveAsync(Func<ValueTask> work)
    {
        await this.RunExclusiveAsync(async () =>
        {
            await work().ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false);
    }

    /// <summary>Does some work while no other work and no save runs.</summary>
    /// <typeparam name="T">The type of the result.</typeparam>
    /// <param name="work">The work.</param>
    /// <returns>The result.</returns>
    public async ValueTask<T> RunExclusiveAsync<T>(Func<ValueTask<T>> work)
    {
        if (this._surroundingWork.Value is { IsRunning: true })
        {
            return await work().ConfigureAwait(false);
        }

        await this._turn.WaitAsync().ConfigureAwait(false);

        // A task which is started by the work gets this mark too. When the work has ended, it doesn't count any more.
        var mark = new Work { IsRunning = true };
        this._surroundingWork.Value = mark;
        try
        {
            return await work().ConfigureAwait(false);
        }
        finally
        {
            mark.IsRunning = false;
            this._surroundingWork.Value = null;
            this._turn.Release();
        }
    }

    /// <summary>Saves the changes.</summary>
    /// <returns><c>false</c> if they weren't saved. They stay in memory for the next save.</returns>
    public ValueTask<bool> SaveAsync()
    {
        return this.RunExclusiveAsync(async () =>
        {
            if (this.SavesDisabled)
            {
                return false;
            }

            try
            {
                this.Saving?.Invoke();
                return await context.SaveChangesAsync().ConfigureAwait(false);
            }
#pragma warning disable CA1031 // The player goes on, and the next save can succeed.
            catch (Exception ex)
#pragma warning restore CA1031
            {
                logger.LogError(ex, "The progress of a player couldn't be saved.");
                return false;
            }
        });
    }

    /// <summary>Makes sure that nothing is saved any more, for example when it's unknown what the database has kept.</summary>
    /// <returns><c>true</c> for the first caller.</returns>
    public bool TryBlockSaves()
    {
        var isFirst = Interlocked.Exchange(ref this._isBlocked, 1) == 0;
        (context as ISaveBlockingContext)?.BlockSaves();
        return isFirst;
    }

    /// <inheritdoc />
    public void Dispose() => this._turn.Dispose();

    private sealed class Work
    {
        private volatile bool _isRunning;

        public bool IsRunning
        {
            get => this._isRunning;
            set => this._isRunning = value;
        }
    }
}
