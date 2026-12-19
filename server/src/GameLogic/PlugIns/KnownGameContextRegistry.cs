// <copyright file="KnownGameContextRegistry.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Collections.Concurrent;

/// <summary>
/// Tracks process-wide <see cref="IGameContext"/> instances for cross-server plug-in queries while
/// rejecting or pruning disposed, disposing, and periodic-task-stopped contexts.
/// </summary>
internal static class KnownGameContextRegistry
{
    /// <summary>
    /// Gets the server identifier key for <paramref name="gameContext"/>.
    /// </summary>
    /// <param name="gameContext">The game context.</param>
    /// <returns>The server ID, or <c>0</c> for non-server contexts.</returns>
    public static byte ServerIdOf(IGameContext gameContext) =>
        gameContext is IGameServerContext server ? server.Id : (byte)0;

    /// <summary>
    /// Returns whether <paramref name="context"/> is still active (neither disposing/disposed nor having its periodic tasks stopped).
    /// </summary>
    /// <param name="context">The candidate game context.</param>
    /// <returns><see langword="true"/> when active; otherwise <see langword="false"/>.</returns>
    public static bool IsContextActive(IGameContext? context) => context switch
    {
        null => false,
        GameContext gc => gc.ShouldExecutePeriodicTasks,
        Disposable d => !d.IsDisposed && !d.IsDisposing,
        _ => true,
    };

    /// <summary>
    /// Registers or updates <paramref name="gameContext"/> under its server id if it is currently active.
    /// </summary>
    /// <param name="contexts">The per-server context map.</param>
    /// <param name="gameContext">The context to register.</param>
    /// <param name="serverId">Receives the server id key.</param>
    /// <returns><see langword="true"/> if active and registered; otherwise <see langword="false"/>.</returns>
    public static bool TryRegister(
        ConcurrentDictionary<byte, IGameContext> contexts,
        IGameContext gameContext,
        out byte serverId)
    {
        serverId = ServerIdOf(gameContext);
        if (!IsContextActive(gameContext))
        {
            if (contexts.TryGetValue(serverId, out var existing) && ReferenceEquals(existing, gameContext))
            {
                contexts.TryRemove(new KeyValuePair<byte, IGameContext>(serverId, existing));
            }

            return false;
        }

        contexts[serverId] = gameContext;
        return true;
    }

    /// <summary>
    /// Registers <paramref name="gameContext"/> if no active context is already stored for its server id.
    /// </summary>
    /// <param name="contexts">The per-server context map.</param>
    /// <param name="gameContext">The context to register.</param>
    /// <returns><see langword="true"/> if active (whether newly inserted or already active); otherwise <see langword="false"/>.</returns>
    public static bool TryAddIfActive(
        ConcurrentDictionary<byte, IGameContext> contexts,
        IGameContext gameContext)
    {
        var serverId = ServerIdOf(gameContext);
        if (!IsContextActive(gameContext))
        {
            if (contexts.TryGetValue(serverId, out var existing) && ReferenceEquals(existing, gameContext))
            {
                contexts.TryRemove(new KeyValuePair<byte, IGameContext>(serverId, existing));
            }

            return false;
        }

        contexts.AddOrUpdate(
            serverId,
            gameContext,
            (_, existing) => IsContextActive(existing) ? existing : gameContext);
        return true;
    }

    /// <summary>
    /// Returns distinct active contexts and prunes any stale (disposed or periodic-task-stopped) entries.
    /// </summary>
    /// <param name="contexts">The per-server context map.</param>
    /// <returns>The active contexts.</returns>
    public static IReadOnlyCollection<IGameContext> SnapshotActive(ConcurrentDictionary<byte, IGameContext> contexts)
    {
        var active = new List<IGameContext>();
        var seen = new HashSet<IGameContext>();
        foreach (var kvp in contexts)
        {
            var context = kvp.Value;
            if (!IsContextActive(context))
            {
                contexts.TryRemove(kvp);
                continue;
            }

            if (seen.Add(context))
            {
                active.Add(context);
            }
        }

        return active;
    }

    /// <summary>
    /// Returns the lowest server id among active contexts, pruning any stale entries first.
    /// </summary>
    /// <param name="contexts">The per-server context map.</param>
    /// <returns>The minimum active server id, or <see langword="null"/> when empty.</returns>
    public static byte? MinActiveServerId(ConcurrentDictionary<byte, IGameContext> contexts)
    {
        byte? min = null;
        foreach (var kvp in contexts)
        {
            if (!IsContextActive(kvp.Value))
            {
                contexts.TryRemove(kvp);
                continue;
            }

            if (min is null || kvp.Key < min.Value)
            {
                min = kvp.Key;
            }
        }

        return min;
    }
}
