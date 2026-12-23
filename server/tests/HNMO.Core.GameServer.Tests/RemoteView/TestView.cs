// <copyright file="TestView.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameServer.Tests.RemoteView;

using System.Runtime.InteropServices;
using HNMO.Core.PlugIns;
using HNMO.GameLogic.Views;
using HNMO.GameServer.RemoteView;
using HNMO.Interfaces;

/// <summary>A view which needs its player.</summary>
/// <param name="player">The player.</param>
[PlugIn]
[Guid("D1B7B3C4-88C7-4B6E-A0C9-1C6D3E2F4B33")]
public sealed class TestView(RemotePlayer player) : IShowMessagePlugIn, IDisposable
{
    /// <summary>Gets the player.</summary>
    public RemotePlayer Player { get; } = player;

    /// <summary>Gets a value indicating whether the view has ended.</summary>
    public bool IsDisposed { get; private set; }

    /// <inheritdoc />
    public ValueTask ShowMessageAsync(string message, MessageType messageType) => default;

    /// <inheritdoc />
    public void Dispose() => this.IsDisposed = true;
}
