// <copyright file="NotifyableInputBase.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Components.Form;

using System.ComponentModel;
using HNMO.Web.Shared.Services;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;

/// <summary>Base <see cref="InputBase{TValue}"/> that refreshes when <see cref="IChangeNotificationService"/> fires (§2.1.3).</summary>
/// <typeparam name="TValue">The bound value type.</typeparam>
public abstract class NotifyableInputBase<TValue> : InputBase<TValue>, IDisposable
{
    private bool _subscribed;

    /// <summary>Gets or sets the change notification service.</summary>
    [Inject]
    protected IChangeNotificationService? NotificationService { get; set; }

    /// <inheritdoc />
    public void Dispose()
    {
        this.Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    /// <inheritdoc />
    protected override void OnInitialized()
    {
        base.OnInitialized();
        if (!this._subscribed && this.NotificationService is not null)
        {
            this.NotificationService.PropertyChanged += this.OnModelPropertyChanged;
            this._subscribed = true;
        }
    }

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (disposing && this._subscribed && this.NotificationService is not null)
        {
            this.NotificationService.PropertyChanged -= this.OnModelPropertyChanged;
            this._subscribed = false;
        }

        base.Dispose(disposing);
    }

    private void OnModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (this.EditContext is null || !ReferenceEquals(sender, this.EditContext.Model))
        {
            return;
        }

        if (e.PropertyName is null || string.Equals(e.PropertyName, this.FieldIdentifier.FieldName, StringComparison.Ordinal))
        {
            _ = this.InvokeAsync(this.StateHasChanged);
        }
    }
}
