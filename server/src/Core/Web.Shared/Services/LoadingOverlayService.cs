// <copyright file="LoadingOverlayService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using System.Threading;

/// <summary>Tracks active loading-overlay scopes.</summary>
public sealed class LoadingOverlayService
{
    private int _depth;

    /// <summary>Occurs when <see cref="IsLoading"/> changes.</summary>
    public event Action? StateChanged;

    /// <summary>Gets a value indicating whether at least one loading scope is active.</summary>
    public bool IsLoading => Volatile.Read(ref this._depth) > 0;

    /// <summary>Begins a loading scope that ends when the returned handle is disposed.</summary>
    /// <returns>A disposable scope handle.</returns>
    public IDisposable ShowLoadingIndicator()
    {
        if (Interlocked.Increment(ref this._depth) == 1)
        {
            this.StateChanged?.Invoke();
        }

        return new DisposeWrapper(() =>
        {
            if (Interlocked.Decrement(ref this._depth) == 0)
            {
                this.StateChanged?.Invoke();
            }
        });
    }
}
