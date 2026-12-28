// <copyright file="DisposeWrapper.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared;

using System.Threading;

/// <summary>Invokes a callback action upon disposal.</summary>
/// <param name="disposeAction">The action to invoke when disposed.</param>
public sealed class DisposeWrapper(Action disposeAction) : IDisposable
{
    private Action? _disposeAction = disposeAction;

    /// <inheritdoc />
    public void Dispose()
    {
        Interlocked.Exchange(ref this._disposeAction, null)?.Invoke();
    }
}
