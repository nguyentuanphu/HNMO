// <copyright file="EventSwitch.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.EasyForm;

/// <summary>The one switch of an event, see <see cref="EventSwitches"/>.</summary>
public sealed class EventSwitch
{
    private readonly Action<bool> _set;
    private readonly Action<bool>? _setGroup;

    internal EventSwitch(Action<bool> set, Action<bool>? setGroup)
    {
        this._set = set;
        this._setGroup = setGroup;
    }

    /// <summary>Gets or sets a value indicating whether the event runs.</summary>
    public bool IsOn { get; set; }

    internal bool WasOn { get; set; }

    internal void Store()
    {
        this._set(this.IsOn);
        if (this.IsOn)
        {
            this._setGroup?.Invoke(true);
        }
    }
}
