// <copyright file="CreationPanelService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Tracks the active <see cref="CreationSession"/> for slide-over creation panels (§2.1.4).</summary>
public sealed class CreationPanelService
{
    /// <summary>Occurs when <see cref="CurrentSession"/> changes.</summary>
    public event Action? StateChanged;

    /// <summary>Gets the active creation session, or <c>null</c> if closed.</summary>
    public CreationSession? CurrentSession { get; private set; }

    /// <summary>Opens a new creation session.</summary>
    /// <param name="session">The session to open.</param>
    public void Open(CreationSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        this.CurrentSession = session;
        this.StateChanged?.Invoke();
    }

    /// <summary>Closes the active creation session.</summary>
    public void Close()
    {
        if (this.CurrentSession is null)
        {
            return;
        }

        if (this.CurrentSession.OwnsContext)
        {
            this.CurrentSession.PersistenceContext.Dispose();
        }

        this.CurrentSession = null;
        this.StateChanged?.Invoke();
    }
}
