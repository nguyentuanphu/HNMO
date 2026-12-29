// <copyright file="BotServerPartition.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Bots;

/// <summary>Which bot accounts a game server plays.</summary>
/// <param name="ServerId">The number of the server.</param>
/// <param name="FirstAccount">The number of its first account, beginning with 1.</param>
/// <param name="AccountCount">How many accounts follow, including the first one.</param>
/// <param name="IsGenerator">Whether this server makes and deletes the bots of all servers.</param>
public sealed record BotServerPartition(byte ServerId, int FirstAccount, int AccountCount, bool IsGenerator)
{
    /// <summary>Gets how many accounts have space on a server.</summary>
    /// <param name="maximumPlayers">The size of the server.</param>
    /// <param name="capacityPercent">How much of it bots can fill.</param>
    /// <param name="charactersPerAccount">The number of characters of each account.</param>
    /// <returns>The number of accounts.</returns>
    public static int GetCapacity(int maximumPlayers, int capacityPercent, int charactersPerAccount) => (int)((long)maximumPlayers * capacityPercent / 100) / charactersPerAccount;

    /// <summary>Clamps a bot population limit against an optional host-level hard bot cap.</summary>
    /// <param name="capacity">The server capacity for bots.</param>
    /// <param name="botLimit">The optional host-level hard bot cap; <c>null</c> leaves <paramref name="capacity"/> unchanged.</param>
    /// <returns>The effective maximum number of active bots (never negative).</returns>
    public static int ApplyBotLimit(int capacity, int? botLimit)
    {
        var nonNegativeCapacity = Math.Max(0, capacity);
        return botLimit is { } limit ? Math.Min(nonNegativeCapacity, Math.Max(0, limit)) : nonNegativeCapacity;
    }

    /// <summary>Splits the accounts among the servers, so that each gets a part which fits its size.</summary>
    /// <param name="capacities">The servers and how many accounts have space there.</param>
    /// <param name="accounts">The wanted number of accounts. What has no space stays offline.</param>
    /// <returns>The part of each server, in the order of their numbers.</returns>
    public static IReadOnlyList<BotServerPartition> Split(IEnumerable<(byte ServerId, int Capacity)> capacities, int accounts)
    {
        var servers = capacities.OrderBy(x => x.ServerId).Select(x => (x.ServerId, Capacity: Math.Max(0, x.Capacity))).ToList();
        var total = servers.Sum(x => (long)x.Capacity);
        var assigned = Math.Min(Math.Max(0, accounts), total);
        var generator = Math.Max(0, servers.FindIndex(x => x.Capacity > 0));
        var result = new List<BotServerPartition>();
        var (space, given) = (0L, 0);
        foreach (var (server, capacity) in servers)
        {
            space += capacity;
            var next = total == 0 ? 0 : (int)(assigned * space / total);
            result.Add(new(server, given + 1, next - given, result.Count == generator));
            given = next;
        }

        return result;
    }
}
