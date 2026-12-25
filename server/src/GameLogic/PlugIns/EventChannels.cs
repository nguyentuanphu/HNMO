// <copyright file="EventChannels.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.PlugIns;

using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using HNMO.GameLogic.Views;
using HNMO.Interfaces;
using HNMO.Persistence;

/// <summary>
/// The channels (game servers) of a world, for the events which take place on one of them, and for the messages
/// which concern the players of all of them.
/// </summary>
public static class EventChannels
{
    /// <summary>
    /// The setting for the first channel which is on.
    /// </summary>
    public const int First = -1;

    /// <summary>
    /// The channels of each world; the channels of one world share their persistence context provider.
    /// </summary>
    private static readonly ConditionalWeakTable<IPersistenceContextProvider, ConcurrentDictionary<byte, IGameContext>> Worlds = new();

    /// <summary>
    /// What a channel has to do with an event which is due.
    /// </summary>
    public enum Role
    {
        /// <summary>The event takes place on another channel.</summary>
        None,

        /// <summary>The event takes place on this channel.</summary>
        Host,

        /// <summary>The chosen channel is off, and this channel has to write it down.</summary>
        ReportChannelOff,
    }

    /// <summary>
    /// Gets the id of the channel of a context.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <returns>The id.</returns>
    public static byte IdOf(IGameContext context) => (context as IGameServerContext)?.Id ?? 0;

    /// <summary>
    /// Finds out whether an event takes place on this channel.
    /// </summary>
    /// <param name="context">The context of this channel.</param>
    /// <param name="chosenId">The id of the channel which the host chose, or <see cref="First"/>.</param>
    /// <returns>The role of this channel.</returns>
    public static Role RoleOf(IGameContext context, int chosenId)
    {
        var id = IdOf(context);
        if (chosenId == id)
        {
            return Role.Host;
        }

        var running = Running(context).Select(IdOf).ToList();
        if (chosenId >= 0 && running.Contains((byte)Math.Min(chosenId, byte.MaxValue)))
        {
            return Role.None;
        }

        return running.Min() != id ? Role.None : chosenId >= 0 ? Role.ReportChannelOff : Role.Host;
    }

    /// <summary>
    /// Picks the channel on which an event takes place.
    /// </summary>
    /// <param name="contexts">The contexts of all channels.</param>
    /// <param name="chosenId">The id of the channel which the host chose, or <see cref="First"/>.</param>
    /// <returns>The context; <c>null</c>, if the channel is off.</returns>
    public static IGameContext? PickHost(IEnumerable<IGameContext> contexts, int chosenId)
        => contexts.Where(IsRunning).OrderBy(IdOf).FirstOrDefault(context => chosenId < 0 || IdOf(context) == chosenId);

    /// <summary>
    /// Shows a golden message to the players of all channels.
    /// </summary>
    /// <param name="context">The context of the channel which sends the message.</param>
    /// <param name="english">The English message.</param>
    /// <param name="vietnamese">The Vietnamese message.</param>
    /// <param name="nameChannel">If set to <c>true</c>, the message names the sending channel when there are more of them.</param>
    public static ValueTask AnnounceAsync(IGameContext context, string english, string vietnamese, bool nameChannel = true)
    {
        if (nameChannel && Running(context).Count > 1)
        {
            var name = NameOf(context);
            english += $" (Channel: {name})";
            vietnamese += $" (Kênh: {name})";
        }

        return ForEachPlayerAsync(context, async player =>
        {
            var text = string.Equals(player.Culture.TwoLetterISOLanguageName, "vi", StringComparison.OrdinalIgnoreCase) ? vietnamese : english;
            await player.InvokeViewPlugInAsync<IShowMessagePlugIn>(p => p.ShowMessageAsync(text, MessageType.GoldenCenter)).ConfigureAwait(false);
        });
    }

    /// <summary>
    /// Does something for the players of all channels.
    /// </summary>
    /// <param name="context">The context of this channel.</param>
    /// <param name="action">The action.</param>
    public static async ValueTask ForEachPlayerAsync(IGameContext context, Func<Player, Task> action)
    {
        foreach (var channel in Running(context))
        {
            await channel.ForEachPlayerAsync(action).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Gets the name of a channel, as the players see it in the list of servers.
    /// </summary>
    /// <param name="context">The context.</param>
    /// <returns>The name.</returns>
    public static string NameOf(IGameContext context)
        => (context as IGameServerContext)?.Description is { Length: > 0 } name ? name : (IdOf(context) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Gets the contexts of all channels which are on, and the one which asks.
    /// </summary>
    /// <param name="context">The context of this channel.</param>
    /// <returns>The contexts, by their ids.</returns>
    internal static IReadOnlyList<IGameContext> Running(IGameContext context)
    {
        var id = IdOf(context);
        if (context.PersistenceContextProvider is not { } world || !Worlds.TryGetValue(world, out var channels))
        {
            return [context];
        }

        return channels.Where(entry => entry.Key != id && IsRunning(entry.Value)).Select(entry => entry.Value).Append(context).OrderBy(IdOf).ToList();
    }

    /// <summary>
    /// Makes a channel known; it calls this as long as it's on.
    /// </summary>
    /// <param name="context">The context of the channel.</param>
    internal static void Register(IGameContext context) => Worlds.GetValue(context.PersistenceContextProvider, _ => new())[IdOf(context)] = context;

    private static bool IsRunning(IGameContext context) => context is not GameContext gameContext || gameContext.ShouldExecutePeriodicTasks;
}
