// <copyright file="IChangeNotificationService.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

using System.ComponentModel;

/// <summary>Broadcasts property-change notifications across Blazor form fields.</summary>
public interface IChangeNotificationService
{
    /// <summary>Occurs when a property on a bound model changes.</summary>
    event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Notifies subscribers that <paramref name="propertyName"/> on <paramref name="sender"/> changed.</summary>
    /// <param name="sender">The model instance.</param>
    /// <param name="propertyName">The changed property name, or <c>null</c>.</param>
    void NotifyChange(object? sender, string? propertyName);
}
