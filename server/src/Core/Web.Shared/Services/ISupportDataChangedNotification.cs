// <copyright file="ISupportDataChangedNotification.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.Shared.Services;

/// <summary>Marks a data service capable of notifying tables when underlying data changes.</summary>
public interface ISupportDataChangedNotification
{
    /// <summary>Occurs when underlying data changes.</summary>
    event EventHandler? DataChanged;
}
