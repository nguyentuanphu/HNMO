// <copyright file="AdminNavigationPreferences.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Services;

/// <summary>
/// Holds per-circuit UI navigation preferences: pinned favourites and which menu groups
/// the user opened or closed by hand.
/// </summary>
/// <remarks>
/// The Recent list and the Basic/All pages switch were removed with the menu redesign (#506 Phase 2, i043):
/// the header search finds any page, and every page, developer pages included, lives in the group it belongs to.
/// </remarks>
public sealed class AdminNavigationPreferences
{
    private readonly List<string> _favourites = [];
    private readonly Dictionary<string, bool> _groupOpen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Raised whenever favourites or the open menu groups change.</summary>
    public event Action? Changed;

    /// <summary>Gets ordered pinned favourite routes.</summary>
    public IReadOnlyList<string> Favourites => this._favourites;

    /// <summary>Normalizes a relative or absolute route to catalog key format (empty for home).</summary>
    /// <param name="route">Raw route or relative path.</param>
    /// <returns>Normalized route key.</returns>
    public static string NormalizeRoute(string? route)
    {
        if (string.IsNullOrWhiteSpace(route))
        {
            return string.Empty;
        }

        var clean = route.Split('?', '#')[0].Trim().Trim('/');
        return clean.ToLowerInvariant();
    }

    /// <summary>Checks whether <paramref name="route"/> is currently starred.</summary>
    /// <param name="route">Route key.</param>
    /// <returns><c>true</c> if pinned.</returns>
    public bool IsFavourite(string? route)
    {
        var key = NormalizeRoute(route);
        return this._favourites.Contains(key, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Toggles a route in the favourites list.</summary>
    /// <param name="route">Route key.</param>
    public void ToggleFavourite(string? route)
    {
        var key = NormalizeRoute(route);
        if (this._favourites.RemoveAll(r => string.Equals(r, key, StringComparison.OrdinalIgnoreCase)) == 0)
        {
            this._favourites.Add(key);
        }

        this.Changed?.Invoke();
    }

    /// <summary>Whether a menu group is open: the user's own choice, else <paramref name="openByDefault"/>.</summary>
    /// <param name="groupId">The menu group id.</param>
    /// <param name="openByDefault">Whether the group is open when the user has not chosen.</param>
    /// <returns><c>true</c> when the group shows its pages.</returns>
    public bool IsGroupOpen(string groupId, bool openByDefault) =>
        this._groupOpen.TryGetValue(groupId, out var open) ? open : openByDefault;

    /// <summary>Opens or closes a menu group by hand; the choice stays for this connection.</summary>
    /// <param name="groupId">The menu group id.</param>
    /// <param name="open">Whether the group shows its pages.</param>
    public void SetGroupOpen(string groupId, bool open)
    {
        this._groupOpen[groupId] = open;
        this.Changed?.Invoke();
    }
}
