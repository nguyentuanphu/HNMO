// <copyright file="EventSwitches.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components.EasyForm;

/// <summary>
/// The one switch of each event on a page. An event is on when its own flag and all switches above it (plug-in active,
/// feature enabled) are on; that is what the host sees, and what <see cref="Apply"/> stores.
/// </summary>
/// <remarks>Without a change of a switch nothing is stored, so older settings keep exactly what they have.</remarks>
public sealed class EventSwitches
{
    private readonly (Func<bool> Get, Action<bool> Set)[] _masters;
    private readonly List<EventSwitch> _switches = [];
    private readonly List<(Func<bool> Get, Action<bool> Set)> _flags;
    private List<(Action<bool> Set, bool Value)> _applied = [];

    /// <summary>Initializes a new instance of the <see cref="EventSwitches"/> class.</summary>
    /// <param name="masters">The switches above all events.</param>
    public EventSwitches(params (Func<bool> Get, Action<bool> Set)[] masters)
    {
        this._masters = masters;
        this._flags = [.. masters];
    }

    /// <summary>Gets a value indicating whether a switch was changed since the last <see cref="Apply"/>.</summary>
    public bool IsChanged => this._switches.Any(item => item.IsOn != item.WasOn);

    /// <summary>Adds an event.</summary>
    /// <param name="get">Reads the stored flag of the event.</param>
    /// <param name="set">Writes the stored flag of the event.</param>
    /// <param name="group">A further switch between the masters and this event.</param>
    /// <returns>The switch to show.</returns>
    public EventSwitch Add(Func<bool> get, Action<bool> set, (Func<bool> Get, Action<bool> Set)? group = null)
    {
        var isOn = this._masters.All(master => master.Get()) && (group is null || group.Value.Get()) && get();
        var item = new EventSwitch(set, group?.Set) { IsOn = isOn, WasOn = isOn };
        this._switches.Add(item);
        this._flags.Add((get, set));
        if (group is { } flag)
        {
            this._flags.Add(flag);
        }

        return item;
    }

    /// <summary>Writes the switches into the settings, when one of them was changed.</summary>
    public void Apply()
    {
        this._applied = [];
        if (!this.IsChanged)
        {
            return;
        }

        this._applied = this._flags.Select(flag => (flag.Set, flag.Get())).ToList();
        foreach (var item in this._switches)
        {
            item.Store();
        }

        if (this._switches.Any(item => item.IsOn))
        {
            foreach (var master in this._masters)
            {
                master.Set(true);
            }
        }
    }

    /// <summary>Takes back what the last <see cref="Apply"/> wrote, because it wasn't saved. The shown switches stay as the host set them.</summary>
    public void TakeBack()
    {
        foreach (var (set, value) in this._applied)
        {
            set(value);
        }

        this._applied = [];
    }

    /// <summary>Takes the shown switches as the stored ones, after they have been saved.</summary>
    public void Saved()
    {
        foreach (var item in this._switches)
        {
            item.WasOn = item.IsOn;
        }
    }
}
