// <copyright file="RunningCallReferenceHandler.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence.Json;

using System.Text.Json.Serialization;
using System.Threading;

/// <summary>Passes everything on to the handler of the running call.</summary>
/// <remarks>
/// The handler is a part of the options, which are expensive to create, but each call has another handler. With this one, the options
/// can be used for all calls.
/// </remarks>
internal sealed class RunningCallReferenceHandler : ReferenceHandler
{
    private static readonly AsyncLocal<ReferenceHandler?> Running = new();

    /// <summary>Starts a call.</summary>
    /// <param name="handler">The handler of the call.</param>
    /// <returns>Ends the call when it is disposed.</returns>
    public static IDisposable Start(ReferenceHandler handler)
    {
        var call = new Call(Running.Value);
        Running.Value = handler;
        return call;
    }

    /// <inheritdoc />
    public override ReferenceResolver CreateResolver() => Running.Value!.CreateResolver();

    private sealed class Call(ReferenceHandler? previous) : IDisposable
    {
        public void Dispose() => Running.Value = previous;
    }
}
