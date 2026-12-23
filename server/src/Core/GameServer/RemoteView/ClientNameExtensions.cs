// <copyright file="ClientNameExtensions.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.RemoteView;

using System.Collections.Frozen;

/// <summary>Finds the values of the packets which have the same names as the ones of the game. Their numbers can be others.</summary>
internal static class ClientNameExtensions
{
    /// <summary>Gets the value of the client.</summary>
    /// <typeparam name="TGame">The type in the game.</typeparam>
    /// <typeparam name="TClient">The type in the packet.</typeparam>
    /// <param name="value">The value of the game.</param>
    /// <param name="other">What it is if the client has no such name.</param>
    /// <returns>The value of the client.</returns>
    public static TClient ToClient<TGame, TClient>(this TGame value, TClient other)
        where TGame : struct, Enum
        where TClient : struct, Enum
        => Names<TGame, TClient>.Values.GetValueOrDefault(value, other);

    private static class Names<TGame, TClient>
        where TGame : struct, Enum
        where TClient : struct, Enum
    {
        public static readonly FrozenDictionary<TGame, TClient> Values = Enum.GetValues<TGame>()
            .Where(x => Enum.IsDefined(typeof(TClient), x.ToString()))
            .ToFrozenDictionary(x => x, x => Enum.Parse<TClient>(x.ToString()));
    }
}
