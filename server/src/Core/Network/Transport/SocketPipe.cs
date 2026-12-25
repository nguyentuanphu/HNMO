// <copyright file="SocketPipe.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.IO.Pipelines;
using System.Threading.Tasks;
using Pipelines.Sockets.Unofficial;

/// <summary>The pipes of a socket. It knows when everything which was written has been sent.</summary>
internal sealed class SocketPipe : IDuplexPipe, IDisposable
{
    private readonly SocketConnection _socket;
    private readonly TaskCompletionSource _sent = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Initializes a new instance of the <see cref="SocketPipe"/> class.</summary>
    /// <param name="socket">The connection of the socket.</param>
    public SocketPipe(SocketConnection socket)
    {
        this._socket = socket;
#pragma warning disable CS0618 // Not every writer calls it. This one belongs to a real pipe, which does, and nothing else tells the end of the sending.
        socket.Output.OnReaderCompleted((_, state) => ((TaskCompletionSource)state!).TrySetResult(), this._sent);
#pragma warning restore CS0618
    }

    /// <inheritdoc />
    public PipeReader Input => this._socket.Input;

    /// <inheritdoc />
    public PipeWriter Output => this._socket.Output;

    /// <summary>Waits until everything is sent or can't be sent anymore. The output has to be completed before.</summary>
    /// <param name="limit">The longest time to wait, for a client which doesn't read anymore.</param>
    /// <returns>The task.</returns>
#pragma warning disable VSTHRD003 // The socket completes it, and it doesn't need this one.
    public Task WaitUntilSentAsync(TimeSpan limit) => Task.WhenAny(this._sent.Task, Task.Delay(limit));
#pragma warning restore VSTHRD003

    /// <inheritdoc />
    public void Dispose() => this._socket.Dispose();
}
