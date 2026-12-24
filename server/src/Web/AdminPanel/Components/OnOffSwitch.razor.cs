// <copyright file="OnOffSwitch.razor.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.Components;

using System.Globalization;
using Microsoft.AspNetCore.Components;

/// <summary>
/// A switch for one entry of a list. It shows the present state in words and colour; a change which is refused
/// brings the switch back to the state which counts.
/// </summary>
public partial class OnOffSwitch
{
    private readonly string _id = $"on-off-{Guid.NewGuid():N}";
    private bool _isSaving;

    /// <summary>Gets or sets a value indicating whether the entry is on now.</summary>
    [Parameter]
    [EditorRequired]
    public bool IsOn { get; set; }

    /// <summary>Gets or sets the name of the entry, read out by screen readers.</summary>
    [Parameter]
    [EditorRequired]
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets what a change does, shown when the mouse is over the switch.</summary>
    [Parameter]
    public string? Hint { get; set; }

    /// <summary>Gets or sets the callback with the state which the user asks for.</summary>
    [Parameter]
    public EventCallback<bool> OnChange { get; set; }

    private string StateText => this._isSaving
        ? L("Saving…", "Đang lưu…")
        : this.IsOn ? L("On", "Đang bật") : L("Off", "Đang tắt");

    private static string L(string en, string vi) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "vi" ? vi : en;

    private async Task SetAsync(bool isOn)
    {
        if (this._isSaving || isOn == this.IsOn)
        {
            return;
        }

        this._isSaving = true;
        try
        {
            await this.OnChange.InvokeAsync(isOn).ConfigureAwait(true);
        }
        finally
        {
            this._isSaving = false;
        }
    }
}
