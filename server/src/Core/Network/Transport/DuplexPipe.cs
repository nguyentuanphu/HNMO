// <copyright file="DuplexPipe.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Network;

using System.IO.Pipelines;

/// <summary>
/// Test-friendly <see cref="IDuplexPipe"/> pairing separate send and receive <see cref="Pipe"/> instances.
/// </summary>
public sealed class DuplexPipe : IDuplexPipe
{
    /// <summary>Initializes a new instance of the <see cref="DuplexPipe"/> class.</summary>
    /// <param name="sendOptions">Optional options for the outbound pipe.</param>
    /// <param name="receiveOptions">Optional options for the inbound pipe.</param>
    public DuplexPipe(PipeOptions? sendOptions = null, PipeOptions? receiveOptions = null)
    {
        this.SendPipe = sendOptions is null ? new Pipe() : new Pipe(sendOptions);
        this.ReceivePipe = receiveOptions is null ? new Pipe() : new Pipe(receiveOptions);
    }

    /// <summary>Gets the outbound pipe (connection writes to its writer).</summary>
    public Pipe SendPipe { get; }

    /// <summary>Gets the inbound pipe (connection reads from its reader).</summary>
    public Pipe ReceivePipe { get; }

    /// <inheritdoc />
    public PipeReader Input => this.ReceivePipe.Reader;

    /// <inheritdoc />
    public PipeWriter Output => this.SendPipe.Writer;
}
