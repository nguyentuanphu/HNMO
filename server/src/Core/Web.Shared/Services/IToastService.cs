// <copyright file="IToastService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Displays transient toast notifications.</summary>
public interface IToastService
{
    /// <summary>Occurs when the active toast list changes.</summary>
    event Action? StateChanged;

    /// <summary>Gets the currently displayed toasts.</summary>
    IReadOnlyList<ToastInstance> Toasts { get; }

    /// <summary>Shows a success toast.</summary>
    /// <param name="message">The message.</param>
    /// <param name="heading">The optional heading.</param>
    void ShowSuccess(string message, string? heading = null);

    /// <summary>Shows an informational toast.</summary>
    /// <param name="message">The message.</param>
    /// <param name="heading">The optional heading.</param>
    void ShowInfo(string message, string? heading = null);

    /// <summary>Shows a warning toast.</summary>
    /// <param name="message">The message.</param>
    /// <param name="heading">The optional heading.</param>
    void ShowWarning(string message, string? heading = null);

    /// <summary>Shows an error toast.</summary>
    /// <param name="message">The message.</param>
    /// <param name="heading">The optional heading.</param>
    void ShowError(string message, string? heading = null);

    /// <summary>Begins closing <paramref name="toast"/>.</summary>
    /// <param name="toast">The toast instance.</param>
    void Close(ToastInstance toast);

    /// <summary>Removes all active toasts immediately.</summary>
    void Clear();
}
