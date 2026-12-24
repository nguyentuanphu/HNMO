// <copyright file="FakeServer.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests;

using System.Reflection;
using HNMO.GameLogic;
using HNMO.Interfaces;

/// <summary>A game server which only has a state and a game.</summary>
internal class FakeServer : DispatchProxy
{
    private GameServerContext _context = null!;
    private ServerState _state;

    /// <summary>Makes a server.</summary>
    /// <param name="context">The game.</param>
    /// <param name="state">The state.</param>
    /// <returns>The server.</returns>
    public static IGameServer Create(GameServerContext context, ServerState state)
    {
        var result = Create<IBoth, FakeServer>();
        ((FakeServer)(object)result)._context = context;
        ((FakeServer)(object)result)._state = state;
        return result;
    }

    /// <inheritdoc />
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        => targetMethod!.Name switch
        {
            "get_ServerState" => this._state,
            "get_Context" => this._context,
            _ => throw new NotSupportedException(targetMethod.Name),
        };

    /// <summary>Both sides of a server.</summary>
    internal interface IBoth : IGameServer, IGameServerContextProvider;
}
