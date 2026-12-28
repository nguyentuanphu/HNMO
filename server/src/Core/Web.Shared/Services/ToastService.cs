// <copyright file="ToastService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using System.Threading;

/// <summary>Default <see cref="IToastService"/> with 10 s auto-dismiss and 300 ms fade removal.</summary>
public sealed class ToastService : IToastService, IDisposable
{
    private const int AutoDismissMs = 10_000;
    private const int FadeOutMs = 300;
    private readonly List<ToastInstance> _toasts = [];
    private readonly Lock _sync = new();

    /// <inheritdoc />
    public event Action? StateChanged;

    /// <inheritdoc />
    public IReadOnlyList<ToastInstance> Toasts
    {
        get
        {
            lock (this._sync)
            {
                return [.. this._toasts];
            }
        }
    }

    /// <inheritdoc />
    public void ShowSuccess(string message, string? heading = null) => this.Show(ToastLevel.Success, message, heading);

    /// <inheritdoc />
    public void ShowInfo(string message, string? heading = null) => this.Show(ToastLevel.Info, message, heading);

    /// <inheritdoc />
    public void ShowWarning(string message, string? heading = null) => this.Show(ToastLevel.Warning, message, heading);

    /// <inheritdoc />
    public void ShowError(string message, string? heading = null) => this.Show(ToastLevel.Error, message, heading);

    /// <inheritdoc />
    public void Close(ToastInstance toast)
    {
        lock (this._sync)
        {
            if (toast.IsClosing || !this._toasts.Contains(toast))
            {
                return;
            }

            toast.IsClosing = true;
            toast.Timer?.Dispose();
            toast.Timer = new Timer(_ => this.Remove(toast), null, FadeOutMs, Timeout.Infinite);
        }

        this.StateChanged?.Invoke();
    }

    /// <inheritdoc />
    public void Clear()
    {
        lock (this._sync)
        {
            foreach (var toast in this._toasts)
            {
                toast.Dispose();
            }

            this._toasts.Clear();
        }

        this.StateChanged?.Invoke();
    }

    /// <inheritdoc />
    public void Dispose() => this.Clear();

    private void Show(ToastLevel level, string message, string? heading)
    {
        var toast = new ToastInstance(level, message, heading);
        lock (this._sync)
        {
            toast.Timer = new Timer(_ => this.Close(toast), null, AutoDismissMs, Timeout.Infinite);
            this._toasts.Add(toast);
        }

        this.StateChanged?.Invoke();
    }

    private void Remove(ToastInstance toast)
    {
        bool removed;
        lock (this._sync)
        {
            removed = this._toasts.Remove(toast);
            toast.Dispose();
        }

        if (removed)
        {
            this.StateChanged?.Invoke();
        }
    }
}
